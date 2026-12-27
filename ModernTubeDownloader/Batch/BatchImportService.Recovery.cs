using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Batch;

public sealed partial class BatchImportService
{
    public Task<IReadOnlyList<BatchRecoveryResult>> ScanRecoveryAsync(IProgress<BatchRecoveryProgress>? progress = null,
        CancellationToken token = default)
        => RunRecoveryAsync<IReadOnlyList<BatchRecoveryResult>>(DiagnosticStage.Scan, async (operation, cancellation) =>
        {
            var results = await store.ScanAsync(progress, cancellation).ConfigureAwait(false);
            // Group identical validation outcomes. Repeated failures must not emit
            // a trace for every row or expose a session's file names or URLs.
            foreach (var group in results.GroupBy(value => (value.State, value.Reason, value.SchemaVersion)))
                logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Validate, DiagnosticOutcome.Completed, OperationId: operation,
                    Counts: new(Directories: group.Count(), Items: group.Sum(value => (long)value.VerifiedRows),
                        Code: (int)group.Key.Reason, Context: (int)group.Key.State, Total: group.Key.SchemaVersion)));
            Volatile.Write(ref attentionCount, results.Count(value => value.RequiresAttention));
            if (results.All(value => value.SessionId.HasValue))
            {
                var missing = results.Where(value => value.Reason == BatchRecoveryReason.MissingManifest)
                    .Select(value => value.SessionId!.Value).ToArray();
                var keys = IncidentKeys(missing);
                // A manual inspection can confirm recovery. It must not acknowledge
                // a new folder for which startup has never issued a warning.
                if (missing.Length == 0 || await IsOngoingAsync(missing.Length, keys, cancellation).ConfigureAwait(false))
                    logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Scan, DiagnosticOutcome.Progress,
                        OperationId: operation, Counts: new(Missing: missing.Length, ScanComplete: true))
                        { RelatedOperations = keys.Length > 0 ? keys : null });
            }
            return results.Select(value => WithRecoveryEvidence(value, DiagnosticStage.Scan, operation)).ToArray();
        }, token);

    public Task<BatchRecoveryResult> RepairAsync(Guid id, CancellationToken token = default)
        => RunRecoveryAsync(DiagnosticStage.Recover, async (operation, cancellation) =>
        {
            if (IsOperating) throw new InvalidOperationException("Batch.Error.Busy");
            var result = await store.RepairAsync(id, stage => logger.Event(new(DiagnosticModule.Batch, stage,
                DiagnosticOutcome.Progress, OperationId: operation)), cancellation).ConfigureAwait(false);
            ReportRecoveryResult(operation, result);
            return WithRecoveryEvidence(result, DiagnosticStage.Recover, operation);
        }, token);

    public Task<BatchRecoveryResult> ExportRecoveryAsync(Guid id, string path, CancellationToken token = default)
        => RunRecoveryAsync(DiagnosticStage.Export, async (operation, cancellation) =>
        {
            var result = await store.ExportRecoveryAsync(id, path, cancellation).ConfigureAwait(false);
            ReportRecoveryResult(operation, result);
            return WithRecoveryEvidence(result, DiagnosticStage.Export, operation);
        }, token);

    internal string RecoveryLocation(Guid id) => store.RecoveryLocation(id);

    private static BatchRecoveryResult WithRecoveryEvidence(BatchRecoveryResult result, DiagnosticStage stage, Guid operation)
        => result.State == BatchRecoveryState.Healthy ? result : result with
        {
            Evidence = new(DiagnosticModule.Batch, stage, operation, DateTimeOffset.UtcNow,
                MessageKey: "Batch.Recovery.Reason." + result.Reason)
        };

    private void ReportRecoveryResult(Guid operation, BatchRecoveryResult result)
        => logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Validate, DiagnosticOutcome.Completed, OperationId: operation,
            Counts: new(Items: result.VerifiedRows, Matches: result.ExportableRows, Errors: result.RowsToReview,
                Code: (int)result.Reason, Context: (int)result.State, Total: result.SchemaVersion)));

    private Task<T> RunRecoveryAsync<T>(DiagnosticStage stage, Func<Guid, CancellationToken, Task<T>> run, CancellationToken token)
        => Task.Run(async () =>
        {
            var operation = Guid.NewGuid();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            logger.Event(new(DiagnosticModule.Batch, stage, DiagnosticOutcome.Started, OperationId: operation));
            try
            {
                var result = await run(operation, token).ConfigureAwait(false);
                logger.Event(new(DiagnosticModule.Batch, stage, DiagnosticOutcome.Completed, OperationId: operation,
                    DurationMs: stopwatch.ElapsedMilliseconds));
                return result;
            }
            catch (Exception error)
            {
                var cancelled = error is OperationCanceledException;
                logger.Event(new(DiagnosticModule.Batch, stage, cancelled ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Failed,
                    cancelled ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation, DurationMs: stopwatch.ElapsedMilliseconds,
                    Exception: error, Counts: new(Code: (int)BatchSessionStore.ErrorReason(error))));
                if (!cancelled)
                    error.Data[typeof(FailureEvidence)] = new FailureEvidence(DiagnosticModule.Batch, stage, operation, DateTimeOffset.UtcNow);
                throw;
            }
        });
}
