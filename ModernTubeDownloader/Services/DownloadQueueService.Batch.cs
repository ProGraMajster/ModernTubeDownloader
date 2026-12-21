using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal enum QueueBatchAction { Priority, Retry, Pause, MoveUp, MoveDown, Remove, ApplyPreset, Schedule }
internal enum QueueBatchSkip { None, Missing, Active, State, NoChange, NoNeighbor }
internal enum QueueBatchResult { Committed, Changed, Blocked, Empty }

internal sealed record QueueBatchEntry(Guid Id, int Position, DownloadStatus Status, DownloadPriority Priority, QueueBatchSkip Skip,
    string? OutputDirectory = null, VodSchedule? ScheduledStart = null);
internal sealed record QueueBatchPreview(QueueBatchAction Action, DownloadPriority Priority, IReadOnlyList<QueueBatchEntry> Entries,
    EffectiveDownloadPreset? Preset = null, VodSchedule? ScheduledStart = null)
{
    internal int Eligible => Entries.Count(entry => entry.Skip == QueueBatchSkip.None);
}

public sealed partial class DownloadQueueService
{
    // At full demand every seven admissions contain four High, two Normal and one Low.
    // An empty slot is skipped. A newly eligible lane has to wait at most one round.
    private static readonly DownloadPriority[] AdmissionOrder =
    [
        DownloadPriority.High, DownloadPriority.High, DownloadPriority.High, DownloadPriority.High,
        DownloadPriority.Normal, DownloadPriority.Normal, DownloadPriority.Low
    ];

    private readonly HashSet<Guid> admissionOwners = [];
    private int priorityTurn;
    private bool publishingBatch, hasCustomPriority, hasOrderedGroups;

    private static void ValidatePriority(DownloadPriority priority)
    {
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
    }

    private DownloadQueueItem? ChooseNextItem(DateTimeOffset utcNow, out DateTimeOffset? nextScheduledStart)
    {
        DateTimeOffset? nextScheduled = null;
        nextScheduledStart = null;
        var activeScopes = admissionOwners.Count > 0 ? items.Where(item => item.SelectionScopeId.HasValue && admissionOwners.Contains(item.Id))
            .Select(item => item.SelectionScopeId!.Value).ToHashSet() : [];
        Dictionary<Guid, int>? nextInGroup = null;
        if (hasOrderedGroups)
        {
            nextInGroup = [];
            foreach (var item in items)
                if (item.SelectionScopeId is { } group && item.SelectionSequence is { } sequence &&
                    item.Status is DownloadStatus.Queued or DownloadStatus.Interrupted)
                    nextInGroup[group] = Math.Min(nextInGroup.GetValueOrDefault(group, int.MaxValue), sequence);
        }
        bool IsReady(DownloadQueueItem item)
        {
            if (item.Status != DownloadStatus.Queued || admissionOwners.Contains(item.Id) ||
                item.SelectionScopeId is { } scope && activeScopes.Contains(scope)) return false;
            if (nextInGroup is not null && item.SelectionScopeId is { } group && item.SelectionSequence is { } sequence &&
                nextInGroup[group] != sequence) return false;
            if (item.PlaylistJoin is { Parts.IsDefault: false } join && join.Parts.Any(part =>
                items.Any(source => source.Id == part.JobId && (admissionOwners.Contains(source.Id) ||
                    source.Status is DownloadStatus.Queued or DownloadStatus.Interrupted || IsActive(source.Status)))))
                return false;
            if (item.ScheduledStart is not { } schedule || schedule.DueUtc <= utcNow) return true;
            if (nextScheduled is null || schedule.DueUtc < nextScheduled) nextScheduled = schedule.DueUtc;
            return false;
        }

        // Legacy and default-only queues keep the original first-eligible fast path.
        if (!hasCustomPriority)
        {
            foreach (var item in items)
                if (IsReady(item))
                {
                    priorityTurn = priorityTurn == 5 ? 6 : 5;
                    return item;
                }
            nextScheduledStart = nextScheduled;
            return null;
        }
        DownloadQueueItem? normal = null, high = null, low = null;
        var preferred = AdmissionOrder[priorityTurn];
        foreach (var item in items)
        {
            if (!IsReady(item)) continue;
            if (item.Priority == preferred)
            {
                priorityTurn = (priorityTurn + 1) % AdmissionOrder.Length;
                return item;
            }
            switch (item.Priority)
            {
                case DownloadPriority.Normal: normal ??= item; break;
                case DownloadPriority.High: high ??= item; break;
                case DownloadPriority.Low: low ??= item; break;
            }
        }

        for (var offset = 1; offset < AdmissionOrder.Length; offset++)
        {
            var turn = (priorityTurn + offset) % AdmissionOrder.Length;
            var next = AdmissionOrder[turn] switch
            {
                DownloadPriority.High => high,
                DownloadPriority.Low => low,
                _ => normal
            };
            if (next is null) continue;
            priorityTurn = (turn + 1) % AdmissionOrder.Length;
            return next;
        }
        nextScheduledStart = nextScheduled;
        return null;
    }

