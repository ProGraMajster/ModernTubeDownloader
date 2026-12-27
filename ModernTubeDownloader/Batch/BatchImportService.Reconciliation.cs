using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;
using System.Security.Cryptography;

namespace ModernTubeDownloader.Batch;

public sealed partial class BatchImportService
{
    private readonly object reconciliationSync = new();
    private readonly Dictionary<Guid, HashSet<Guid>> sessionsByJob = [];
    private readonly Dictionary<Guid, DownloadStatus> observedStatuses = [];
    private readonly HashSet<Guid> trackedSessions = [];
    private readonly HashSet<Guid> dirtySessions = [];
    private Task reconciliation = Task.CompletedTask;
    private bool observationStopped;
    private int attentionCount = -1;
    internal int? LastRecoveryAttention => Volatile.Read(ref attentionCount) is var value && value >= 0 ? value : null;

    // Reuse the bounded diagnostic record. An observation can lower the level of a
    // repeated warning only. It never authorizes recovery or changes a session.
    private static Guid[] IncidentKeys(IEnumerable<Guid> folders)
    {
        var ids = folders.Order().ToArray();
        if (ids.Length == 0) return [];
        // RelatedOperations accepts up to eight anonymous correlation IDs.
        // For a larger set only exact equality can establish continuity.
        if (ids.Length > 8)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var id in ids) hash.AppendData(id.ToByteArray());
            return [new Guid(hash.GetHashAndReset().AsSpan(0, 16))];
        }
        return [.. ids.Select(id => new Guid(SHA256.HashData(id.ToByteArray()).AsSpan(0, 16)))];
    }

    private async Task<bool> IsOngoingAsync(int count, Guid[] keys, CancellationToken token)
    {
        if (logger is not FileAppLogger fileLog) return false;
        var stats = new DiagnosticReadStats();
        long remaining = 8L << 20;
        var files = DiagnosticLogFiles.List(fileLog.LogDirectory, () => stats.UnavailableFiles++);
        foreach (var file in files.Where(f => DiagnosticLogFiles.IsEventFile(f.Name)).Take(32))
        {
            long length;
            try { length = file.Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            var start = Math.Max(0, length - remaining);
            await foreach (var entry in DiagnosticLogReader.ReadAsync(file, stats, token, start, length).ConfigureAwait(false))
            {
                if (stats.UnavailableFiles + stats.Malformed + stats.Incomplete != 0) return false;
                if (entry.Module != DiagnosticModule.Batch ||
                    entry.Stage is not (DiagnosticStage.Recover or DiagnosticStage.Scan) ||
                    entry.Counts is not { ScanComplete: true, Missing: { } previous }) continue;
                if (previous == 0 || entry.RelatedOperations is not { } known) return false;
                return previous > 8 || count > 8
                    ? previous == count && known.SequenceEqual(keys)
                    : previous == known.Count && keys.All(known.Contains);
            }
            remaining -= length;
            if (remaining <= 0) break;
        }
        return false;
    }

    /// <summary>Call after canonical queue load and before starting its workers. Raw video metadata is never loaded.</summary>
    public async Task InitializeAsync(CancellationToken token = default)
    {
        if (queue.LoadFailed) return;
        var id = Guid.NewGuid();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int read = 0, failures = 0;
        var missing = new List<Guid>();
        Guid[] keys = [];
        bool complete = false, ongoing = false;
        var reported = new HashSet<BatchRecoveryReason>();
        void OnUnreadable(Exception error)
        {
            failures++;
            var cause = BatchSessionStore.ErrorReason(error);
            if (reported.Add(cause))
                logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Failed, DiagnosticLevel.Warn,
                    id, Exception: error, Counts: new(Code: (int)cause))
                {
                    Reason = cause switch
                    {
                        BatchRecoveryReason.MissingManifest => DiagnosticReason.BATCH_MANIFEST_MISSING,
                        BatchRecoveryReason.ManifestJson or BatchRecoveryReason.SessionId or BatchRecoveryReason.WorkflowPhase =>
                            DiagnosticReason.BATCH_MANIFEST_CORRUPTED,
                        BatchRecoveryReason.SchemaVersion => DiagnosticReason.BATCH_MANIFEST_SCHEMA_UNSUPPORTED,
                        BatchRecoveryReason.AccessDenied or BatchRecoveryReason.VolumeUnavailable or BatchRecoveryReason.StorageFull or
                            BatchRecoveryReason.FileLocked or BatchRecoveryReason.StorageIo => DiagnosticReason.BATCH_STORAGE_UNAVAILABLE,
                        _ => null
                    }
                });
        }
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Started, OperationId: id));
        try
        {
            await foreach (var summary in store.UnfinishedSessionsAsync(token,
                OnUnreadable, missing.Add).ConfigureAwait(false))
            {
                try { await OpenAsync(summary.Id, token).ConfigureAwait(false); read++; }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { OnUnreadable(error); }
            }
            keys = IncidentKeys(missing);
            if (missing.Count > 0)
            {
                ongoing = await IsOngoingAsync(missing.Count, keys, token).ConfigureAwait(false);
                failures += missing.Count;
                logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover,
                    ongoing ? DiagnosticOutcome.Unavailable : DiagnosticOutcome.Failed,
                    ongoing ? DiagnosticLevel.Info : DiagnosticLevel.Warn, id,
                    Counts: new(Code: (int)BatchRecoveryReason.MissingManifest, Missing: missing.Count))
                {
                    Reason = DiagnosticReason.BATCH_MANIFEST_MISSING
                });
            }
            complete = true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { OnUnreadable(error); }
        finally
        {
            if (!token.IsCancellationRequested) Volatile.Write(ref attentionCount, failures);
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover,
                token.IsCancellationRequested ? DiagnosticOutcome.Cancelled : failures > 0 ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
                failures > (ongoing ? missing.Count : 0) ? DiagnosticLevel.Warn : DiagnosticLevel.Info, id,
                DurationMs: clock.ElapsedMilliseconds, Counts: new(Items: read, Errors: failures, Code: 1,
                    Missing: missing.Count, ScanComplete: complete && !token.IsCancellationRequested))
                { RelatedOperations = keys.Length > 0 ? keys : null });
        }
    }

    private void TrackSession(BatchImportSession session)
    {
        var entries = session.Snapshot();
        lock (reconciliationSync)
        {
            trackedSessions.Add(session.Id);
            foreach (var entry in entries)
            {
                Track(entry.Id);
                if (entry.QueueItemId is { } id && id != entry.Id) Track(id);
            }
        }
        void Track(Guid id)
        {
            if (!sessionsByJob.TryGetValue(id, out var owners)) sessionsByJob[id] = owners = [];
            owners.Add(session.Id);
        }
    }

    private bool ObservedCompleted(Guid id)
    {
        lock (reconciliationSync) return observedStatuses.TryGetValue(id, out var status) && status == DownloadStatus.Completed;
    }

    private void QueueChanged(object? sender, QueueChangedEventArgs change)
    {
        // Progress ticks with the same status are O(1), without a queue scan or disk write.
        // Capture terminal status in the event: ClearCompleted may remove the job before
        // the asynchronous reconciliation runs, but completion must remain idempotent.
        lock (reconciliationSync)
        {
            if (observationStopped || change.Kind == QueueChangeKind.Order) return;
            if (change.Kind == QueueChangeKind.Item && change.ItemId is { } id)
            {
                if (!sessionsByJob.TryGetValue(id, out var owners)) return;
                if (change.Status is { } status)
                {
                    if (observedStatuses.TryGetValue(id, out var previous) && previous == status) return;
                    observedStatuses[id] = status;
                }
                dirtySessions.UnionWith(owners);
            }
            else
                dirtySessions.UnionWith(trackedSessions);
            if (dirtySessions.Count > 0 && reconciliation.IsCompleted)
                reconciliation = Task.Run(ReconcileObservedSessionsAsync);
        }
    }

    private async Task ReconcileObservedSessionsAsync()
    {
        while (true)
        {
            Guid[] ids;
            lock (reconciliationSync)
            {
                if (dirtySessions.Count == 0)
                {
                    // Publish idle under the same lock used by QueueChanged, avoiding
                    // a lost event between the final empty check and Task completion.
                    reconciliation = Task.CompletedTask;
                    return;
                }
                ids = dirtySessions.ToArray(); dirtySessions.Clear();
            }
            foreach (var id in ids)
            {
                BatchImportSession? session;
                lock (sync) loaded.TryGetValue(id, out session);
                if (session is null) continue;
                try { await RefreshQueueCoreAsync(session, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception error) { logger.Error("Batch queue reconciliation failed for session " + id, error); }
            }
        }
    }

    private void StopObservingQueue()
    {
        lock (reconciliationSync) observationStopped = true;
        queue.Changed -= QueueChanged;
    }
}
