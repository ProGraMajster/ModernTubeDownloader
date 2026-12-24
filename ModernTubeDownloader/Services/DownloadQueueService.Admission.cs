using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed partial class DownloadQueueService
{
    // This early read can avoid repeating analysis. Only the check inside the
    // checkpoint gate decides whether a new request can actually be committed.
    internal QueueAdmissionResult CheckAdmission(QueueAdmissionKey key, Func<bool> isAuthorized) =>
        CheckAdmission(key, isAuthorized, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private QueueAdmissionResult CheckAdmission(QueueAdmissionKey key, Func<bool> isAuthorized, long now)
    {
        if (!isAuthorized()) return new(QueueAdmissionState.Denied);
        if (IsReadOnly || persistence is not QueuePersistenceService store) return new(QueueAdmissionState.Blocked);
        var result = store.Admissions.Lookup(key, now);
        return result.State == QueueAdmissionState.New && Storage.State.IsBlocked
            ? new(QueueAdmissionState.Blocked) : result;
    }

    private sealed class AdmissionInterrupted(QueueAdmissionState state) : Exception
    {
        internal QueueAdmissionState State => state;
    }

    internal async Task<QueueAdmissionResult> AdmitAsync(QueueAdmissionKey key, IReadOnlyList<DownloadQueueItem> candidates,
        bool sponsorWarning, Func<bool> isAuthorized, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var preliminary = CheckAdmission(key, isAuthorized);
        if (preliminary.State != QueueAdmissionState.New) return preliminary;
        var prepared = PrepareAdditions(candidates);
        if (candidates.Any(item => item.Id == Guid.Empty || item.JobSessionId == Guid.Empty || item.Status != DownloadStatus.Queued))
            return new(QueueAdmissionState.Invalid);

        await checkpointGate.WaitAsync(token).ConfigureAwait(false);
        bool ownsPublication = false, resave = false;
        Guid? lastAdded = null;
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var current = CheckAdmission(key, isAuthorized, now);
            if (current.State != QueueAdmissionState.New) return current;
            var store = (QueuePersistenceService)persistence;
            List<DownloadQueueItem> accepted;
            DownloadQueueItem[] snapshot;
            long writingRevision;
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                if (publishingBatch || IsReadOnly || Storage.State.IsBlocked) return new(QueueAdmissionState.Blocked);
                accepted = SelectAdditions(prepared);
                var workspaces = items.Select(item => item.JobSessionId).ToHashSet();
                if (accepted.Any(item => !workspaces.Add(item.JobSessionId))) return new(QueueAdmissionState.Invalid);
                snapshot = items.Concat(accepted).Select(item => item.PersistenceCopy()).ToArray();
                writingRevision = revision;
                publishingBatch = ownsPublication = true;
            }

            var receipt = new QueueAdmissionReceipt(key.RequestId, key.Fingerprint,
                accepted.Count, candidates.Count - accepted.Count, sponsorWarning);
            var proposal = store.Admissions.Append(receipt, now);
            void BeforeCommit()
            {
                token.ThrowIfCancellationRequested();
                var lastCheck = CheckAdmission(key, isAuthorized);
                if (lastCheck.State != QueueAdmissionState.New) throw new AdmissionInterrupted(lastCheck.State);
            }
            try
            {
                await store.SaveAdmissionAsync(snapshot, proposal, BeforeCommit, token).ConfigureAwait(false);
            }
            catch (AdmissionInterrupted rejected) { return new(rejected.State); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) { ReportPersistenceFailure(error); throw; }
            finally
            {
                // Once the atomic replace succeeded a cancelled response cannot
                // roll it back. Keep in-flight desktop progress on the live objects.
                if (ReferenceEquals(store.Admissions, proposal))
                {
                    lock (sync)
                    {
                        resave = revision != writingRevision;
                        PublishAdditions(accepted);
                        if (!resave) savedRevision = revision;
                        if (accepted.Count > 0) lastAdded = accepted[^1].Id;
                    }
                }
            }
            return new(QueueAdmissionState.Accepted, receipt);
        }
        finally
        {
            if (ownsPublication)
                lock (sync) publishingBatch = false;
            checkpointGate.Release();
            if (lastAdded.HasValue) Changed?.Invoke(this, new QueueChangedEventArgs(QueueChangeKind.Collection, lastAdded));
            if (resave) _ = SaveSafelyAsync();
        }
    }
}