    internal void ReleaseAdmission(Guid id)
    {
        lock (sync) admissionOwners.Remove(id);
    }

    internal Guid[] SelectIds(Func<DownloadQueueItem, bool> matches)
    {
        lock (sync) return items.Where(matches).Select(item => item.Id).ToArray();
    }

    internal QueueBatchPreview PreviewBatch(QueueBatchAction action, DownloadPriority priority, IReadOnlySet<Guid> selected,
        EffectiveDownloadPreset? preset = null, VodSchedule? scheduledStart = null)
    {
        ValidatePriority(priority);
        if (!Enum.IsDefined(action)) throw new ArgumentOutOfRangeException(nameof(action));
        if (action == QueueBatchAction.ApplyPreset && preset is null) throw new ArgumentNullException(nameof(preset));
        if (scheduledStart is { IsValid: false }) throw new ArgumentOutOfRangeException(nameof(scheduledStart));
        lock (sync) return BuildPreview(action, priority, selected, preset, scheduledStart);
    }

    private QueueBatchPreview BuildPreview(QueueBatchAction action, DownloadPriority priority, IReadOnlySet<Guid> selected,
        EffectiveDownloadPreset? preset, VodSchedule? scheduledStart)
    {
        var found = new Dictionary<Guid, QueueBatchEntry>(selected.Count);
        var move = action is QueueBatchAction.MoveUp or QueueBatchAction.MoveDown;
        var step = action == QueueBatchAction.MoveDown ? -1 : 1;
        var blocker = new bool[3];
        for (var index = step > 0 ? 0 : items.Count - 1; index >= 0 && index < items.Count; index += step)
        {
            var item = items[index];
            var included = selected.Contains(item.Id);
            var skip = included ? GetSkip(item, action, priority, preset, scheduledStart) : QueueBatchSkip.State;
            var lane = (int)item.Priority;
            if (move)
            {
                if (skip != QueueBatchSkip.None) blocker[lane] = true;
                else if (!blocker[lane]) skip = QueueBatchSkip.NoNeighbor;
            }
            if (included) found[item.Id] = new(item.Id, index, item.Status, item.Priority, skip,
                preset is not null ? item.OutputDirectory ?? preset.Directory : null,
                action == QueueBatchAction.Schedule ? item.ScheduledStart : null);
        }
        return new(action, priority, selected.Order().Select(id => found.GetValueOrDefault(id) ??
            new(id, -1, default, default, QueueBatchSkip.Missing)).ToArray(), preset, scheduledStart);
    }

    private QueueBatchSkip GetSkip(DownloadQueueItem item, QueueBatchAction action, DownloadPriority priority, EffectiveDownloadPreset? preset,
        VodSchedule? scheduledStart)
    {
        if (IsActive(item.Status) || admissionOwners.Contains(item.Id) || referenceEdits.Contains(item.Id)) return QueueBatchSkip.Active;
        return action switch
        {
            QueueBatchAction.Remove => QueueBatchSkip.None,
            QueueBatchAction.Retry => CanRetry(item) ? QueueBatchSkip.None : QueueBatchSkip.State,
            _ when item.Status != DownloadStatus.Queued => QueueBatchSkip.State,
            QueueBatchAction.ApplyPreset when item.PlaylistJoin is not null || item.VerifyForPlaylistJoin || item.LocalWorkingAudioApproved || item.SponsorApproval is not null || item.LocalRouteApproval is not null => QueueBatchSkip.State,
            QueueBatchAction.Priority when item.Priority == priority => QueueBatchSkip.NoChange,
            QueueBatchAction.Pause when isPaused => QueueBatchSkip.NoChange,
            QueueBatchAction.Schedule when item.LiveSession is not null || item.SponsorApproval is not null => QueueBatchSkip.State,
            QueueBatchAction.Schedule when item.ScheduledStart == scheduledStart => QueueBatchSkip.NoChange,
            QueueBatchAction.ApplyPreset when preset is null || item.LiveSession is not null ||
                preset.Media?.Output?.CommentOptions is not null && !LocalVideoComments.CanApplyOptions(item) ||
                item.AttemptCount > 0 || item.StartedAt is not null || item.TemporaryFiles.Count > 0 ||
                DownloadOptionCompatibilityValidator.Check(item.RequestedRange, preset.Subtitles, preset.SponsorBlock, preset.Container) != DownloadOptionIssue.None
                => QueueBatchSkip.State,
            _ => QueueBatchSkip.None
        };
    }

