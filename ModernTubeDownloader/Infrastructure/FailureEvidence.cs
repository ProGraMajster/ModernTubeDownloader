using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record FailureEvidence(DiagnosticModule Module, DiagnosticStage Stage, Guid? Operation,
    DateTimeOffset? Timestamp = null, DownloadFailureCategory? Category = null, string? MessageKey = null,
    int? HttpStatus = null, int? ExitCode = null, int? Attempt = null, int? MaximumAttempts = null, int? Part = null)
{
    internal Guid? Correlation => Operation is { } id && id != Guid.Empty ? id : null;
    internal int? SafeHttpStatus => HttpStatus is >= 100 and <= 599 ? HttpStatus : null;

    internal static FailureEvidence Record(IAppLogger logger, DiagnosticModule module, DiagnosticStage stage, Guid operation,
        Guid? parent = null, Exception? error = null, DownloadFailure? failure = null, string? key = null,
        int? attempt = null, int? max = null, int? part = null, int? component = null, DiagnosticReason? reason = null,
        long? durationMs = null, DiagnosticLevel level = DiagnosticLevel.Warn)
    {
        logger.Event(new(module, stage, DiagnosticOutcome.Failed, level, operation, parent,
            DurationMs: durationMs, Exception: error, Counts: new(Items: attempt, Total: max, Context: part ?? component,
                Code: failure is null ? null : (int)failure.Category,
                HttpStatus: failure?.HttpStatus ?? (error is null ? null : HttpStatusFrom(error)), ExitCode: failure?.ExitCode))
            { Attempt = attempt, Reason = reason });
        return new(module, stage, operation, DateTimeOffset.UtcNow, failure?.Category, key ?? failure?.UserMessageKey,
            failure?.HttpStatus ?? (error is null ? null : HttpStatusFrom(error)), failure?.ExitCode, attempt, max, part);
    }

    internal static int? HttpStatusFrom(Exception error)
        => error is HttpRequestException { StatusCode: { } status } ? (int)status : null;

    internal string CopySummary()
    {
        var lines = new List<string> { $"{Module} · {Stage}" };
        if (Correlation is { } id) lines.Add($"OperationId {id:D}");
        if (Timestamp is { } date) lines.Add(FormattableString.Invariant($"Timestamp {date:O}"));
        if (Category is { } category && Enum.IsDefined(category)) lines.Add(category.ToString());
        if (Part is > 0) lines.Add(FormattableString.Invariant($"Part {Part}"));
        if (Attempt is > 0) lines.Add(FormattableString.Invariant($"Attempt {Attempt}/{MaximumAttempts}"));
        if (SafeHttpStatus is { } code) lines.Add(FormattableString.Invariant($"HTTP {code}"));
        if (ExitCode is { } exit) lines.Add(FormattableString.Invariant($"ExitCode {exit}"));
        return string.Join(Environment.NewLine, lines);
    }
}
