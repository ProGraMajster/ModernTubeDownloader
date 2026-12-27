namespace ModernTubeDownloader.Infrastructure;

internal enum ProcessOutputMode { Capture, Stream, DiagnosticTail, Structured }

public sealed record ProcessRunRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    Action<string>? StandardOutputLine = null,
    Action<string>? StandardErrorLine = null)
{
    internal ReadOnlyMemory<byte> StandardInputBytes { get; init; }
    internal int? CaptureCharactersPerStream { get; init; }
    internal bool StopOnCaptureLimit { get; init; }
    internal Action? Started { get; init; }
    internal ProcessOutputMode? OutputMode { get; init; }
    internal string? SearchPathPrefix { get; init; }
    internal IReadOnlyDictionary<string, string>? EnvironmentOverrides { get; init; }
}

public sealed record ProcessRunResult(
    int ExitCode,
    IReadOnlyList<string> StandardOutput,
    IReadOnlyList<string> StandardError,
    TimeSpan Duration)
{
    public bool IsSuccess => ExitCode == 0;
    internal bool OutputTruncated { get; init; }
    internal long OutputRecordsRead { get; init; }
    internal long ErrorRecordsRead { get; init; }
    internal long OversizedRecords { get; init; }
    public string StandardOutputText => string.Join(Environment.NewLine, StandardOutput);
    public string StandardErrorText => string.Join(Environment.NewLine, StandardError);
}

public sealed class ExternalProcessException(string message, ProcessRunResult? result = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    public ProcessRunResult? Result { get; } = result;
    internal Services.DownloadFailureCategory? RedactedAccessFailure { get; init; }
}
