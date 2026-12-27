using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using System.Net;
using System.Net.NetworkInformation;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpProcessRunner(
    AsyncProcessRunner processRunner,
    ToolManager toolManager,
    IAppLogger logger,
    YtDlpAuthenticationProvider? authentication = null)
{
    private readonly YtDlpRuntimeVerifier runtimeVerifier = new(processRunner);
    internal IProcessRunner Invocations { get; init; } = processRunner;

    internal async Task<string> ReviewedRouteDigestAsync(CancellationToken token)
    {
        await using var lease = await toolManager.AcquireReviewedYtDlpAsync(
            YtDlpNetworkPolicy.Id, runtimeVerifier, token).ConfigureAwait(false);
        if (lease?.RuntimeEvidence is not { } runtime ||
            !YtDlpReviewedReleases.Allows(runtime.Identity, YtDlpNetworkPolicy.Id) ||
            runtime.Identity.Sha256 is not { Length: 64 } digest)
            throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
        return digest;
    }

    internal async Task<ProcessRunResult?> ReadLocalCommentsAsync(LocalCommentRequest request, CancellationToken token)
    {
        if (!LocalVodSearch.IsYoutubeUrl(request.Source, request.VideoId)) throw new ArgumentException("CommentOptions.Scope");
        var args = LocalVideoComments.Arguments(request.Source, request.Options).ToList();
        if (!request.IncludeComments)
        {
            args.RemoveRange(args.IndexOf("--extractor-args"), 2);
            args[args.IndexOf("--write-comments")] = "--no-write-comments";
        }
        if (request.Network is { } network)
        {
            if (!LocalVideoComments.SupportsRoute(network)) throw new ArgumentException("Refresh.Scope");
            ValidateLocalAddress(network);
            // No credentials are acquired on this path. Preserve the route and language within the bounded probe.
            var routing = YtDlpNetworkPolicy.Arguments(network with { Extractor = YtDlpExtractorProfile.Automatic,
                ExtractorRetries = null, SleepRequests = Math.Max(.35m, network.SleepRequests ?? 0),
                SocketTimeout = Math.Min(5, network.SocketTimeout ?? 5) }, YtDlpOperation.Metadata);
            args.RemoveRange(args.IndexOf("--socket-timeout"), 2);
            args.RemoveRange(args.IndexOf("--sleep-requests"), 2);
            args.InsertRange(args.IndexOf("--"), routing.Where(x => x is not ("--no-cookies" or "--no-cookies-from-browser")));
        }
        await using var executable = await toolManager.AcquireReviewedYtDlpAsync(
            YtDlpMediaPolicy.Id, runtimeVerifier, token).ConfigureAwait(false);
        if (executable?.RuntimeEvidence is not { Identity: { } identity } ||
            !YtDlpReviewedReleases.Allows(identity, YtDlpMediaPolicy.Id)) return null;
        return await Invocations.RunAsync(new ProcessRunRequest(executable.ExecutablePath, args)
        {
            CaptureCharactersPerStream = LocalVideoComments.CaptureLimit,
            StopOnCaptureLimit = true, EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" }
        }, token).ConfigureAwait(false);
    }

    internal async Task<string> ReadLocalSearchAsync(string input, CancellationToken token)
    {
        if (!LocalVodSearch.TryPhrase(input, out var phrase)) throw new ArgumentException(LocalVodSearch.InvalidPhrase);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            await using var executable = await AcquireAsync(ExternalToolKind.YtDlp, false, limit.Token).ConfigureAwait(false);
            var result = await Invocations.RunAsync(new ProcessRunRequest(executable.ExecutablePath,
                ["--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes",
                 "--no-cache-dir", "--flat-playlist", "--skip-download", "--dump-single-json",
                 "--encoding", "utf-8", "--socket-timeout", "6", "--retries", "0", "--extractor-retries", "0",
                 "--use-extractors", "youtube:search,youtube", "--playlist-end", LocalVodSearch.ResultLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                 "--", $"ytsearch{LocalVodSearch.ResultLimit}:{phrase}"])
                {
                    CaptureCharactersPerStream = LocalVodSearch.CaptureLimit,
                    EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" }
                }, limit.Token).ConfigureAwait(false);
            if (!result.IsSuccess || result.OutputTruncated)
                throw new InvalidDataException(LocalVodSearch.InvalidResult);
            return result.StandardOutputText;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("Local search exceeded its deadline."); }
    }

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

    internal async Task<VideoMetadata> ResolveHlsAsync(string source, YtDlpMediaInvocation media, CancellationToken token,
        YtDlpNetworkIntent? network = null)
    {
        string[] args = ["--ignore-config", "--no-playlist", "--simulate", "--dump-single-json",
            "--clean-info-json", "--encoding", "utf-8", "--", source];
        var result = await RunWithAuthenticationAsync(args, args.Length - 2, source, null, null, token,
            true, true, media: media, network: network, context: YtDlpOperation.Vod).ConfigureAwait(false);
        if (result.OutputTruncated) throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
        return YtDlpMetadataReader.ReadVideo(result.StandardOutput, source);
    }

    internal Task<ProcessRunResult> RunManagedAsync(YtDlpOperationContract operation, string sourceUrl,
        IReadOnlyList<string> arguments, Action<string>? standardOutputLine = null,
        Action<string>? standardErrorLine = null, CancellationToken cancellationToken = default,
        YtDlpSubtitleInvocation? subtitles = null, YtDlpMediaInvocation? media = null, YtDlpNetworkIntent? network = null,
        string? discoveryDigest = null)
    {
        if (operation.Operation == YtDlpOperation.ExpertCli)
            throw new InvalidOperationException("Expert CLI requires a separate local execution boundary.");
        var boundary = arguments.Count - 2;
        if (boundary < 0 || arguments[boundary] != "--" || arguments[boundary + 1] != sourceUrl)
            throw new InvalidOperationException("The managed yt-dlp invocation must end with its source URL.");
        if (subtitles is not null && operation.Operation != YtDlpOperation.Subtitles)
            throw new InvalidOperationException("Subtitle options require the subtitle execution context.");
        if (media is not null && operation.Operation != YtDlpOperation.Vod)
            throw new InvalidOperationException("Media options require the VOD execution context.");
        network ??= media?.Intent.Workflow?.Network ?? subtitles?.Snapshot.Media?.Workflow?.Network;
        if (network is not null && operation.Operation is not (YtDlpOperation.Vod or YtDlpOperation.Subtitles or YtDlpOperation.Metadata))
            throw new InvalidOperationException("Managed network profiles require a VOD job context.");
        // HLS fixups can invoke FFmpeg even when a VOD selected just one format.
        var useFfmpeg = media is not null || operation.RequiredTools.HasFlag(YtDlpToolRequirement.Ffmpeg) ||
            operation.Operation == YtDlpOperation.Vod && toolManager.CanMerge;
        return RunWithAuthenticationAsync(arguments, boundary, sourceUrl, standardOutputLine, standardErrorLine,
            cancellationToken, useFfmpeg,
            operation.Result == YtDlpResultKind.MetadataJson, subtitles, media, network, operation.Operation, discoveryDigest);
    }

    private async Task<ProcessRunResult> RunWithAuthenticationAsync(IReadOnlyList<string> arguments, int boundary,
        string? sourceUrl, Action<string>? standardOutputLine, Action<string>? standardErrorLine,
        CancellationToken cancellationToken, bool requireFfmpeg, bool structuredOutput,
        YtDlpSubtitleInvocation? subtitles = null, YtDlpMediaInvocation? media = null, YtDlpNetworkIntent? network = null,
        YtDlpOperation context = YtDlpOperation.Metadata, string? discoveryDigest = null)
    {
        Task<ProcessRunResult> Run() => RunInvocationAsync(arguments, boundary, sourceUrl,
            standardOutputLine, standardErrorLine, cancellationToken, requireFfmpeg, structuredOutput, subtitles, media, network, context, discoveryDigest);

        return authentication is not null && sourceUrl is not null && YtDlpNetworkPolicy.UsesCredentials(network)
            ? await authentication.ExecuteAsync(sourceUrl, Run, cancellationToken).ConfigureAwait(false)
            : await Run().ConfigureAwait(false);
    }

    private async Task<ProcessRunResult> RunInvocationAsync(IReadOnlyList<string> arguments, int boundary,
        string? sourceUrl, Action<string>? standardOutputLine, Action<string>? standardErrorLine,
        CancellationToken cancellationToken, bool requireFfmpeg, bool structuredOutput, YtDlpSubtitleInvocation? subtitles,
        YtDlpMediaInvocation? media, YtDlpNetworkIntent? network, YtDlpOperation context, string? discoveryDigest)
    {
        var typedInvocation = subtitles is not null || media is not null || network is not null;
        if (network?.RequiresRouteReview == true)
        {
            YtDlpNetworkPolicy.Freeze(network);
            if (context is not (YtDlpOperation.Vod or YtDlpOperation.Metadata) ||
                context == YtDlpOperation.Vod && media?.Intent.Workflow?.Network != network ||
                sourceUrl is null || arguments.Take(boundary).Any(LocalRouteOutput.Conflicts))
                throw new ArgumentException("Network.RouteJob");
        }
        var requiredPolicy = network is not null ? YtDlpNetworkPolicy.Id :
            media is not null ? YtDlpMediaPolicy.Id : subtitles is not null ? YtDlpSubtitlePolicy.Id : null;
        ValidateLocalAddress(network);
        var binding = media?.TransferWorkspace is { } workspace ? Path.Combine(workspace, ".mtd-runtime") : null;
        var requiredDigest = binding is null ? discoveryDigest : ReadTransferBinding(binding);
        await using var tool = (requiredPolicy is not null
                ? await toolManager.AcquireReviewedYtDlpAsync(requiredPolicy, runtimeVerifier, cancellationToken, requiredDigest,
                    network is not null && media is not null ? YtDlpMediaPolicy.Id :
                    network is not null && subtitles is not null ? YtDlpSubtitlePolicy.Id : null).ConfigureAwait(false) : null)
            ?? (media is not null || network is not null ? throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported)
                : await AcquireAsync(ExternalToolKind.YtDlp, typedInvocation, cancellationToken).ConfigureAwait(false));
        await using var javaScriptRuntime = await AcquireAsync(ExternalToolKind.Deno, typedInvocation, cancellationToken).ConfigureAwait(false);
        await using var ffmpeg = requireFfmpeg
            ? await AcquireAsync(ExternalToolKind.Ffmpeg, typedInvocation, cancellationToken).ConfigureAwait(false) : null;
        using var auth = sourceUrl is not null && YtDlpNetworkPolicy.UsesCredentials(network) ? authentication?.Prepare(sourceUrl) : null;
        var authenticated = arguments.ToList();
        var restrictToolSearch = tool.Managed;
        await using var executable = typedInvocation && tool.RuntimeEvidence is null ? YtDlpRuntimeVerifier.OpenLeasedExecutable(tool) : null;
        if (typedInvocation)
        {
            var runtime = tool.RuntimeEvidence ?? await runtimeVerifier.InspectAsync(tool, executable!, cancellationToken).ConfigureAwait(false);
            restrictToolSearch |= runtime.Status == YtDlpReviewStatus.Reviewed;
            if (network?.RequiresRouteReview == true && !YtDlpReviewedReleases.Allows(runtime.Identity, YtDlpNetworkPolicy.Id))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            var available = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript;
            if (ffmpeg is not null) available |= YtDlpToolRequirement.Ffmpeg;
            if (ffmpeg?.FfprobePath is { } probe && File.Exists(probe)) available |= YtDlpToolRequirement.Ffprobe;
            var typed = media is not null ? YtDlpInvocationComposer.MediaArguments(media, runtime, available)
                : subtitles is not null ? YtDlpInvocationComposer.SubtitleArguments(subtitles, runtime, available) : [];
            if (media is not null)
            {
                if (!available.HasFlag(YtDlpToolRequirement.Ffprobe))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable);
                await ValidateMediaToolsAsync(ffmpeg!, media.Intent, cancellationToken).ConfigureAwait(false);
                if (binding is not null && requiredDigest is null)
                {
                    if (runtime.Identity.Sha256 is not { Length: 64 } digest)
                        throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
                    await using var receipt = new FileStream(binding, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await receipt.WriteAsync(System.Text.Encoding.ASCII.GetBytes(digest), cancellationToken).ConfigureAwait(false);
                    receipt.Flush(flushToDisk: true);
                }
            }
            authenticated.InsertRange(boundary, typed);
            boundary += typed.Count;
            if (network is not null)
            {
                var routing = YtDlpNetworkPolicy.Arguments(network, context);
                authenticated.InsertRange(boundary, routing);
                boundary += routing.Count;
            }
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Validate, DiagnosticOutcome.Completed,
                ParentOperationId: ProcessLogContext.ParentOperationId, Counts: new(Code: (int)runtime.Status))
            {
                Attempt = ProcessLogContext.Attempt,
                Reason = runtime.Status == YtDlpReviewStatus.Reviewed
                    ? DiagnosticReason.YTDLP_REVIEWED_RUNTIME : DiagnosticReason.YTDLP_COMPATIBILITY_RUNTIME
            });
        }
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
        var prefix = ffmpeg is null ? null : Path.GetDirectoryName(ffmpeg.ExecutablePath);
        if (prefix is not null) effectiveArguments = ["--ffmpeg-location", prefix, .. effectiveArguments];
        return await RunProcessAsync(tool.ExecutablePath, effectiveArguments, safeOutput, safeError, cancellationToken,
            auth, structuredOutput, prefix, restrictToolSearch && context == YtDlpOperation.Vod,
            context == YtDlpOperation.Vod && YoutubeHttpContinuity.Applies(sourceUrl),
            network is { RequiresRouteReview: true } ? network : null).ConfigureAwait(false);
    }

    private static void ValidateLocalAddress(YtDlpNetworkIntent? network)
    {
        if (network?.SourceAddress is not { } address || !IPAddress.TryParse(address, out var requested)) return;
        if (IPAddress.IsLoopback(requested)) return;
        if (!NetworkInterface.GetAllNetworkInterfaces().Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Any(local => local.Address.Equals(requested)))
            throw new InvalidDataException("Network.AddressUnavailable");
    }

    private static string? ReadTransferBinding(string binding)
    {
        if (OrganizerPathSafety.CheckAncestors(binding) is null)
        {
            if (Directory.Exists(Path.GetDirectoryName(binding)) && Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(binding)!).Any())
                throw new InvalidDataException("Transfer.InvalidWorkspace");
            return null;
        }
        using var file = new FileStream(binding, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != 64) throw new InvalidDataException("Transfer.InvalidWorkspace");
        Span<byte> bytes = stackalloc byte[64];
        file.ReadExactly(bytes);
        var digest = System.Text.Encoding.ASCII.GetString(bytes);
        if (!digest.All(Uri.IsHexDigit)) throw new InvalidDataException("Transfer.InvalidWorkspace");
        return digest;
    }

    private async Task<ToolUsageLease> AcquireAsync(ExternalToolKind kind, bool typedInvocation,
        CancellationToken token)
    {
        try { return await toolManager.AcquireAsync(kind, token).ConfigureAwait(false); }
        catch (InvalidOperationException) when (typedInvocation)
        { throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable); }
    }

    internal async Task ValidateMediaToolsAsync(ToolUsageLease ffmpeg, YtDlpMediaIntent intent, CancellationToken token)
    {
        var (encoder, audioMuxer) = intent.Audio switch
        {
            YtDlpAudioFormat.Mp3 => ("libmp3lame", "mp3"),
            YtDlpAudioFormat.Aac => ("aac", "adts"),
            YtDlpAudioFormat.M4a => ("aac", "ipod"),
            YtDlpAudioFormat.Opus => ("libopus", "opus"),
            YtDlpAudioFormat.Vorbis => ("libvorbis", "ogg"),
            YtDlpAudioFormat.Flac => ("flac", "flac"),
            YtDlpAudioFormat.Alac => ("alac", "ipod"),
            YtDlpAudioFormat.Wav => ("pcm_s16le", "wav"),
            YtDlpAudioFormat.Best => ("libmp3lame", "mp3"), // Conversion fallback for unknown source codecs.
            _ => ((string?)null, (string?)null)
        };
        var requiredMuxers = new[] { audioMuxer, GetMuxer(intent.Merge), GetMuxer(intent.Remux), GetMuxer(intent.Recode) }
            .OfType<string>().ToArray();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        if (encoder is not null && !(await ReadNames("-encoders", @"(?m)^\s*A[A-Z.]{5}\s+([a-z0-9_]+)\s+")
                .ConfigureAwait(false)).Contains(encoder) ||
            requiredMuxers.Length > 0 && !requiredMuxers.All((await ReadNames("-muxers", @"(?m)^\s*E\s+([-a-z0-9_,]+)\s+")
                .ConfigureAwait(false)).Contains))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable);

        if (intent.Recode is { } recode)
        {
            var muxer = GetMuxer(recode)!;
            var codecOutput = await Inspect(["-codecs"]).ConfigureAwait(false);
            var encodable = System.Text.RegularExpressions.Regex.Matches(codecOutput, @"(?m)^\s*[D.]E[VAS][A-Z.]{3}\s+([a-z0-9_]+)\s+")
                .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            var muxerOutput = await Inspect(["-h", $"muxer={muxer}"]).ConfigureAwait(false);
            var defaults = System.Text.RegularExpressions.Regex.Matches(muxerOutput, @"(?m)^\s*Default (?:video|audio) codec: ([a-z0-9_]+)\.")
                .Select(match => match.Groups[1].Value).ToArray();
            var demuxer = recode == YtDlpMediaContainer.Webm ? "matroska" : recode == YtDlpMediaContainer.Mp4 ? "mov" : muxer;
            if (defaults.Length < 2 || !defaults.All(encodable.Contains) ||
                !(await ReadNames("-demuxers", @"(?m)^\s*D\s+([-a-z0-9_,]+)\s+").ConfigureAwait(false)).Contains(demuxer) ||
                recode == YtDlpMediaContainer.Avi &&
                !(await ReadNames("-encoders", @"(?m)^\s*V[A-Z.]{5}\s+([a-z0-9_]+)\s+").ConfigureAwait(false)).Contains("libxvid"))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable);
        }

        async Task<HashSet<string>> ReadNames(string flag, string pattern)
            => System.Text.RegularExpressions.Regex.Matches(await Inspect([flag]).ConfigureAwait(false), pattern)
                .SelectMany(row => row.Groups[1].Value.Split(',')).ToHashSet(StringComparer.Ordinal);

        async Task<string> Inspect(IReadOnlyList<string> flags)
        {
            try
            {
                var result = await processRunner.RunAsync(new ProcessRunRequest(ffmpeg.ExecutablePath, ["-hide_banner", .. flags])
                    { CaptureCharactersPerStream = 128 * 1024 }, limit.Token).ConfigureAwait(false);
                if (!result.IsSuccess || result.OutputTruncated)
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable);
                return result.StandardOutputText;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable); }
            catch (ExternalProcessException)
            { throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable); }
        }

        static string? GetMuxer(YtDlpMediaContainer? container) => container switch
        {
            YtDlpMediaContainer.Mkv => "matroska",
            { } value => YtDlpMediaPolicy.Name(value),
            _ => null
        };
    }

    private async Task<ProcessRunResult> RunProcessAsync(string executablePath, IReadOnlyList<string> effectiveArguments,
        Action<string>? standardOutputLine, Action<string>? standardErrorLine, CancellationToken cancellationToken,
        AuthenticationInvocation? auth, bool structuredOutput, string? searchPathPrefix, bool restrictToolSearch, bool guardHttp,
        YtDlpNetworkIntent? route = null)
    {
        var request = new ProcessRunRequest(executablePath, effectiveArguments, StandardOutputLine: standardOutputLine,
            StandardErrorLine: standardErrorLine)
        {
            OutputMode = structuredOutput ? ProcessOutputMode.Structured : ProcessOutputMode.Stream,
            // AsyncProcessRunner applies the FFmpeg directory after the environment override.
            // Deno is always selected by its full path. Do not inherit unrelated tools for managed VOD.
            EnvironmentOverrides = restrictToolSearch ? new Dictionary<string, string> { ["PATH"] = "" } : null,
            SearchPathPrefix = searchPathPrefix
        };
        if (route is not null) request = LocalRouteOutput.Protect(request, route);
        var result = guardHttp
            ? await YoutubeHttpContinuity.RunAsync(Invocations, request, cancellationToken).ConfigureAwait(false)
            : await Invocations.RunAsync(request, cancellationToken).ConfigureAwait(false);

        if (route is not null) result = LocalRouteOutput.Filter(result, route, structuredOutput);
        // The sanitiser may replace an entire diagnostic. Only the closed category can cross that boundary.
        var accessFailure = auth is not null && !result.IsSuccess
            ? DownloadFailureClassifier.ClassifyAccessFailure(result.StandardErrorText) : null;
        if (auth is not null) result = result with { StandardError = result.StandardError.Select(auth.Redact).ToArray(),
            StandardOutput = result.StandardOutput.Select(auth.SanitizeOutput).ToArray() };
        if (!result.IsSuccess)
        {
            var message = accessFailure == DownloadFailureCategory.Authentication
                ? "The service requires sign-in or verification."
                : ErrorMessageTranslator.FromYtDlp(result.StandardErrorText);
            logger.Warning($"yt-dlp failed with exit code {result.ExitCode}: {message}");
            throw new ExternalProcessException(message, result) { RedactedAccessFailure = accessFailure };
        }

        return result;
    }

    // The compatibility path must never silently discover plugins, runtimes or remote components.
    // A binary too old to recognize the switches must fail without an unrestricted fallback.
    internal static IReadOnlyList<string> BuildEffectiveArguments(string denoPath, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(denoPath);
        return [.. YtDlpRuntimeVerifier.RuntimeRestrictions, "--js-runtimes", $"deno:{denoPath}", .. arguments];
    }
}
