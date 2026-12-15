namespace ModernTubeDownloader.Infrastructure;

internal enum DiagnosticOperationStatus { Unknown, Requested, Started, Running, Completed, Failed, Cancelled, Interrupted, EndUnconfirmed }

internal sealed record DiagnosticOperation(Guid Id, DiagnosticModule Module, Guid Session, DateTimeOffset First,
    DateTimeOffset Last, DateTimeOffset? Start, DateTimeOffset? End, double? DurationMs, DiagnosticStage LastStage,
    DiagnosticOperationStatus Status, long Events, long Warnings, long Errors, Guid? Parent,
    IReadOnlyList<Guid> Children, string? TargetVersion, long? RecoveryContext);

internal sealed record DiagnosticErrorGroup(DiagnosticModule Module, ushort EventId, string EventName,
    DiagnosticLevel Level, DiagnosticError? Exception, int? HResult, long? Code, long Count, DateTimeOffset First,
    DateTimeOffset Last, Guid Session, Guid? Operation, DiagnosticReason? Reason = null);

internal sealed class DiagnosticAnalysis(DiagnosticLogReader reader)
{
    private const int Limit = 128;

    internal async Task<IReadOnlyList<DiagnosticOperation>> OperationsAsync(DiagnosticFilter filter, CancellationToken token)
    {
        var entries = new Dictionary<Guid, OperationBuilder>();
        await foreach (var row in reader.QueryAsync(filter, new(), token).ConfigureAwait(false))
        {
            if (row.OperationId is not { } id) continue;
            if (!entries.TryGetValue(id, out var state))
            {
                if (entries.Count >= Limit) continue;
                state = new(row);
                entries.Add(id, state);
            }
            state.Add(row);
        }

        var children = entries.Values.Where(value => value.First.ParentOperationId is not null)
            .ToLookup(value => value.First.ParentOperationId!.Value, value => value.First.OperationId!.Value);
        return entries.Select(pair => pair.Value.Build(pair.Key, children[pair.Key].ToArray()))
            .OrderByDescending(value => value.Last).ToArray();
    }

    internal async Task<IReadOnlyList<DiagnosticErrorGroup>> ErrorsAsync(DiagnosticFilter filter, CancellationToken token)
    {
        var entries = new Dictionary<(Guid, DiagnosticModule, ushort, DiagnosticLevel, DiagnosticError?, int?, long?, DiagnosticReason?), DiagnosticErrorGroup>();
        await foreach (var row in reader.QueryAsync(filter with { MinimumLevel = DiagnosticLevel.Warn }, new(), token).ConfigureAwait(false))
        {
            var key = (row.ApplicationSessionId, row.Module, row.EventId, row.LogLevel, row.ExceptionType, row.HResult, row.Counts?.Code, row.Reason);
            if (entries.TryGetValue(key, out var current))
            {
                entries[key] = current with { Count = current.Count + 1,
                    First = Min(current.First, row.Timestamp), Last = Max(current.Last, row.Timestamp),
                    Operation = row.Timestamp > current.Last ? row.OperationId : current.Operation };
                continue;
            }
            if (entries.Count >= Limit) continue;
            entries.Add(key, new(row.Module, row.EventId, row.EventName, row.LogLevel, row.ExceptionType,
                row.HResult, row.Counts?.Code, 1, row.Timestamp, row.Timestamp, row.ApplicationSessionId, row.OperationId, row.Reason));
        }
        return entries.Values.OrderByDescending(value => value.Count).ThenByDescending(value => value.Last).ToArray();
    }

