using System.Diagnostics;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed record QueueBatchAddResult(int Added, int DuplicatesSkipped);

public sealed partial class DownloadQueueService
{
    private readonly IQueuePersistence persistence;
    private readonly IAppLogger logger;
    private readonly SettingsService? settings;
    private readonly Func<bool>? dependencyAvailability;
    private readonly object sync = new();
    private readonly List<DownloadQueueItem> items = [];
    private readonly HashSet<Guid> referenceEdits = [];
    private bool isPaused;
    private readonly SemaphoreSlim checkpointGate = new(1, 1);
    private readonly SemaphoreSlim recoveryGate = new(1, 1);
    private long revision, savedRevision;
    private long observedTransferBytes;
    internal long ObservedTransferBytes { get { lock (sync) return observedTransferBytes; } }
    public QueueStorageSafety Storage { get; }
    public bool LoadFailed { get; private set; }
    internal int Count { get { lock (sync) return items.Count; } }
    internal Task<string> ReadRawMetadataAsync(DownloadQueueItem item, CancellationToken token = default) =>
        persistence.ReadRawMetadataAsync(item, token);
    public bool IsReadOnly => LoadFailed || persistence.LoadFailed || dependencyAvailability?.Invoke() == false;
    public bool HasUnsavedChanges { get { lock (sync) return revision != savedRevision; } }

