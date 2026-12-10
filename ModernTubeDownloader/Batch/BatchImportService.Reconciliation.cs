using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;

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

    /// <summary>Call after canonical queue load and before starting its workers. Raw video metadata is never loaded.</summary>
    public async Task InitializeAsync(CancellationToken token = default)
    {
        if (queue.LoadFailed) return;
        var id = Guid.NewGuid();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int read = 0, failures = 0;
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
                OnUnreadable).ConfigureAwait(false))
            {
                try { await OpenAsync(summary.Id, token).ConfigureAwait(false); read++; }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { OnUnreadable(error); }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { OnUnreadable(error); }
        finally
        {
            if (!token.IsCancellationRequested) Volatile.Write(ref attentionCount, failures);
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Recover,
                token.IsCancellationRequested ? DiagnosticOutcome.Cancelled : failures > 0 ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
                failures > 0 ? DiagnosticLevel.Warn : DiagnosticLevel.Info, id,
                DurationMs: clock.ElapsedMilliseconds, Counts: new(Items: read, Errors: failures, Code: 1)));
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
