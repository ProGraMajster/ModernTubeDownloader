using System.Globalization;
using System.Text;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticReference(Guid Session, Guid? Operation, Guid? Parent, int Pid, long? Sequence,
    ushort EventId, DateTimeOffset Utc)
{
    internal static DiagnosticReference From(DiagnosticRecord row) =>
        new(row.ApplicationSessionId, row.OperationId, row.ParentOperationId, row.ProcessId, row.Sequence, row.EventId, row.Timestamp);
}

internal sealed record DiagnosticFinding(string Code, DiagnosticLevel Severity, bool Confirmed, long Count,
    string Description, string NextStep, IReadOnlyList<DiagnosticReference> Evidence);

internal sealed class DiagnosticSupportEvidence
{
    private const int GroupLimit = 128;
    private readonly Dictionary<(Guid, string, int), Session> sessions = [];
    private readonly Dictionary<(Guid, DiagnosticReason?, ushort), (long Count, DiagnosticRecord Latest)> errors = [];
    private readonly Dictionary<Guid, DiagnosticAnalysis.OperationBuilder> operations = [];
    private readonly List<DiagnosticRecord> layouts = [];
    private readonly List<DiagnosticRecord> memory = [];
    private readonly List<DiagnosticRecord> sequentialBatch = [];
    private readonly Dictionary<Guid, (DiagnosticRecord First, DiagnosticRecord Last, long Count)> trends = [];
    private readonly HashSet<int> schemas = [];
    private readonly Dictionary<Guid, DateTimeOffset> lastBySession = [];
    internal long Records { get; private set; }
    internal bool SummariesCapped { get; private set; }
    internal int[] Schemas => schemas.Order().ToArray();
    internal IReadOnlyList<DiagnosticRecord> Layouts => layouts;
    internal IReadOnlyList<DiagnosticRecord> Memory => memory;

    internal void Observe(DiagnosticRecord row)
    {
        Records++;
        schemas.Add(row.SchemaVersion);
        var key = (row.ApplicationSessionId, row.ApplicationVersion, row.ProcessId);
        if (sessions.TryGetValue(key, out var session)) session.Add(row);
        else if (sessions.Count < GroupLimit) sessions.Add(key, new(row));
        else SummariesCapped = true;
        var sessionId = row.ApplicationSessionId;
        if (lastBySession.TryGetValue(sessionId, out var last))
            lastBySession[sessionId] = last > row.Timestamp ? last : row.Timestamp;
        else if (lastBySession.Count < GroupLimit) lastBySession.Add(sessionId, row.Timestamp);
        if (row.OperationId is { } id)
        {
            if (operations.TryGetValue(id, out var operation)) operation.Add(row);
            else if (operations.Count < GroupLimit)
            {
                var builder = new DiagnosticAnalysis.OperationBuilder(row);
                operations.Add(id, builder);
                builder.Add(row);
            }
            else SummariesCapped = true;
        }
        if (row.LogLevel >= DiagnosticLevel.Warn)
        {
            var code = (sessionId, row.Reason, row.EventId);
            if (errors.TryGetValue(code, out var group))
                errors[code] = (group.Count + 1, row.Timestamp > group.Latest.Timestamp ? row : group.Latest);
            else if (errors.Count < GroupLimit) errors.Add(code, (1, row));
            else SummariesCapped = true;
        }
        if (row.Layout is not null) Retain(layouts, row, 32);
        if (row is { Module: DiagnosticModule.Batch, Stage: DiagnosticStage.Match, Outcome: DiagnosticOutcome.Completed,
            Counts: { Context: > 1, Active: 1, Items: >= 8 }, DurationMs: >= 5000 })
            Retain(sequentialBatch, row, 16);
        if (row.Counts?.PrivateMemory is >= 0 && (row.Stage == DiagnosticStage.Sample || row.Checkpoint is not null))
        {
            Retain(memory, row, 900);
            if (row.Stage != DiagnosticStage.Sample) return;
            if (trends.TryGetValue(sessionId, out var trend))
                trends[sessionId] = (row.Timestamp < trend.First.Timestamp ? row : trend.First,
                    row.Timestamp > trend.Last.Timestamp ? row : trend.Last, trend.Count + 1);
            else if (trends.Count < GroupLimit) trends.Add(sessionId, (row, row, 1));
        }
    }