    internal async Task<(long Warnings, long Errors, long Dropped)> CountsAsync(Guid session, CancellationToken token)
    {
        long warnings = 0, errors = 0, dropped = 0;
        await foreach (var row in reader.QueryAsync(new(Session: session, MinimumLevel: DiagnosticLevel.Warn), new(), token).ConfigureAwait(false))
        {
            if (row.LogLevel == DiagnosticLevel.Warn) warnings++;
            if (row.LogLevel >= DiagnosticLevel.Error) errors++;
            if (row is { Module: DiagnosticModule.Logging, Outcome: DiagnosticOutcome.Skipped, Counts: { } counts })
                dropped += Math.Max(0, counts.Dropped ?? 0) + Math.Max(0, counts.Errors ?? 0);
        }
        return (warnings, errors, dropped);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    internal sealed class OperationBuilder(DiagnosticRecord initial)
    {
        private readonly Dictionary<(DiagnosticModule, DiagnosticStage), DiagnosticRecord> terminal = [];
        private DiagnosticRecord last = initial;
        private DiagnosticRecord? requested, start;
        private long events, warnings, errors;
        private bool hasVodEvidence;
        private string? targetVersion;
        internal DiagnosticRecord First { get; private set; } = initial;

        internal void Add(DiagnosticRecord row)
        {
            events++;
            hasVodEvidence |= row.Vod is not null;
            targetVersion ??= row.TargetVersion;
            if (row.LogLevel == DiagnosticLevel.Warn) warnings++;
            if (row.LogLevel >= DiagnosticLevel.Error) errors++;
            if (row.Timestamp < First.Timestamp) First = row;
            if (row.Timestamp > last.Timestamp) last = row;
            if (row.Outcome == DiagnosticOutcome.Requested && (requested is null || row.Timestamp < requested.Timestamp))
                requested = row;
            if (row.Outcome == DiagnosticOutcome.Started && (start is null || row.Timestamp < start.Timestamp))
                start = row;
            if (IsTerminal(row.Outcome))
            {
                var stage = (row.Module, row.Stage);
                if (terminal.TryGetValue(stage, out var previous) ? row.Timestamp > previous.Timestamp : terminal.Count < 64)
                    terminal[stage] = row;
            }
        }

        internal DiagnosticOperation Build(Guid id, Guid[] children)
        {
            var root = requested ?? start;
            var end = root is null ? null : terminal.GetValueOrDefault((root.Module, root.Stage));
            if (end?.Timestamp < root?.Timestamp) end = null;
            // The installer uses Result and Restart to report the whole request.
            // A successful checksum, extraction or rollback stage alone is not a successful install.
            long? recovery = null;
            if (First.Module == DiagnosticModule.Updater)
            {
                var final = terminal.GetValueOrDefault((DiagnosticModule.Updater, DiagnosticStage.Restart));
                var installation = terminal.GetValueOrDefault((DiagnosticModule.Updater, DiagnosticStage.Installation));
                recovery = installation?.Counts?.Context;
                var legacyCommit = terminal.GetValueOrDefault((DiagnosticModule.Updater, DiagnosticStage.Commit));
                end = final ?? installation ?? legacyCommit ?? end;
                if (installation is null && legacyCommit is null && final is null &&
                    (root?.Stage is DiagnosticStage.Load or DiagnosticStage.WaitForParent)) end = null;
            }
            return new(id, root?.Module ?? First.Module, root?.ApplicationSessionId ?? First.ApplicationSessionId,
                First.Timestamp, last.Timestamp, start?.Timestamp, end?.Timestamp,
                start is not null && end is not null && end.Timestamp >= start.Timestamp
                    ? end.DurationMs ?? (end.Timestamp - start.Timestamp).TotalMilliseconds : end?.DurationMs,
                last.Stage, end?.Outcome switch
                {
                    DiagnosticOutcome.Completed => DiagnosticOperationStatus.Completed,
                    DiagnosticOutcome.Failed or DiagnosticOutcome.Denied => DiagnosticOperationStatus.Failed,
                    DiagnosticOutcome.Cancelled => DiagnosticOperationStatus.Cancelled,
                    DiagnosticOutcome.Interrupted => DiagnosticOperationStatus.Interrupted,
                    _ when hasVodEvidence => DiagnosticOperationStatus.EndUnconfirmed,
                    _ when root is null => DiagnosticOperationStatus.Unknown,
                    _ when start is null => DiagnosticOperationStatus.Requested,
                    _ when last.Outcome == DiagnosticOutcome.Progress => DiagnosticOperationStatus.Running,
                    _ => DiagnosticOperationStatus.Started
                }, events, warnings, errors, First.ParentOperationId, children, targetVersion, recovery);
        }

        private static bool IsTerminal(DiagnosticOutcome outcome) => outcome is DiagnosticOutcome.Completed or DiagnosticOutcome.Failed or
            DiagnosticOutcome.Cancelled or DiagnosticOutcome.Interrupted or DiagnosticOutcome.Denied;
    }
}
