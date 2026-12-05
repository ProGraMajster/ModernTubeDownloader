using System.Diagnostics;
using System.Text;

namespace ModernTubeDownloader.Infrastructure;

public sealed partial class AsyncProcessRunner(IAppLogger logger)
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

        var operation = Guid.NewGuid();
        var parent = ProcessLogContext.ParentOperationId;
        var tool = Path.GetFileNameWithoutExtension(request.FileName).ToLowerInvariant() switch
        { "yt-dlp" => 1, "ffmpeg" => 2, "ffprobe" => 3, "deno" => 4, _ => 0 };
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Requested, OperationId: operation,
            ParentOperationId: parent, Counts: new(Context: tool, CookieFile: request.Arguments.Contains("--cookies"),
                SponsorMark: request.Arguments.Contains("--sponsorblock-mark"))));
        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        WindowsProcessJob? processJob = null;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!process.Start())
                throw new ExternalProcessException($"Could not start {Path.GetFileName(request.FileName)}.");
            processJob = WindowsProcessJob.TryAssign(process, logger);
            process.StandardInput.Close();
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Started,
                OperationId: operation, ParentOperationId: parent, Counts: new(Context: tool)));
        }
        catch (Exception ex) when (ex is not ExternalProcessException)
        {
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                operation, parent, stopwatch.ElapsedMilliseconds, ex, new(Context: tool)));
            throw new ExternalProcessException($"Could not start {request.FileName}: {ex.Message}", null, ex);
        }

        using var activity = ProcessActivity.Track(process, request.FileName);
        // Accessing the redirected readers gives this runner their ownership.
        // Process.Dispose deliberately leaves readers obtained this way open.
        using var outputReader = process.StandardOutput;
        using var errorReader = process.StandardError;
        var outputMode = request.OutputMode ?? (request.StandardOutputLine is null ? ProcessOutputMode.Capture : ProcessOutputMode.Stream);
        var maximum = request.CaptureCharactersPerStream;
        var stdoutTask = maximum is { } stdoutLimit ? ReadBoundedAsync(outputReader, stdoutLimit, cancellationToken)
            : ReadLinesAsync(outputReader, outputMode, request.StandardOutputLine);
        var stderrTask = maximum is { } stderrLimit ? ReadBoundedAsync(errorReader, stderrLimit, cancellationToken)
            : ReadLinesAsync(errorReader, ProcessOutputMode.DiagnosticTail, request.StandardErrorLine);
        using var cancellationRegistration = cancellationToken.Register(() => TryKillProcessTree(process));

        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            // A tool can exit while a descendant still owns its redirected
            // pipes. Closing the job terminates descendants and lets both
            // line readers reach EOF, including after an external tool kill.
            processJob?.Dispose();
            processJob = null;
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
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
                operation, parent, stopwatch.ElapsedMilliseconds, error, new(Context: tool)));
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
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run,
            successful ? DiagnosticOutcome.Completed : DiagnosticOutcome.Failed,
            successful ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation, parent, stopwatch.ElapsedMilliseconds,
            Counts: new(Code: result.ExitCode, Context: tool, Items: output.Records, Errors: errorOutput.Records,
                Total: output.Lines.Count + errorOutput.Lines.Count,
                Dropped: maximum is null ? output.Records + errorOutput.Records - output.Lines.Count - errorOutput.Lines.Count : null)));
        if (result.IsSuccess && incompleteResult)
            throw new InvalidDataException("The tool result exceeded its output limit.");
        return result;
    }

    private static async Task<ProcessOutput> ReadBoundedAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var buffer = new char[4096];
        var output = new StringBuilder(Math.Min(buffer.Length, limit));
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            var accepted = Math.Min(read, limit - output.Length);
            output.Append(buffer, 0, accepted);
            truncated |= accepted != read;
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
        value.Contains("authorization:", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("cookie:", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("username=", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("password=", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("token=", StringComparison.OrdinalIgnoreCase);
}
