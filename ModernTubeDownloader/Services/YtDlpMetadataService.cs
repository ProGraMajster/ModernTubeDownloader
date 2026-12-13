using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpMetadataService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    private static readonly TimeSpan PlaylistAnalysisTimeout = TimeSpan.FromMinutes(5);

    public Task<VideoMetadata> AnalyzeAsync(string sourceUrl, CancellationToken cancellationToken = default)
        => AnalyzeCoreAsync(sourceUrl, YtDlpOperation.Metadata, settings.Current.CustomYtDlpArguments, cancellationToken);

    public Task<VideoMetadata> AnalyzeSourceAsync(string sourceUrl, CancellationToken cancellationToken = default)
        => AnalyzeCoreAsync(sourceUrl, YtDlpOperation.SourcePreview, settings.Current.CustomYtDlpArguments, cancellationToken);

    internal Task<VideoMetadata> AnalyzeLiveAsync(string sourceUrl, CancellationToken cancellationToken)
        => AnalyzeCoreAsync(sourceUrl, YtDlpOperation.LiveProbe, settings.Current.CustomYtDlpArguments, cancellationToken);

    internal async Task<VideoMetadata> AnalyzeJobAsync(string sourceUrl, string legacyArguments, CancellationToken cancellationToken,
        YtDlpNetworkIntent? network = null)
    {
        if (network is null) return await AnalyzeCoreAsync(sourceUrl, YtDlpOperation.Metadata, legacyArguments, cancellationToken).ConfigureAwait(false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        try { return await AnalyzeCoreAsync(sourceUrl, YtDlpOperation.Metadata, legacyArguments, deadline.Token, network).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Profiled job metadata analysis exceeded its deadline."); }
    }

    private async Task<VideoMetadata> AnalyzeCoreAsync(string sourceUrl, YtDlpOperation context,
        string legacyArguments, CancellationToken cancellationToken, YtDlpNetworkIntent? network = null)
    {
        if (!TryValidateSourceUrl(sourceUrl, out var normalizedUrl, out var validationError))
            throw new ArgumentException(validationError, nameof(sourceUrl));

        var arguments = BuildArguments(normalizedUrl, legacyArguments);
        if (context == YtDlpOperation.SourcePreview)
        {
            var bounded = arguments.ToList();
            var end = bounded.Count - 2;
            bounded.InsertRange(end, ["--flat-playlist", "--playlist-end", "50", "--socket-timeout", "20"]);
            if (IsPlaylistUrl(normalizedUrl)) bounded[bounded.IndexOf("--no-playlist")] = "--yes-playlist";
            arguments = bounded;
        }

        var operation = YtDlpOperationContract.For(context);
        var result = await runner.RunManagedAsync(operation, normalizedUrl, arguments,
            cancellationToken: cancellationToken, network: network).ConfigureAwait(false);
        var metadata = YtDlpMetadataReader.ReadVideo(result.StandardOutput, normalizedUrl);
        logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Match, DiagnosticOutcome.Completed,
            ParentOperationId: ProcessLogContext.ParentOperationId, Counts: new(Items: metadata.Formats.Count)));
        return metadata;
    }

    public async Task<PlaylistMetadata> AnalyzePlaylistAsync(string sourceUrl, CancellationToken cancellationToken = default,
        bool detectedPlaylist = false)
    {
        if (!TryValidateSourceUrl(sourceUrl, out var normalizedUrl, out var validationError))
            throw new ArgumentException(validationError, nameof(sourceUrl));
        if (!detectedPlaylist && !IsPlaylistUrl(normalizedUrl))
            throw new ArgumentException("The URL does not explicitly identify a playlist.", nameof(sourceUrl));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PlaylistAnalysisTimeout);
        try
        {
            var legacyArguments = settings.Current.CustomYtDlpArguments;
            var result = await runner.RunManagedAsync(YtDlpOperationContract.For(YtDlpOperation.PlaylistMetadata), normalizedUrl,
                BuildPlaylistArguments(normalizedUrl, legacyArguments, false, null),
                cancellationToken: timeout.Token).ConfigureAwait(false);
            var json = result.StandardOutput.LastOrDefault(line => !string.IsNullOrWhiteSpace(line));
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("yt-dlp completed without returning playlist metadata JSON.");
            var playlist = PlaylistMetadata.Parse(json, normalizedUrl, YtDlpSelectionPolicy.Limit);
            if (Utilities.CommandLineArgumentTokenizer.LimitsPlaylistPreview(legacyArguments)) playlist = playlist with { IsPartial = true };
            logger.Info($"Analyzed playlist id={playlist.Id}, entries={playlist.EntryCount}.");
            return playlist;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Playlist analysis exceeded the five-minute limit.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("yt-dlp returned malformed playlist metadata JSON.", ex);
        }
    }

    internal static IReadOnlyList<string> BuildArguments(string normalizedUrl, string? customArguments,
        bool useCookieFile = false, string? cookieFilePath = null)
    {
        var arguments = new List<string>
        {
            "--ignore-config",
            "--no-playlist",
            "--skip-download",
            "--dump-single-json",
            "--no-warnings",
            "--encoding", "utf-8"
        };
        var suffix = new List<string>();
        CookieFileService.AppendCookieArguments(suffix, useCookieFile, cookieFilePath);
        return YtDlpInvocationComposer.Compose(arguments, customArguments, suffix, normalizedUrl);
    }

    internal static IReadOnlyList<string> BuildPlaylistArguments(string normalizedUrl, string? customArguments,
        bool useCookieFile = false, string? cookieFilePath = null)
    {
        var arguments = new List<string>
        {
            "--ignore-config", "--yes-playlist", "--flat-playlist", "--skip-download",
            "--dump-single-json", "--ignore-errors", "--no-warnings", "--encoding", "utf-8",
            "--playlist-end", (YtDlpSelectionPolicy.Limit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        var suffix = new List<string>();
        CookieFileService.AppendCookieArguments(suffix, useCookieFile, cookieFilePath);
        return YtDlpInvocationComposer.Compose(arguments, customArguments, suffix, normalizedUrl);
    }

    public static bool IsPlaylistUrl(string sourceUrl)
    {
        if (!TryValidateSourceUrl(sourceUrl, out var normalized, out _)) return false;
        var uri = new Uri(normalized);
        var path = uri.AbsolutePath.TrimEnd('/');
        var leaf = path[(path.LastIndexOf('/') + 1)..];
        if (leaf.Equals("watch", StringComparison.OrdinalIgnoreCase) || leaf.Equals("shorts", StringComparison.OrdinalIgnoreCase))
            return false;
        if (leaf.Equals("playlist", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("playlists", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("sets", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("videoseries", StringComparison.OrdinalIgnoreCase))
            return true;
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment.Equals("playlist", StringComparison.OrdinalIgnoreCase) ||
                            segment.Equals("playlists", StringComparison.OrdinalIgnoreCase) ||
                            segment.Equals("sets", StringComparison.OrdinalIgnoreCase));
    }

    public static bool TryValidateSourceUrl(string? value, out string normalized, out string error)
    {
        normalized = value?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host))
        {
            error = "Enter a valid absolute HTTP or HTTPS media URL.";
            return false;
        }

        normalized = uri.AbsoluteUri;
        error = string.Empty;
        return true;
    }
}