    public DownloadQueueService(IQueuePersistence persistence, IAppLogger logger, SettingsService? settings = null,
        QueueStorageSafety? storage = null, Func<bool>? dependencyAvailability = null)
    {
        this.persistence = persistence; this.logger = logger; this.settings = settings;
        this.dependencyAvailability = dependencyAvailability;
        isPaused = settings?.Current.QueuePaused ?? false;
        Storage = storage ?? new();
        Storage.Changed += (_, _) =>
        {
            bool savePause = false;
            lock (sync)
            {
                if (Storage.State.IsBlocked && !isPaused) { isPaused = true; savePause = settings is not null; }
            }
            if (savePause)
            {
                settings!.Current.QueuePaused = true;
                _ = SavePauseSafelyAsync();
            }
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Pause));
        };
    }

    public event EventHandler<QueueChangedEventArgs>? Changed;

    public bool IsPaused
    {
        get { lock (sync) return IsReadOnly || isPaused || Storage.State.IsBlocked; }
    }

    public IReadOnlyList<DownloadQueueItem> Snapshot()
    {
        lock (sync)
            return items.ToArray();
    }

    internal (IReadOnlyList<(DownloadQueueItem Item, int Position)> Items, int Total) ReadPage(
        int offset, int size, Func<DownloadQueueItem, bool> matches, CancellationToken token)
    {
        lock (sync)
        {
            var page = new List<(DownloadQueueItem, int)>(size);
            int total = 0;
            for (var index = 0; index < items.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var item = items[index];
                if (!matches(item)) continue;
                if (total >= offset && page.Count < size) page.Add((item, index + 1));
                total++;
            }
            return (page, total);
        }
    }

    public IReadOnlyList<DownloadNotificationState> NotificationSnapshot()
    {
        lock (sync) return items.Select(DownloadNotificationState.From).ToArray();
    }

    public IReadOnlyList<QueueProgressItem> ProgressSnapshot()
    {
        lock (sync) return items.Select(QueueProgressItem.From).ToArray();
    }

    internal (int Waiting, int Active, int Completed) StatusCounts()
    {
        lock (sync)
        {
            int waiting = 0, active = 0, completed = 0;
            foreach (var item in items)
            {
                switch (item.Status)
                {
                    case DownloadStatus.Queued or DownloadStatus.Waiting: waiting++; break;
                    case DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing:
                        active++; break;
                    case DownloadStatus.Completed: completed++; break;
                }
            }
            return (waiting, active, completed);
        }
    }

    internal QueueProgressSummary ReadProgressSummary()
    {
        lock (sync)
        {
            var accumulator = new QueueProgressSummary.Accumulator();
            foreach (var item in items)
                accumulator.Add(item.Status, item.EstimatedSizeBytes, item.TotalBytes, item.DownloadedBytes,
                    item.SpeedBytesPerSecond, QueueProgressItem.MayHaveSeparateStreams(item));
            return accumulator.Complete(IsPaused);
        }
    }

    /// <summary>Copies only selected jobs. The canonical list is scanned once under its existing lock.</summary>
    public IReadOnlyList<QueueProgressItem> ProgressSnapshot(IReadOnlySet<Guid> selectedIds)
    {
        if (selectedIds.Count == 0) return [];
        lock (sync) return items.Where(item => selectedIds.Contains(item.Id)).Select(QueueProgressItem.From).ToArray();
    }

    public DownloadQueueItem? Find(Guid id)
    {
        lock (sync)
            return items.FirstOrDefault(item => item.Id == id);
    }

    internal IReadOnlySet<string> PendingDuplicateSources(IReadOnlySet<string> searched, CancellationToken token)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (searched.Count == 0) return found;
        lock (sync)
        {
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial) continue;
                if (HistoryDuplicateGuidance.Identity(item.SourceUrl) is { } key && searched.Contains(key)) found.Add(key);
                if (found.Count == searched.Count) break;
            }
        }
        return found;
    }

    public bool ContainsPendingOrActive(
        string videoId,
        string qualityPresetId,
        PreferredVideoContainer preferredVideoContainer = PreferredVideoContainer.Auto,
        MediaTimeRange? requestedRange = null,
        SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null,
        YtDlpMediaIntent? media = null)
    {
        lock (sync)
            return items.Any(item =>
                item.LocalSponsor is null && string.Equals(item.VideoId, videoId, StringComparison.Ordinal) &&
                string.Equals(item.QualityPresetId, qualityPresetId, StringComparison.OrdinalIgnoreCase) &&
                item.PreferredVideoContainer == preferredVideoContainer &&
                (item.RequestedRange ?? MediaTimeRange.Full) == (requestedRange ?? MediaTimeRange.Full) &&
                (subtitles is null && sponsorBlock is null || EnhancementKey(item.SubtitleOptions, item.SponsorBlockOptions) ==
                    EnhancementKey(subtitles, sponsorBlock)) &&
                YtDlpJobOptions.MediaForEditing(item) == media &&
                item.Status is not (DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial));
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DownloadQueueItem> loaded;
        try { loaded = await persistence.LoadAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception error)
        {
            LoadFailed = true;
            ReportPersistenceFailure(error);
            throw;
        }
        ApplyLoadedQueue(loaded);
    }

    // AppServices passes only the result of this queue's validated persistence load.
    internal void ApplyLoadedQueue(IReadOnlyList<DownloadQueueItem> loaded)
    {
        if (persistence.LoadFailed)
        {
            LoadFailed = true;
            ReportPersistenceFailure(new IOException("Saved queue could not be loaded; original data is retained."));
            return;
        }
        if (!IsReadOnly && loaded.Any(item => item.LiveSession is not null))
        {
            LoadFailed = true;
            ReportPersistenceFailure(new IOException("Legacy LIVE migration is incomplete; original queue is retained until both stores can be recovered."));
            return;
        }
        lock (sync)
        {
            if (publishingBatch) throw new InvalidOperationException("Queue.Batch.Changed");
            items.Clear();
            admissionOwners.Clear();
            priorityTurn = 0;
            hasCustomPriority = false;
            hasOrderedGroups = false;
            foreach (var item in loaded)
            {
                if (!Enum.IsDefined(item.Priority)) item.Priority = DownloadPriority.Normal;
                hasCustomPriority |= item.Priority != DownloadPriority.Normal;
                hasOrderedGroups |= item.SelectionSequence.HasValue;
                if (!IsReadOnly && (IsActive(item.Status) ||
                    (item.Status == DownloadStatus.Interrupted && settings?.Current.AutoResumeAfterRestart == true)))
                {
                    // A legacy crash during the final move leaves no ownership record. Preserve
                    // that uncertainty across both automatic restart and a later manual retry.
                    var missingPublication = item.FailureMessageKey == "OutputOptions.InvalidJournal" ||
                        item.Status == DownloadStatus.Finalizing && item.PlaylistJoin is null &&
                        persistence is QueuePersistenceService store && !store.HasPublicationJournal(item);
                    item.Status = !missingPublication && settings?.Current.AutoResumeAfterRestart == true
                        ? DownloadStatus.Queued : DownloadStatus.Interrupted;
                    item.StatusMessage = "Interrupted; resumable data was preserved";
                    item.StatusMessageKey = missingPublication ? "OutputOptions.InvalidJournal" : "Queue.Detail.Interrupted";
                    item.SpeedBytesPerSecond = null;
                    item.Eta = null;
                    item.AttemptCount = 0;
                    item.MaximumAttempts = 0;
                    item.RetryDelaySeconds = 0;
                    item.FailureMessageKey = missingPublication ? "OutputOptions.InvalidJournal" : null;
                    item.FailureTechnicalSummary = null;
                    item.FailureCategory = null;
                    item.FailureHttpStatus = null;
                    item.ErrorMessage = null;
                }
                items.Add(item);
            }
        }
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection));
    }

    public void Add(DownloadQueueItem item)
    {
        ThrowIfLoadFailed();
        ArgumentNullException.ThrowIfNull(item);
        EnsureVod(item);
        ValidatePriority(item.Priority);
        DownloadOptionCompatibilityValidator.EnsureSupported(item.RequestedRange, item.SubtitleOptions,
            item.SponsorBlockOptions, item.PreferredVideoContainer);
        if (settings is not null)
        {
            item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, settings.Current.LegacyArguments);
            if (item.MediaIntent?.Output is not null || item.LocalSponsor is not null || item.LocalWorkingAudioApproved ||
                item.MediaIntent?.Workflow?.Archive is { Mode: not DownloadArchiveMode.Disabled })
                item.OutputDirectory = DownloadOutputPolicy.NormalizeDirectory(item.OutputDirectory ?? settings.Current.FinalOutputDirectory);
        }
        lock (sync)
        {
            if (publishingBatch) throw new InvalidOperationException("Queue.Batch.Changed");
            items.Add(item);
            hasCustomPriority |= item.Priority != DownloadPriority.Normal;
            hasOrderedGroups |= item.SelectionSequence.HasValue;
            revision++;
        }
        logger.Info($"Queue item added: {item.Id}, media={item.VideoId}.");
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection, item.Id));
        _ = SaveSafelyAsync();
    }

    public QueueBatchAddResult AddRangeSkippingDuplicates(IReadOnlyList<DownloadQueueItem> candidates)
    {
        ThrowIfLoadFailed();
        var prepared = PrepareAdditions(candidates);
        List<DownloadQueueItem> accepted;
        lock (sync)
        {
            if (publishingBatch) throw new InvalidOperationException("Queue.Batch.Changed");
            accepted = SelectAdditions(prepared);
            PublishAdditions(accepted);
        }
        var duplicates = candidates.Count - accepted.Count;
        if (accepted.Count > 0)
        {
            logger.Info($"Added {accepted.Count} queue items in one batch; skipped {duplicates} duplicates.");
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection, accepted[^1].Id));
            _ = SaveSafelyAsync();
        }
        return new QueueBatchAddResult(accepted.Count, duplicates);
    }

    private sealed record PreparedAdditions(IReadOnlyList<DownloadQueueItem> Candidates,
        System.Text.Json.JsonElement?[] Snapshots, string?[] Destinations);

    private PreparedAdditions PrepareAdditions(IReadOnlyList<DownloadQueueItem> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var legacy = settings?.Current.LegacyArguments;
        var snapshots = new System.Text.Json.JsonElement?[candidates.Count];
        var destinations = new string?[candidates.Count];
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            ArgumentNullException.ThrowIfNull(candidate);
            EnsureVod(candidate);
            ValidatePriority(candidate.Priority);
            DownloadOptionCompatibilityValidator.EnsureSupported(candidate.RequestedRange, candidate.SubtitleOptions,
                candidate.SponsorBlockOptions, candidate.PreferredVideoContainer);
            if (legacy is not null)
                snapshots[index] = YtDlpJobOptions.Capture(candidate, legacy);
            if (settings is not null && (candidate.MediaIntent?.Output is not null || candidate.LocalSponsor is not null || candidate.LocalWorkingAudioApproved ||
                candidate.MediaIntent?.Workflow?.Archive is { Mode: not DownloadArchiveMode.Disabled }))
                destinations[index] = DownloadOutputPolicy.NormalizeDirectory(candidate.OutputDirectory ?? settings.Current.FinalOutputDirectory);
        }
        return new(candidates, snapshots, destinations);
    }

    // Both synchronous adds and durable submissions use this eligibility policy
    // under sync. Selection alone cannot expose new work to the processor.
    private List<DownloadQueueItem> SelectAdditions(PreparedAdditions prepared)
    {
        var accepted = new List<DownloadQueueItem>();
        var existingIds = items.Select(item => item.Id).ToHashSet();
        var activeKeys = items
            .Where(item => item.Status is not (DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial))
            .Select(item => (item.VideoId, Quality: (item.QualityPresetId ?? string.Empty).ToUpperInvariant(), item.PreferredVideoContainer,
                Range: item.RequestedRange ?? MediaTimeRange.Full, Enhancements: EnhancementKey(item.SubtitleOptions, item.SponsorBlockOptions),
                item.LocalSponsor?.Revision, item.LocalSponsor?.Mode, item.LocalSponsor?.Categories,
                Media: YtDlpJobOptions.MediaForEditing(item)))
            .ToHashSet();
        for (var index = 0; index < prepared.Candidates.Count; index++)
        {
            var item = prepared.Candidates[index];
            // A Batch task keeps its identity after a restart, even if it is terminal.
            if (!existingIds.Add(item.Id)) continue;
            var key = (item.VideoId, Quality: (item.QualityPresetId ?? string.Empty).ToUpperInvariant(), item.PreferredVideoContainer,
                Range: item.RequestedRange ?? MediaTimeRange.Full, Enhancements: EnhancementKey(item.SubtitleOptions, item.SponsorBlockOptions),
                item.LocalSponsor?.Revision, item.LocalSponsor?.Mode, item.LocalSponsor?.Categories,
                Media: YtDlpJobOptions.MediaForEditing(item));
            if (!activeKeys.Add(key)) continue;
            if (prepared.Snapshots[index] is { } snapshot) item.YtDlpOptionSnapshot = snapshot;
            if (prepared.Destinations[index] is { } destination) item.OutputDirectory = destination;
            accepted.Add(item);
        }
        return accepted;
    }

    private void PublishAdditions(List<DownloadQueueItem> accepted)
    {
        foreach (var item in accepted)
        {
            items.Add(item);
            hasCustomPriority |= item.Priority != DownloadPriority.Normal;
            hasOrderedGroups |= item.SelectionSequence.HasValue;
            revision++;
        }
    }

    internal long LocationRevision { get; private set; }

    internal IDisposable HoldCompleted(DownloadQueueItem item)
    {
        lock (sync)
        {
            if (IsReadOnly || item.Status != DownloadStatus.Completed || !items.Contains(item) || !referenceEdits.Add(item.Id))
                throw new IOException("Refresh.Changed");
            return new CompletedEdit(this, item.Id);
        }
    }

    private sealed class CompletedEdit(DownloadQueueService queue, Guid id) : IDisposable
    {
        public void Dispose() { lock (queue.sync) queue.referenceEdits.Remove(id); }
    }

    public bool Remove(Guid id)
    {
        if (IsReadOnly) return false;
        bool removed;
        lock (sync)
        {
            if (publishingBatch) return false;
            var item = items.FirstOrDefault(candidate => candidate.Id == id);
            removed = item is not null &&
                !IsActive(item.Status) && !admissionOwners.Contains(id) && !referenceEdits.Contains(id) && items.Remove(item);
            if (removed) revision++;
        }
        if (removed)
        {
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection, id));
            _ = SaveSafelyAsync();
        }
        return removed;
    }

    public int RemoveAllPending()
    {
        if (IsReadOnly) return 0;
        int count;
        lock (sync)
        {
            if (publishingBatch) return 0;
            count = items.RemoveAll(item => item.Status == DownloadStatus.Queued && !admissionOwners.Contains(item.Id));
            if (count > 0) revision++;
        }
        if (count > 0)
        {
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection));
            _ = SaveSafelyAsync();
        }
        return count;
    }

    public bool Move(Guid id, int targetIndex)
    {
        if (IsReadOnly) return false;
        lock (sync)
        {
            if (publishingBatch) return false;
            var index = items.FindIndex(item => item.Id == id);
            if (index < 0 || IsActive(items[index].Status))
                return false;
            targetIndex = Math.Clamp(targetIndex, 0, items.Count - 1);
            if (targetIndex == index)
                return false;
            var item = items[index];
            items.RemoveAt(index);
            items.Insert(targetIndex, item);
            revision++;
        }

        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Order, id));
        _ = SaveSafelyAsync();
        return true;
    }

    public bool MoveBy(Guid id, int offset)
    {
        lock (sync)
        {
            var index = items.FindIndex(item => item.Id == id);
            if (index < 0 || offset == 0) return false;
            var priority = items[index].Priority;
            var remaining = Math.Abs((long)offset);
            var target = index;
            var step = Math.Sign(offset);
            for (var candidate = index + step; candidate >= 0 && candidate < items.Count; candidate += step)
            {
                if (items[candidate].Priority != priority) continue;
                target = candidate;
                if (--remaining == 0) break;
            }
            return Move(id, target);
        }
    }

    public bool Retry(Guid id)
    {
        if (IsReadOnly) return false;
        lock (sync)
        {
            if (publishingBatch) return false;
            var item = items.FirstOrDefault(candidate => candidate.Id == id);
            if (item is null || !CanRetry(item) || admissionOwners.Contains(id))
                return false;
            ResetForRetry(item);
            revision++;
        }

        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Item, id, DownloadStatus.Queued));
        _ = SaveSafelyAsync();
        return true;
    }


    public void SetPaused(bool paused)
    {
        if (IsReadOnly) return;
        if (!paused && Storage.State.IsBlocked) { _ = ResumeAsync(); return; }
        lock (sync)
        {
            if (publishingBatch || isPaused == paused)
                return;
            isPaused = paused;
        }
        if (settings is not null)
        {
            settings.Current.QueuePaused = paused;
            _ = SavePauseSafelyAsync();
        }
        logger.Info(paused ? "Queue paused." : "Queue resumed.");
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Pause));
    }

    internal DownloadQueueItem? TryTakeNext() => TryTakeNext(DateTimeOffset.UtcNow, out _);

    internal DownloadQueueItem? TryTakeNext(DateTimeOffset utcNow, out DateTimeOffset? nextScheduledStart)
    {
        DownloadQueueItem? item;
        nextScheduledStart = null;
        lock (sync)
        {
            if (IsReadOnly || isPaused || publishingBatch || Storage.State.IsBlocked)
                return null;
            item = ChooseNextItem(utcNow, out nextScheduledStart);
            if (item is not null)
            {
                admissionOwners.Add(item.Id);
                item.Status = DownloadStatus.Waiting;
                item.StatusMessage = "Preparing download";
                item.StatusMessageKey = "Queue.Detail.Preparing";
                item.StartedAt = utcNow;
                revision++;
            }
        }
        if (item is not null)
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Item, item.Id, DownloadStatus.Waiting));
        return item;
    }

    internal void Update(Guid id, Action<DownloadQueueItem> update, bool persist = false, bool saveInBackground = true)
    {
        DownloadStatus status;
        var stoppedScope = false;
        lock (sync)
        {
            var item = items.FirstOrDefault(candidate => candidate.Id == id)
                ?? throw new InvalidOperationException("The queue item no longer exists.");
            var previousTransferBytes = item.ObservedTransferBytes;
            update(item);
            // Count real progress notifications even when a job finishes/removes
            // between UI timer ticks. This counter is never loaded or persisted.
            if (item.ObservedTransferBytes > previousTransferBytes)
                observedTransferBytes += Math.Min(item.ObservedTransferBytes - previousTransferBytes, long.MaxValue - observedTransferBytes);
            status = item.Status;
            var archiveStop = status == DownloadStatus.Cancelled && item.SelectionStopOnArchive && item.StatusMessageKey == "Archive.Existing";
            if (item.SelectionScopeId is { } scope && (status == DownloadStatus.Failed && item.SelectionErrorLimit is { } limit &&
                items.Count(other => other.SelectionScopeId == scope && other.Status == DownloadStatus.Failed &&
                    other.SelectionInputIndex == item.SelectionInputIndex) >= limit || archiveStop))
            {
                foreach (var member in items.Where(other => other.SelectionScopeId == scope &&
                    (other.Status == DownloadStatus.Queued || item.SelectionSequence is not null && other.Status == DownloadStatus.Interrupted) &&
                    (item.SelectionSequence is null || other.SelectionSequence > item.SelectionSequence &&
                        (archiveStop && item.SelectionBreakPerInput == false || other.SelectionInputIndex == item.SelectionInputIndex))))
                {
                    member.Status = DownloadStatus.Cancelled;
                    member.StatusMessageKey = archiveStop && item.SelectionSequence is not null ? "Selection.GroupArchiveStop" : "Selection.ScopeStopped";
                    stoppedScope = true;
                }
                persist |= stoppedScope;
            }
            if (persist) revision++;
        }
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Item, id, status));
        if (stoppedScope) Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection));
        if (persist && (saveInBackground || stoppedScope))
            _ = SaveSafelyAsync("Status." + status);
    }

    public Task SaveAsync(CancellationToken cancellationToken = default) => SaveCheckpointAsync(true, cancellationToken, "Explicit");

    /// <summary>Updates completed media references without replacing queue identities or statuses.</summary>
    public async Task RelocateCompletedPathsAsync(IReadOnlyDictionary<string, string> replacements, CancellationToken token = default)
    {
        ThrowIfLoadFailed();
        await checkpointGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var lookup = new Dictionary<string, string>(replacements, StringComparer.OrdinalIgnoreCase);
            DownloadQueueItem[] snapshot; long writingRevision;
            lock (sync)
            {
                if (items.Any(item => item.FinalFile is { } file && lookup.ContainsKey(file) && item.Status != DownloadStatus.Completed))
                    throw new IOException("Organizer.Error.Active");
                snapshot = items.Select(item => item.PersistenceCopy()).ToArray();
                foreach (var item in snapshot)
                    if (item.FinalFile is { } file && lookup.TryGetValue(file, out var destination))
                    {
                        item.FinalFile = destination;
                        item.Artifacts = DownloadArtifactPublisher.Relocate(item.Artifacts, lookup);
                    }
                writingRevision = revision;
            }
            try { await WriteQueueAsync(snapshot, writingRevision, "Relocate", token).ConfigureAwait(false); }
            catch (Exception error) { ReportPersistenceFailure(error); throw; }
            lock (sync)
            {
                foreach (var item in items)
                    if (item.Status == DownloadStatus.Completed && item.FinalFile is { } file && lookup.TryGetValue(file, out var destination))
                    {
                        item.FinalFile = destination;
                        item.Artifacts = DownloadArtifactPublisher.Relocate(item.Artifacts, lookup);
                    }
                revision++;
                LocationRevision++;
                // Concurrent queue changes were not in this snapshot; keep them dirty.
                if (writingRevision + 1 == revision) savedRevision = revision;
            }
        }
        finally { checkpointGate.Release(); }
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection));
    }

    internal async Task CommitRelinkAsync(HistoryRelinkIntent intent, bool recovery,
        Func<Task> updateHistory, CancellationToken token)
    {
        ThrowIfLoadFailed();
        await checkpointGate.WaitAsync(token).ConfigureAwait(false);
        var changed = false;
        try
        {
            lock (sync)
            {
                Validate();
                referenceEdits.Add(intent.Id);
            }
            await updateHistory().ConfigureAwait(false);
            DownloadQueueItem[] snapshot;
            long writingRevision;
            lock (sync)
            {
                var item = Validate();
                if (item is null || OrganizerPathSafety.Comparer.Equals(item.FinalFile, intent.Target)) return;
                snapshot = items.Select(entry => entry.PersistenceCopy()).ToArray();
                snapshot.First(entry => entry.Id == intent.Id).FinalFile = intent.Target;
                writingRevision = revision;
            }
            try { await WriteQueueAsync(snapshot, writingRevision, "Relink", token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) { ReportPersistenceFailure(error); throw; }
            lock (sync)
            {
                items.First(entry => entry.Id == intent.Id).FinalFile = intent.Target;
                revision++;
                if (writingRevision + 1 == revision) savedRevision = revision;
                changed = true;
            }
        }
        finally
        {
            lock (sync) referenceEdits.Remove(intent.Id);
            checkpointGate.Release();
            if (changed) Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection));
        }
        DownloadQueueItem? Validate()
        {
            ThrowIfLoadFailed();
            Storage.ThrowIfBlocked();
            var work = items.Find(item => item.Id == intent.Id);
            if (intent.HadQueueReference != (work is not null) || work is not null &&
                (work.Status != DownloadStatus.Completed || work.LiveSession is not null || admissionOwners.Contains(work.Id) ||
                 !(OrganizerPathSafety.Comparer.Equals(work.FinalFile, intent.Original) ||
                   recovery && OrganizerPathSafety.Comparer.Equals(work.FinalFile, intent.Target))) ||
                items.Any(item => item.Id != intent.Id && (OrganizerPathSafety.Comparer.Equals(item.FinalFile, intent.Original) ||
                    OrganizerPathSafety.Comparer.Equals(item.FinalFile, intent.Target))))
                throw new IOException("Organizer.Error.Changed");
            return work;
        }
    }

    private async Task SaveCheckpointAsync(bool retryDegraded, CancellationToken cancellationToken = default, string reason = "Mutation")
    {
        ThrowIfLoadFailed();
        await checkpointGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfLoadFailed();
            if (!retryDegraded && Storage.State.PersistenceDegraded) return;
            lock (sync) { if (!retryDegraded && savedRevision == revision) return; }
            try
            {
                DownloadQueueItem[] snapshot; long writingRevision;
                lock (sync) { snapshot = items.Select(item => item.PersistenceCopy()).ToArray(); writingRevision = revision; }
                await WriteQueueAsync(snapshot, writingRevision, reason, cancellationToken).ConfigureAwait(false);
                lock (sync) savedRevision = writingRevision;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) { ReportPersistenceFailure(error); throw; }
        }
        finally { checkpointGate.Release(); }
    }

    private async Task WriteQueueAsync(DownloadQueueItem[] snapshot, long writingRevision, string reason, CancellationToken token)
    {
        var measured = logger.IsEnabled(DiagnosticLevel.Debug);
        var observer = QueueStoreTrace.Observer;
        var started = measured || observer is not null ? Stopwatch.GetTimestamp() : 0;
        var wrote = true;
        if (reason == "Explicit" && !Storage.State.IsBlocked && persistence is QueuePersistenceService store)
            wrote = await store.SaveIfDifferentAsync(snapshot, token).ConfigureAwait(false);
        else
            await persistence.SaveAsync(snapshot, token).ConfigureAwait(false);
        observer?.Invoke(new(reason, snapshot.Length, wrote ? (persistence as QueuePersistenceService)?.SavedLength : 0,
            writingRevision, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        if (measured) logger.Event(new(DiagnosticModule.Queue, DiagnosticStage.Save, DiagnosticOutcome.Completed,
            DiagnosticLevel.Debug, DurationMs: (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            Counts: new(Items: snapshot.Length)));
    }

    /// <summary>Explicit recovery only: probe, durable runtime checkpoint, then reopen admission.</summary>
    public async Task<bool> ResumeAsync(CancellationToken token = default)
    {
        // A write probe cannot recover data that was never read. Recovery requires
        // repairing/restoring the original file and reopening the profile.
        if (IsReadOnly) return false;
        await recoveryGate.WaitAsync(token).ConfigureAwait(false);
        var resumed = false;
        try
        {
            var failureVersion = Storage.State.FailureVersion;
            try
            {
                try { await Storage.CheckWritableAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
                catch (Exception probeError)
                {
                    Storage.Report(probeError);
                    logger.Warning($"Queue recovery write probe failed ({probeError.GetType().Name}); admission remains paused.");
                    return false; // An unavailable output folder is not proof that queue.json failed to save.
                }
                // Active phase transitions may mutate the queue during a save. Never
                // clear degraded state on a stale checkpoint; bound reconciliation.
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    await SaveCheckpointAsync(true, token, "Recovery").ConfigureAwait(false);
                    if (!HasUnsavedChanges) break;
                }
                if (HasUnsavedChanges) return false;
                if (settings is not null)
                {
                    settings.Current.QueuePaused = false;
                    await settings.SaveAsync(token).ConfigureAwait(false);
                }
                lock (sync)
                {
                    if (IsReadOnly || revision != savedRevision || Storage.State.FailureVersion != failureVersion) return false;
                    if (!Storage.Recover(failureVersion)) return false;
                    isPaused = false;
                }
                resumed = true;
                logger.Info("Queue storage recovery checkpoint succeeded; admission resumed.");
                Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Pause));
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
            catch (Exception error) { ReportPersistenceFailure(error); return false; }
        }
        finally
        {
            // A new failure/transition during the checkpoint must not leave a
            // persisted unpause which could reopen admission after restart.
            if (!resumed && settings is not null && !settings.Current.QueuePaused)
            {
                settings.Current.QueuePaused = true;
                await SavePauseSafelyAsync().ConfigureAwait(false);
            }
            recoveryGate.Release();
        }
    }

    internal async Task CheckpointBeforeStartAsync(CancellationToken token)
    {
        Storage.ThrowIfBlocked();
        await SaveCheckpointAsync(false, token, "BeforeStart").ConfigureAwait(false);
        Storage.ThrowIfBlocked();
    }

    public void ReportStorageFailure(Exception error, string? directory = null)
    {
        if (Storage.Report(error, directory: directory))
        {
            logger.Warning($"Queue admission stopped: storage={Storage.State.Kind}; active processes and recovery data are retained.");
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Pause));
        }
    }

    private void ReportPersistenceFailure(Exception error)
    {
        if (Storage.Report(error, persistence: true))
        {
            logger.Error("Queue persistence degraded; new jobs are blocked until a successful explicit recovery checkpoint.", error);
            Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Pause));
        }
    }

    internal async Task SaveSafelyAsync(string reason = "Mutation")
    {
        // No per-progress/per-job retry storm on a known failing disk. Resume is
        // the bounded explicit retry boundary; dirty runtime state remains owned.
        if (IsReadOnly || Storage.State.PersistenceDegraded) return;
        try { await SaveCheckpointAsync(false, reason: reason).ConfigureAwait(false); }
        catch (Exception) { /* SaveAsync recorded and latched the actual failure. */ }
    }

    private async Task SavePauseSafelyAsync()
    {
        try { await settings!.SaveAsync().ConfigureAwait(false); }
        catch (Exception ex) { ReportPersistenceFailure(ex); }
    }

    private static bool IsActive(DownloadStatus status) => status is
        DownloadStatus.Waiting or DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or
        DownloadStatus.Merging or DownloadStatus.Finalizing;

    private static bool CanRetry(DownloadQueueItem item) => item.Status is
        DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial or DownloadStatus.Interrupted &&
        (item.SelectionSequence is null || item.StatusMessageKey is not ("Selection.GroupArchiveStop" or "Selection.ScopeStopped"));

    private static void ResetForRetry(DownloadQueueItem item)
    {
        item.Status = DownloadStatus.Queued;
        item.StatusMessage = "Queued for retry";
        item.StatusMessageKey = "Queue.Detail.Retry";
        item.ErrorMessage = null;
        if (item.FailureMessageKey != "OutputOptions.InvalidJournal") item.FailureMessageKey = null;
        item.FailureTechnicalSummary = null;
        item.FailureCategory = null;
        item.FailureHttpStatus = null;
        item.AttemptCount = 0;
        item.MaximumAttempts = 0;
        item.RetryDelaySeconds = 0;
        if (item.QualityPresetId != QualityPreset.Original.Id) item.SelectedFormats = null;
        item.ProgressPercent = 0;
        item.DownloadedBytes = null;
        item.TotalBytes = null;
        item.SpeedBytesPerSecond = null;
        item.Eta = null;
        item.StartedAt = null;
        item.CompletedAt = null;
        item.HasPostProcessingWarnings = false;
    }

    private void ThrowIfLoadFailed()
    {
        if (IsReadOnly)
            throw new IOException("Queue or its canonical dependencies could not be loaded; preserve original files and restart after recovery.");
    }

    private static void EnsureVod(DownloadQueueItem item)
    {
        if (item.LiveSession is not null || item.Status is DownloadStatus.WaitingForLive or
            DownloadStatus.RecordingLive or DownloadStatus.ReconnectingLive)
            throw new InvalidOperationException("LIVE sessions belong to LiveSessionService, not the VOD queue.");
    }

    private static string EnhancementKey(SubtitleOptions? subtitles, SponsorBlockOptions? sponsorBlock)
    {
        subtitles ??= new();
        sponsorBlock ??= new();
        var subtitleKey = subtitles.Enabled
            ? $"{subtitles.Source}:{string.Join(',', subtitles.Languages.Select(value => value.ToLowerInvariant()).Order(StringComparer.Ordinal))}:" +
              $"{subtitles.Format}:{subtitles.Embed}:{subtitles.KeepFiles}"
            : "off";
        var sponsorKey = sponsorBlock.Mode != SponsorBlockMode.Off
            ? $"{sponsorBlock.Mode}:{string.Join(',', sponsorBlock.Categories.Select(value => value.ToLowerInvariant()).Order(StringComparer.Ordinal))}"
            : "off";
        return $"{subtitleKey}|{sponsorKey}";
    }
}
