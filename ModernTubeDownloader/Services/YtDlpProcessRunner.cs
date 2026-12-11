using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpProcessRunner(
    AsyncProcessRunner processRunner,
    ToolManager toolManager,
    IAppLogger logger,
    YtDlpAuthenticationProvider? authentication = null)
{
    public IDisposable? BeginAuthenticationSession(string url) => authentication?.BeginSession(url);
    public Task ExecuteAuthenticationAttemptAsync(string url, Func<Task> attempt, CancellationToken token) =>
        authentication is null ? attempt() : authentication.ExecuteAsync(url, async () =>
        { await attempt().ConfigureAwait(false); return true; }, token, retryAtAttemptBoundary: true);
    public Task<ProcessRunResult> RunAsync(
        IReadOnlyList<string> arguments,
        Action<string>? standardOutputLine = null,
        Action<string>? standardErrorLine = null,
        CancellationToken cancellationToken = default,
        bool requireFfmpeg = false)
    {
        var boundary = arguments.ToList().IndexOf("--");
        var sourceUrl = boundary >= 0 && boundary + 1 < arguments.Count ? arguments[boundary + 1] : null;
        return RunWithAuthenticationAsync(arguments, boundary, sourceUrl, standardOutputLine, standardErrorLine,
            cancellationToken, requireFfmpeg, arguments.Contains("--dump-single-json"));
    }

    internal Task<ProcessRunResult> RunManagedAsync(YtDlpOperationContract operation, string sourceUrl,
        IReadOnlyList<string> arguments, Action<string>? standardOutputLine = null,
        Action<string>? standardErrorLine = null, CancellationToken cancellationToken = default)
    {
        var boundary = arguments.Count - 2;
        if (boundary < 0 || arguments[boundary] != "--" || arguments[boundary + 1] != sourceUrl)
            throw new InvalidOperationException("The managed yt-dlp invocation must end with its source URL.");
        return RunWithAuthenticationAsync(arguments, boundary, sourceUrl, standardOutputLine, standardErrorLine,
            cancellationToken, operation.RequiredTools.HasFlag(YtDlpToolRequirement.Ffmpeg),
            operation.Result == YtDlpResultKind.MetadataJson);
    }

    private async Task<ProcessRunResult> RunWithAuthenticationAsync(IReadOnlyList<string> arguments, int boundary,
        string? sourceUrl, Action<string>? standardOutputLine, Action<string>? standardErrorLine,
        CancellationToken cancellationToken, bool requireFfmpeg, bool structuredOutput)
    {
        Task<ProcessRunResult> Run() => RunInvocationAsync(arguments, boundary, sourceUrl,
            standardOutputLine, standardErrorLine, cancellationToken, requireFfmpeg, structuredOutput);

        return authentication is not null && sourceUrl is not null
            ? await authentication.ExecuteAsync(sourceUrl, Run, cancellationToken).ConfigureAwait(false)
            : await Run().ConfigureAwait(false);
    }

    private async Task<ProcessRunResult> RunInvocationAsync(IReadOnlyList<string> arguments, int boundary,
        string? sourceUrl, Action<string>? standardOutputLine, Action<string>? standardErrorLine,
        CancellationToken cancellationToken, bool requireFfmpeg, bool structuredOutput)
    {
        await using var tool = await toolManager.AcquireAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
        await using var javaScriptRuntime = await toolManager.AcquireAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
        using var auth = sourceUrl is not null ? authentication?.Prepare(sourceUrl) : null;
        var authenticated = arguments.ToList();
        if (auth is not null)
        {
            // All production builders delegate auth to this layer; reject accidental double ownership.
            if (authenticated.Any(a => a is "--cookies" or "--no-cookies" or "--cookies-from-browser" or "--no-cookies-from-browser"))
                throw new InvalidOperationException("Authentication arguments must have a single owner.");
            if (auth.CookiePath is { } cookiePath) authenticated.InsertRange(boundary, ["--cookies", cookiePath]);
        }
        Action<string>? safeError = standardErrorLine is null ? null : line => standardErrorLine(auth?.Redact(line) ?? line);
        Action<string>? safeOutput = standardOutputLine is null ? null : line => standardOutputLine(auth?.SanitizeOutput(line) ?? line);
        var effectiveArguments = BuildEffectiveArguments(javaScriptRuntime.ExecutablePath, authenticated);
        if (requireFfmpeg)
        {
            await using var ffmpeg = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            return await RunWithFfmpegAsync(ffmpeg.ExecutablePath, tool.ExecutablePath, effectiveArguments,
                safeOutput, safeError, cancellationToken, auth, structuredOutput).ConfigureAwait(false);
        }
        return await RunProcessAsync(tool.ExecutablePath, effectiveArguments, safeOutput, safeError, cancellationToken,
            auth, structuredOutput).ConfigureAwait(false);
    }

    private Task<ProcessRunResult> RunWithFfmpegAsync(string ffmpegPath, string ytDlpPath,
        IReadOnlyList<string> arguments, Action<string>? standardOutputLine, Action<string>? standardErrorLine,
        CancellationToken cancellationToken, AuthenticationInvocation? auth, bool structuredOutput)
    {
        var effective = new List<string>(arguments.Count + 2) { "--ffmpeg-location", Path.GetDirectoryName(ffmpegPath)! };
        effective.AddRange(arguments);
        return RunProcessAsync(ytDlpPath, effective, standardOutputLine, standardErrorLine, cancellationToken,
            auth, structuredOutput);
    }

    private async Task<ProcessRunResult> RunProcessAsync(string executablePath, IReadOnlyList<string> effectiveArguments,
        Action<string>? standardOutputLine, Action<string>? standardErrorLine, CancellationToken cancellationToken,
        AuthenticationInvocation? auth, bool structuredOutput)
    {
        var result = await processRunner.RunAsync(
            new ProcessRunRequest(executablePath, effectiveArguments, StandardOutputLine: standardOutputLine, StandardErrorLine: standardErrorLine)
            {
                OutputMode = structuredOutput ? ProcessOutputMode.Structured : ProcessOutputMode.Stream
            },
            cancellationToken).ConfigureAwait(false);

        if (auth is not null) result = result with { StandardError = result.StandardError.Select(auth.Redact).ToArray(),
            StandardOutput = result.StandardOutput.Select(auth.SanitizeOutput).ToArray() };
        if (!result.IsSuccess)
        {
            var message = ErrorMessageTranslator.FromYtDlp(result.StandardErrorText);
            logger.Warning($"yt-dlp failed with exit code {result.ExitCode}: {message}");
            throw new ExternalProcessException(message, result);
        }

        return result;
    }

    internal static IReadOnlyList<string> BuildEffectiveArguments(string denoPath, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(denoPath);
        var effective = new List<string>(arguments.Count + 2) { "--js-runtimes", $"deno:{denoPath}" };
        effective.AddRange(arguments);
        return effective;
    }
}
