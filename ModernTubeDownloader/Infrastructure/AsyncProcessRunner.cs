using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace ModernTubeDownloader.Infrastructure;

public sealed class AsyncProcessRunner(IAppLogger logger)
{
    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.CaptureCharactersPerStream is { } limit && (limit <= 0 ||
            request.StandardOutputLine is not null || request.StandardErrorLine is not null))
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
        var standardOutput = new ConcurrentQueue<string>();
        var standardError = new ConcurrentQueue<string>();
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
        var maximum = request.CaptureCharactersPerStream;
        var boundedOutput = maximum is { } stdoutLimit ? ReadBoundedAsync(outputReader, stdoutLimit, cancellationToken) : null;
        var boundedError = maximum is { } stderrLimit ? ReadBoundedAsync(errorReader, stderrLimit, cancellationToken) : null;
        Task stdoutTask = boundedOutput ?? (Task)ReadLinesAsync(outputReader, standardOutput, request.StandardOutputLine);
        Task stderrTask = boundedError ?? (Task)ReadLinesAsync(errorReader, standardError, request.StandardErrorLine);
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
        var result = new ProcessRunResult(process.ExitCode,
            boundedOutput is null ? standardOutput.ToArray() : [boundedOutput.Result.Text],
            boundedError is null ? standardError.ToArray() : [boundedError.Result.Text], stopwatch.Elapsed)
        {
            OutputTruncated = boundedOutput?.Result.Truncated == true || boundedError?.Result.Truncated == true
        };
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run,
            result.ExitCode == 0 ? DiagnosticOutcome.Completed : DiagnosticOutcome.Failed,
            result.ExitCode == 0 ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation, parent,
            stopwatch.ElapsedMilliseconds, Counts: new(Code: result.ExitCode, Context: tool, Items: standardOutput.Count, Errors: standardError.Count)));
        return result;
    }

    private static async Task<(string Text, bool Truncated)> ReadBoundedAsync(StreamReader reader, int limit, CancellationToken token)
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
        return (output.ToString(), truncated);
    }

    private async Task ReadLinesAsync(StreamReader reader, ConcurrentQueue<string> target, Action<string>? callback)
    {
        var callbackFailureLogged = false;
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            target.Enqueue(line);
            try { callback?.Invoke(line); }
            catch (Exception ex)
            {
                if (!callbackFailureLogged)
                {
                    callbackFailureLogged = true;
                    logger.Error("A process output callback failed; output draining will continue.", ex);
                }
            }
        }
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
