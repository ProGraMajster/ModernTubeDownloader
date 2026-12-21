using System.Diagnostics;
using System.Text;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Infrastructure;

internal interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken);
}

public sealed partial class AsyncProcessRunner(IAppLogger logger) : IProcessRunner
{
    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.CaptureCharactersPerStream is { } limit && (limit <= 0 ||
            request.StandardOutputLine is not null || request.StandardErrorLine is not null || request.OutputMode is not null))
            throw new ArgumentException("Bounded capture requires a positive limit and no streaming callbacks.", nameof(request));

        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = request.WorkingDirectory ?? AppContext.BaseDirectory
        };

        foreach (var argument in request.Arguments)
            startInfo.ArgumentList.Add(argument);
        if (request.EnvironmentOverrides is { } environment)
            foreach (var (key, value) in environment) startInfo.Environment[key] = value;
        if (request.SearchPathPrefix is { } toolDirectory)
        {
            startInfo.Environment.TryGetValue("PATH", out var inheritedPath);
            startInfo.Environment["PATH"] = string.IsNullOrEmpty(inheritedPath)
                ? toolDirectory : toolDirectory + Path.PathSeparator + inheritedPath;
        }

        var operation = Guid.NewGuid();
        var parent = ProcessLogContext.ParentOperationId;
        var attempt = ProcessLogContext.Attempt;
        var tool = Path.GetFileNameWithoutExtension(request.FileName).ToLowerInvariant() switch
        { "yt-dlp" => 1, "ffmpeg" => 2, "ffprobe" => 3, "deno" => 4, _ => 0 };
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Requested, OperationId: operation,
            ParentOperationId: parent, Counts: new(Context: tool, CookieFile: request.Arguments.Contains("--cookies"),
                SponsorMark: request.Arguments.Contains("--sponsorblock-mark"))) { Attempt = attempt });
        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        WindowsProcessJob? processJob = null;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!process.Start())
                throw new ExternalProcessException($"Could not start {Path.GetFileName(request.FileName)}.");
            processJob = WindowsProcessJob.TryAssign(process, logger);
            if (request.StandardInputBytes.IsEmpty) process.StandardInput.Close();
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Started,
                OperationId: operation, ParentOperationId: parent, DurationMs: stopwatch.ElapsedMilliseconds,
                Counts: new(Context: tool)) { Attempt = attempt, PreviousOutcome = DiagnosticOutcome.Requested });
        }
        catch (Exception ex)
        {
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                operation, parent, stopwatch.ElapsedMilliseconds, ex, new(Context: tool))
                { Reason = DiagnosticReason.TOOL_PROCESS_START_FAILED, Attempt = attempt });
            if (ex is ExternalProcessException) throw;
            throw new ExternalProcessException($"Could not start {request.FileName}: {ex.Message}", null, ex);
        }

        using var activity = ProcessActivity.Track(process, request.FileName, operation, tool);
        // Accessing the redirected readers gives this runner their ownership.
        // Process.Dispose deliberately leaves readers obtained this way open.
        using var outputReader = process.StandardOutput;
        using var errorReader = process.StandardError;
        var outputMode = request.OutputMode ?? (request.StandardOutputLine is null ? ProcessOutputMode.Capture : ProcessOutputMode.Stream);
        var maximum = request.CaptureCharactersPerStream;
        Action? stdoutObserved = activity.Tool is { } tracked ? tracked.ReadStdout : null;
        Action? stderrObserved = activity.Tool is { } trackedError ? trackedError.ReadStderr : null;
        Action? stopOnLimit = request.StopOnCaptureLimit ? () => TryKillProcessTree(process) : null;
        var stdoutTask = maximum is { } stdoutLimit ? ReadBoundedAsync(outputReader, stdoutLimit, cancellationToken, stdoutObserved, stopOnLimit)
            : ReadLinesAsync(outputReader, outputMode, request.StandardOutputLine, stdoutObserved);
        var stderrTask = maximum is { } stderrLimit ? ReadBoundedAsync(errorReader, stderrLimit, cancellationToken, stderrObserved, stopOnLimit)
            : ReadLinesAsync(errorReader, ProcessOutputMode.DiagnosticTail, request.StandardErrorLine, stderrObserved);
        using var cancellationRegistration = cancellationToken.Register(() => TryKillProcessTree(process));

        var incompleteInput = false;
        try
        {
            request.Started?.Invoke();
            if (!request.StandardInputBytes.IsEmpty)
            {
                // The cancellation registration also closes a blocked pipe by terminating the child.
                // Drain both readers before propagating cancellation or a broken input pipe.
                try
                {
                    using var input = process.StandardInput;
                    await input.BaseStream.WriteAsync(request.StandardInputBytes, CancellationToken.None).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    incompleteInput = true;
                    TryKillProcessTree(process);
                }
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            activity.Tool?.Exited(stdoutTask, stderrTask);
            // A tool can exit while a descendant still owns its redirected
            // pipes. Closing the job terminates descendants and lets both
            // line readers reach EOF, including after an external tool kill.
            processJob?.Dispose();
            processJob = null;
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            activity.Tool?.Drained();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Cancelled,
                OperationId: operation, ParentOperationId: parent, DurationMs: stopwatch.ElapsedMilliseconds, Counts: new(Context: tool)));
            throw;
        }
        catch (Exception error)
        {
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                operation, parent, stopwatch.ElapsedMilliseconds, error, new(Context: tool))
                { Reason = DiagnosticReason.TOOL_PROCESS_FAILED, Attempt = attempt });
            throw;
        }
        finally
        {
            processJob?.Dispose();
            stopwatch.Stop();
        }

        if (cancellationToken.IsCancellationRequested)
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Cancelled,
                OperationId: operation, ParentOperationId: parent, DurationMs: stopwatch.ElapsedMilliseconds, Counts: new(Context: tool)));
        cancellationToken.ThrowIfCancellationRequested();
        if (incompleteInput && process.ExitCode == 0) throw new ExternalProcessException("Tool closed its input prematurely.");
        var output = stdoutTask.Result;
        var errorOutput = stderrTask.Result;
        var incompleteResult = maximum is null && output.Truncated &&
            outputMode is ProcessOutputMode.Capture or ProcessOutputMode.Structured;
        var result = new ProcessRunResult(process.ExitCode, output.Lines, errorOutput.Lines, stopwatch.Elapsed)
        {
            OutputTruncated = output.Truncated || errorOutput.Truncated,
            OutputRecordsRead = output.Records,
            ErrorRecordsRead = errorOutput.Records,
            OversizedRecords = output.Oversized + errorOutput.Oversized
        };
        var successful = result.IsSuccess && !incompleteResult;
        var reason = incompleteResult ? DiagnosticReason.TOOL_OUTPUT_LIMIT :
            successful ? (DiagnosticReason?)null : FailureReason(result);
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run,
            successful ? DiagnosticOutcome.Completed : DiagnosticOutcome.Failed,
            successful ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation, parent, stopwatch.ElapsedMilliseconds,
            Counts: new(Code: result.ExitCode, Context: tool, ExitCode: result.ExitCode, StdoutRecords: output.Records, StderrRecords: errorOutput.Records,
                Total: output.Lines.Count + errorOutput.Lines.Count,
                Active: ProcessActivity.Count,
                Dropped: maximum is null ? output.Records + errorOutput.Records - output.Lines.Count - errorOutput.Lines.Count : null))
            { Reason = reason, Attempt = attempt, PreviousOutcome = DiagnosticOutcome.Started });
        if (result.IsSuccess && incompleteResult)
            throw new InvalidDataException("The tool result exceeded its output limit.");
        return result;
    }

    private static DiagnosticReason FailureReason(ProcessRunResult result)
    {
        // Classify at most the last eight bounded diagnostic records in memory.
        // Neither the sample nor the classifier's free-form strings enter telemetry.
        var tail = result.StandardError.TakeLast(8).Select(line => line[..Math.Min(1024, line.Length)]).ToArray();
        bool Contains(string value) => tail.Any(line => line.Contains(value, StringComparison.OrdinalIgnoreCase));
        if (Contains("could not resolve host") || Contains("getaddrinfo failed") || Contains("name or service not known"))
            return DiagnosticReason.TOOL_DNS;
        if (Contains("no space left on device") || Contains("disk full")) return DiagnosticReason.TOOL_DISK_FULL;
        if (Contains("invalid data found")) return DiagnosticReason.TOOL_INVALID_DATA;
        return DownloadFailureClassifier.Classify(new ExternalProcessException("Tool failed.", result with { StandardError = tail })).Category switch
        {
            DownloadFailureCategory.HttpForbidden => DiagnosticReason.TOOL_HTTP_FORBIDDEN,
            DownloadFailureCategory.RateLimited => DiagnosticReason.TOOL_HTTP_THROTTLED,
            DownloadFailureCategory.ServerError => DiagnosticReason.TOOL_HTTP_SERVER_ERROR,
            DownloadFailureCategory.Network => DiagnosticReason.TOOL_NETWORK,
            DownloadFailureCategory.Authentication => DiagnosticReason.TOOL_AUTHENTICATION_REQUIRED,
            DownloadFailureCategory.HttpNotFound or DownloadFailureCategory.Unavailable or DownloadFailureCategory.Private => DiagnosticReason.TOOL_MEDIA_UNAVAILABLE,
            DownloadFailureCategory.Format => DiagnosticReason.TOOL_FORMAT_UNAVAILABLE,
            DownloadFailureCategory.Timeout => DiagnosticReason.TOOL_PROCESS_TIMEOUT,
            _ => DiagnosticReason.TOOL_PROCESS_FAILED
        };
    }

    private static async Task<ProcessOutput> ReadBoundedAsync(StreamReader reader, int limit, CancellationToken token, Action? observed, Action? stopOnLimit)
    {
        var buffer = new char[4096];
        var output = new StringBuilder(Math.Min(buffer.Length, limit));
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            observed?.Invoke();
            var accepted = Math.Min(read, limit - output.Length);
            output.Append(buffer, 0, accepted);
            truncated |= accepted != read;
            if (truncated && stopOnLimit is not null) { stopOnLimit(); break; }
        }
        return new([output.ToString()], 0, 0, truncated);
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    internal static string RedactArguments(IEnumerable<string> arguments)
    {
        var source = arguments.ToArray();
        var redacted = new List<string>(source.Length);
        string? redactNext = null;

        foreach (var argument in source)
        {
            if (redactNext is not null)
            {
                redacted.Add(redactNext);
                redactNext = null;
                continue;
            }

            if (argument is "--username" or "--password" or "--cookies-from-browser" or "--netrc-location")
            {
                redacted.Add(argument);
                redactNext = "<redacted>";
                continue;
            }

            if (argument == "--cookies")
            {
                redacted.Add(argument);
                redactNext = "<cookie-file>";
                continue;
            }

            if (ContainsSensitiveInlineValue(argument))
                redacted.Add("<redacted>");
            else if (Uri.TryCreate(argument, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                redacted.Add($"<{uri.Scheme}-url>");
            else
                redacted.Add(argument);
        }

        return string.Join(' ', redacted.Select(QuoteForLog));
    }

    private static string QuoteForLog(string value) =>
        value.Any(char.IsWhiteSpace) ? $"\"{value.Replace("\"", "\\\"")}\"" : value;

    private static bool ContainsSensitiveInlineValue(string value) =>
        value.StartsWith("--geo-verification-proxy=", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("--proxy=", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("authorization:", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("cookie:", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("username=", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("password=", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("token=", StringComparison.OrdinalIgnoreCase);
}