    private void Retain(List<DiagnosticRecord> rows, DiagnosticRecord row, int limit)
    {
        if (rows.Count < limit) rows.Add(row);
        else SummariesCapped = true;
    }

    internal DiagnosticOperation[] Timeline()
    {
        var children = operations.Values.Where(value => value.First.ParentOperationId.HasValue)
            .ToLookup(value => value.First.ParentOperationId!.Value, value => value.First.OperationId!.Value);
        return operations.Select(pair => pair.Value.Build(pair.Key, children[pair.Key].ToArray()))
            .OrderBy(item => item.First).ThenBy(item => item.Id).ToArray();
    }

    internal DiagnosticFinding[] Findings(IReadOnlyList<DiagnosticOperation> timeline)
    {
        var result = new List<DiagnosticFinding>();
        foreach (var group in errors.Values.OrderByDescending(item => item.Latest.LogLevel).ThenByDescending(item => item.Count)
                     .ThenBy(item => item.Latest.EventId).ThenBy(item => item.Latest.ApplicationSessionId))
        {
            var row = group.Latest;
            if (row.Reason is null && group.Count < 3 && row.LogLevel < DiagnosticLevel.Error &&
                row is not { Module: DiagnosticModule.Logging, Outcome: DiagnosticOutcome.Skipped }) continue;
            var code = row.Reason?.ToString() ?? row.EventName;
            var symptom = row.Reason is DiagnosticReason.UI_DISPATCHER_DELAY or DiagnosticReason.UI_DISPATCHER_STALLED
                ? "Dispatcher acknowledgement exceeded the threshold." : "The indicated event was recorded.";
            var inferredToolCause = row.Module == DiagnosticModule.Tools && row.Reason is not
                (null or DiagnosticReason.TOOL_PROCESS_FAILED or DiagnosticReason.TOOL_PROCESS_START_FAILED or DiagnosticReason.TOOL_OUTPUT_LIMIT);
            if (inferredToolCause) symptom = "The bounded diagnostic tail matched a tool failure category.";
            result.Add(new(code, row.LogLevel, !inferredToolCause, group.Count, symptom, NextStep(row), [DiagnosticReference.From(row)]));
        }
        foreach (var row in sequentialBatch)
            result.Add(new("BATCH_WORKER_OVERLAP_NOT_OBSERVED", DiagnosticLevel.Warn, false, 1,
                FormattableString.Invariant($"Peak active workers 1; configured workers {row.Counts!.Context}; completed items {row.Counts.Items}."),
                "Check paused work, skipped items, tool process wait time and storage gates before attributing the result to worker scheduling.",
                [DiagnosticReference.From(row)]));
        foreach (var row in timeline.Where(row => row.Start is { } start && row.End is null &&
                     lastBySession.TryGetValue(row.Session, out var last) && last - start >= TimeSpan.FromMinutes(10)).Take(24))
        {
            var first = operations[row.Id].First;
            result.Add(new("OPERATION_TERMINAL_NOT_OBSERVED", DiagnosticLevel.Warn, false, row.Events,
                "A start was retained without a matching terminal event during the observation window.",
                "Check the selected scope, rotation, logger loss and process termination before diagnosing an interrupted operation.",
                [DiagnosticReference.From(first)]));
        }
        foreach (var trend in trends.Values.Where(item => item.Count >= 12 &&
                     item.Last.Timestamp - item.First.Timestamp >= TimeSpan.FromMinutes(2) &&
                     item.Last.Counts!.PrivateMemory - item.First.Counts!.PrivateMemory >= 128L * 1024 * 1024))
        {
            var change = (trend.Last.Counts!.PrivateMemory!.Value - trend.First.Counts!.PrivateMemory!.Value) / (1024 * 1024);
            result.Add(new("PRIVATE_BYTES_INCREASE", DiagnosticLevel.Warn, false, trend.Count,
                FormattableString.Invariant($"Private bytes ended {change} MiB above the first observed sample."),
                "Compare heap, committed GC memory, GDI/USER counts, child processes and the workload using comparable checkpoints.",
                [DiagnosticReference.From(trend.First), DiagnosticReference.From(trend.Last)]));
        }
        return result.ToArray();
    }

