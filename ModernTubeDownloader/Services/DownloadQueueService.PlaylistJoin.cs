using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed partial class DownloadQueueService
{
    internal async Task<Guid> AddPlaylistJoinAsync(string title, PlaylistJoinPlan plan,
        IReadOnlyList<DownloadQueueItem> newSources, CancellationToken token)
    {
        PlaylistJoinService.Validate(plan);
        var job = new DownloadQueueItem
        {
            Title = title, PlaylistJoin = plan, OutputDirectory = plan.Directory,
            StatusMessageKey = "Join.Waiting", StatusMessage = "Waiting for playlist parts"
        };
        var ownsPublication = false;
        var added = false;
        var resave = false;
        await checkpointGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            DownloadQueueItem[] snapshot;
            long writingRevision;
            lock (sync)
            {
                ThrowIfLoadFailed();
                Storage.ThrowIfBlocked();
                if (items.Any(existing => existing.PlaylistJoin is { } approved &&
                    approved.ImportId == plan.ImportId && OrganizerPathSafety.Comparer.Equals(approved.Directory, plan.Directory) &&
                    OrganizerPathSafety.Comparer.Equals(approved.FileName, plan.FileName) && approved.Parts.Select(p => p.Position)
                        .SequenceEqual(plan.Parts.Select(p => p.Position))))
                    throw new PlaylistJoinException("Join.Duplicate");
                var legacy = settings?.Current.LegacyArguments;
                var keys = newSources.Select(source => source.Id).ToHashSet();
                if (keys.Count != newSources.Count || newSources.Any(source => source.PlaylistJoin is not null ||
                    !source.VerifyForPlaylistJoin || source.Status != DownloadStatus.Queued || source.PlaylistImportId != plan.ImportId ||
                    items.Any(previous => previous.Id == source.Id) ||
                    !plan.Parts.Any(part => part.JobId == source.Id && PlaylistJoinService.MatchesJob(plan, part, source))))
                    throw new PlaylistJoinException("Join.Invalid");
                foreach (var source in newSources)
                {
                    if (items.Any(existing => existing.VideoId == source.VideoId && existing.SourceUrl == source.SourceUrl &&
                        existing.Status is not (DownloadStatus.Completed or DownloadStatus.Partial or DownloadStatus.Cancelled or DownloadStatus.Failed) &&
                        PlaylistJoinService.Variant(existing) == PlaylistJoinService.Variant(source)))
                        throw new PlaylistJoinException("Join.DuplicatePart", source.PlaylistIndex);
                    if (legacy is not null) source.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(source, legacy);
                }
                foreach (var part in plan.Parts.Where(part => part.Receipt is null && !keys.Contains(part.JobId)))
                    if (!items.Any(existing => PlaylistJoinService.MatchesJob(plan, part, existing)))
                        throw new PlaylistJoinException("Join.Missing", part.Position);
                snapshot = [.. items.Concat(newSources).Append(job).Select(item => item.PersistenceCopy())];
                writingRevision = revision;
                publishingBatch = ownsPublication = true;
            }
            try
            {
                await WriteQueueAsync(snapshot, writingRevision, "PlaylistJoin", token).ConfigureAwait(false);
                lock (sync)
                {
                    items.AddRange(newSources);
                    items.Add(job);
                    hasCustomPriority |= newSources.Any(source => source.Priority != DownloadPriority.Normal);
                    hasOrderedGroups |= newSources.Any(source => source.SelectionSequence.HasValue);
                    resave = revision != writingRevision;
                    revision++;
                    if (!resave) savedRevision = revision;
                    added = true;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ReportPersistenceFailure(error);
                throw;
            }
            finally { lock (sync) publishingBatch = false; }
        }
        finally
        {
            checkpointGate.Release();
            if (ownsPublication) Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection, added ? job.Id : null));
            if (resave) _ = SaveSafelyAsync();
        }
        return job.Id;
    }

    internal bool CancelWaitingPlaylistJoin(Guid id)
    {
        if (IsReadOnly) return false;
        lock (sync)
        {
            if (publishingBatch || admissionOwners.Contains(id)) return false;
            var job = items.FirstOrDefault(item => item.Id == id && item.PlaylistJoin is not null);
            if (job?.Status != DownloadStatus.Queued) return false;
            job.Status = DownloadStatus.Cancelled;
            job.StatusMessageKey = "Queue.Detail.Cancelled";
            job.CompletedAt = DateTimeOffset.UtcNow;
            revision++;
        }
        Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Item, id, DownloadStatus.Cancelled));
        _ = SaveSafelyAsync();
        return true;
    }
}