    internal async Task<QueueBatchResult> CommitBatchAsync(QueueBatchPreview preview, CancellationToken token = default)
    {
        await checkpointGate.WaitAsync(token).ConfigureAwait(false);
        var ownsPublication = false;
        var resave = false;
        try
        {
            DownloadQueueItem[] proposal;
            DownloadQueueItem[] snapshot;
            long writingRevision;
            var pause = preview.Action == QueueBatchAction.Pause;
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                if (IsReadOnly || Storage.State.IsBlocked || pause && (settings is null || settings.LoadFailed))
                    return QueueBatchResult.Blocked;
                var latest = BuildPreview(preview.Action, preview.Priority, preview.Entries.Select(entry => entry.Id).ToHashSet(),
                    preview.Preset, preview.ScheduledStart);
                if (!latest.Entries.SequenceEqual(preview.Entries)) return QueueBatchResult.Changed;
                if (latest.Eligible == 0) return QueueBatchResult.Empty;

                if (pause)
                {
                    // Closing admission must be immediate. A failed settings write leaves the safety latch closed.
                    isPaused = true;
                    settings!.Current.QueuePaused = true;
                    proposal = snapshot = [];
                }
                else
                {
                    proposal = ApplyBatch(latest);
                    snapshot = proposal.Select(item => item.PersistenceCopy()).ToArray();
                }
                writingRevision = revision;
                publishingBatch = ownsPublication = true;
            }

            try
            {
                if (pause) await settings!.SaveAsync().ConfigureAwait(false);
                else await WriteQueueAsync(snapshot, writingRevision, "BatchEdit", token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!pause && token.IsCancellationRequested) { throw; }
            catch (Exception error) { ReportPersistenceFailure(error); throw; }

            if (!pause)
            {
                lock (sync)
                {
                    items.Clear();
                    items.AddRange(proposal);
                    hasCustomPriority = items.Any(item => item.Priority != DownloadPriority.Normal);
                    resave = revision != writingRevision;
                    revision++;
                    if (!resave) savedRevision = revision;
                }
            }
            return QueueBatchResult.Committed;
        }
        finally
        {
            if (ownsPublication)
                lock (sync) publishingBatch = false;
            checkpointGate.Release();
            if (ownsPublication)
            {
                Changed?.Invoke(this, new QueueChangedEventArgs(preview.Action == QueueBatchAction.Pause
                    ? QueueChangeKind.Pause : QueueChangeKind.Collection));
                if (resave) _ = SaveSafelyAsync();
            }
        }
    }

    private DownloadQueueItem[] ApplyBatch(QueueBatchPreview preview)
    {
        var selected = preview.Entries.Where(entry => entry.Skip == QueueBatchSkip.None).Select(entry => entry.Id).ToHashSet();
        if (preview.Action == QueueBatchAction.Remove)
            return items.Where(item => !selected.Contains(item.Id)).ToArray();

        var proposal = items.ToArray();
        if (preview.Action is QueueBatchAction.MoveUp or QueueBatchAction.MoveDown)
        {
            // Swap across one peer slot within each priority, maintaining the relative order of selected jobs.
            var step = preview.Action == QueueBatchAction.MoveUp ? 1 : -1;
            var previous = new[] { -1, -1, -1 };
            for (var index = step > 0 ? 0 : proposal.Length - 1; index >= 0 && index < proposal.Length; index += step)
            {
                var lane = (int)proposal[index].Priority;
                var adjacent = previous[lane];
                if (adjacent >= 0 && selected.Contains(proposal[index].Id) && !selected.Contains(proposal[adjacent].Id))
                    (proposal[adjacent], proposal[index]) = (proposal[index], proposal[adjacent]);
                previous[lane] = index;
            }
        }
        else
        {
            var legacy = settings?.Current.LegacyArguments;
            for (var index = 0; index < proposal.Length; index++)
            {
                if (!selected.Contains(proposal[index].Id)) continue;
                var item = proposal[index].PersistenceCopy();
                if (preview.Action == QueueBatchAction.Priority) item.Priority = preview.Priority;
                else if (preview.Action == QueueBatchAction.Schedule) item.ScheduledStart = preview.ScheduledStart;
                else if (preview.Preset is { } preset)
                {
                    item.QualityPresetId = preset.Quality.Id;
                    item.PreferredVideoContainer = preset.Container;
                    item.SubtitleOptions = preset.Subtitles.Copy();
                    item.SubtitleProvenance = preset.SubtitleLevel;
                    item.SponsorBlockOptions = preset.SponsorBlock.Copy();
                    item.SelectedFormats = null;
                    item.EstimatedSizeBytes = null;
                    (preset with { Directory = item.OutputDirectory ?? preset.Directory }).ApplyOutput(item);
                    if (legacy is not null)
                        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, legacy);
                }
                else ResetForRetry(item);
                proposal[index] = item;
            }
        }
        return proposal;
    }
}