    private static string NextStep(DiagnosticRecord row) => row.Module switch
    {
        DiagnosticModule.Updater => "Compare the installer and application events for this operation. Preserve rollback evidence.",
        DiagnosticModule.Application when row.Stage == DiagnosticStage.Recover => "Preserve the journal and backups. Consult the update recovery guide.",
        DiagnosticModule.Application when row.Stage == DiagnosticStage.Layout => "Compare the palette client, control bounds and DPI at Show and after moving monitors.",
        DiagnosticModule.Batch => "Inspect session recovery, the verified rows and matching queue evidence before retrying.",
        DiagnosticModule.Organizer => "Verify the source and destination drive and inspect the operation's validation or recovery events.",
        DiagnosticModule.Performance => "Inspect the affected module, resource samples and operations active during the delay.",
        DiagnosticModule.Tools => "Inspect the tool result category, attempt, exit code and its parent operation.",
        DiagnosticModule.Logging => "Check logger loss, file availability and the export's time and session scope.",
        _ => "Inspect the event and its related operations for the same application session."
    };

    internal string Report(IReadOnlyList<DiagnosticOperation> timeline, IReadOnlyList<DiagnosticFinding> findings, DiagnosticReadStats stats)
    {
        var builder = new StringBuilder("# ModernTubeDownloader diagnostic report\n\n");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Accepted events **{Records}**. Event schemas **{string.Join(", ", Schemas)}**.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Malformed records **{stats.Malformed}**, incomplete tails **{stats.Incomplete}**, unavailable files **{stats.UnavailableFiles}**.");
        builder.AppendLine("Evidence can be incomplete because of the export scope, rotation, logger loss, a stopped process or concurrent writes.");
        if (SummariesCapped) builder.AppendLine("One or more summary limits were reached. The reviewed records can contain additional evidence.");
        builder.AppendLine("\n## Sessions");
        foreach (var (key, session) in sessions.OrderByDescending(pair => pair.Value.Last).ThenBy(pair => pair.Key.Item1))
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- {key.Item1:D} · v{key.Item2} · PID {key.Item3} · {session.First:O} to {session.Last:O} · {session.Events} events, {session.Warnings} warnings, {session.Errors} errors");
        builder.AppendLine("\n## Findings");
        foreach (var finding in findings)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- **{finding.Code}** · {finding.Severity} · {(finding.Confirmed ? "Observed" : "Suspected")} · {finding.Count}. {finding.Description} {finding.NextStep}");
            foreach (var reference in finding.Evidence)
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"  - {reference.Utc:O} · event {reference.EventId} · session {reference.Session:D} · operation {reference.Operation:D} · sequence {reference.Sequence}");
        }
        builder.AppendLine("\n## Slowest observed operations");
        foreach (var row in timeline.Where(item => item.DurationMs.HasValue).OrderByDescending(item => item.DurationMs).Take(20))
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- {row.First:O} · {row.Module}/{row.LastStage} · {row.Status} · {row.DurationMs:N0} ms · {row.Id:D} · parent {row.Parent:D}");
        return builder.ToString();
    }

    private sealed class Session
    {
        internal Session(DiagnosticRecord first) { First = Last = first.Timestamp; Add(first); }
        internal DateTimeOffset First { get; private set; }
        internal DateTimeOffset Last { get; private set; }
        internal long Events { get; private set; }
        internal long Warnings { get; private set; }
        internal long Errors { get; private set; }
        internal void Add(DiagnosticRecord row)
        {
            Events++;
            if (row.LogLevel == DiagnosticLevel.Warn) Warnings++;
            if (row.LogLevel >= DiagnosticLevel.Error) Errors++;
            if (row.Timestamp < First) First = row.Timestamp;
            if (row.Timestamp > Last) Last = row.Timestamp;
        }
    }
}
