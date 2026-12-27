using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpMetadataService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    private static readonly TimeSpan PlaylistAnalysisTimeout = TimeSpan.FromMinutes(5);

    internal Task<string> ReviewedRouteDigestAsync(CancellationToken token) => runner.ReviewedRouteDigestAsync(token);

    internal async Task<VideoMetadata> AnalyzeReviewedAsync(string source, YtDlpNetworkIntent network,
        string digest, CancellationToken token)
    {
        var url = LocalRouteApproval.AnalysisSource(source, settings.Current.CustomYtDlpArguments);
        if (YtDlpNetworkPolicy.Freeze(network)?.RequiresRouteReview != true)
            throw new ArgumentException("Network.RouteReview");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            var video = await AnalyzeCoreAsync(url, YtDlpOperation.Metadata, "", limit.Token, network,
                metadataOnly: false, discoveryDigest: digest).ConfigureAwait(false);
            LocalRouteApproval.CheckDiscovery(video, url);
            return video;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("Profiled analysis exceeded its deadline."); }
    }

    public Task<VideoMetadata> AnalyzeAsync(string sourceUrl, CancellationToken cancellationToken = default)
        => AnalyzeCoreAsync(sourceUrl, YtDlpOperation.Metadata, settings.Current.CustomYtDlpArguments, cancellationToken);

    internal Task<VideoMetadata> AnalyzeLocalAsync(string sourceUrl, CancellationToken token = default) =>
        AnalyzeCoreAsync(sourceUrl, YtDlpOperation.Metadata, settings.Current.CustomYtDlpArguments, token,
            metadataOnly: settings.Current.AllowMetadataOnlyAnalysis);

    public Task<VideoMetadata> AnalyzeSourceAsync(string sourceUrl, CancellationToken cancellationToken = default)
        => AnalyzeCoreAsync(sourceUrl, YtDlpOperation.SourcePreview, settings.Current.CustomYtDlpArguments, cancellationToken);

    internal Task<VideoMetadata> AnalyzeLocalSourceAsync(string sourceUrl, CancellationToken token = default) =>
        AnalyzeCoreAsync(sourceUrl, YtDlpOperation.SourcePreview, settings.Current.CustomYtDlpArguments, token,
            metadataOnly: settings.Current.AllowMetadataOnlyAnalysis);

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
        string legacyArguments, CancellationToken cancellationToken, YtDlpNetworkIntent? network = null,
        bool? metadataOnly = null, bool inspectPlaylistRow = false, string? discoveryDigest = null)
    {
        if (!TryValidateSourceUrl(sourceUrl, out var normalizedUrl, out var validationError))
            throw new ArgumentException(validationError, nameof(sourceUrl));

        var arguments = BuildArguments(normalizedUrl, legacyArguments, metadataOnly: metadataOnly,
            inspectPlaylistRow: inspectPlaylistRow);
        if (discoveryDigest is not null)
        {
            var single = arguments.ToList();
            single.InsertRange(single.Count - 2, ["--flat-playlist", "--playlist-end", "1", "--no-cache-dir"]);
            arguments = single;
        }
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
            cancellationToken: cancellationToken, network: network, discoveryDigest: discoveryDigest).ConfigureAwait(false);
        if (metadataOnly is not null && (result.OutputTruncated || result.StandardOutput.All(string.IsNullOrWhiteSpace)))
            throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete);
        VideoMetadata metadata;
        try { metadata = YtDlpMetadataReader.ReadVideo(result.StandardOutput, normalizedUrl, metadataOnly == true); }
        catch (InvalidDataException) when (metadataOnly is not null)
        { throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete); }
        // A successful process can still return a video without any media.
        // Checked playlist rows must retain their own identity and KnownNoFormats checks.
        if (context == YtDlpOperation.Metadata && metadataOnly == false && !inspectPlaylistRow && discoveryDigest is null &&
            metadata.MediaType is not ("playlist" or "multi_video" or "url" or "url_transparent") &&
            metadata.Formats.Count == 0 && string.IsNullOrWhiteSpace(metadata.MediaUrl) &&
            MediaAvailabilityPolicy.Classify(metadata) == MediaAvailabilityKind.Ready)
            throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete);
        if (metadataOnly is not null && metadata.WebpageUrl != normalizedUrl &&
            FormatSelector.OffersOriginal(metadata, PreferredVideoContainer.Auto))
            throw new InvalidDataException("MediaOptions.OriginalChanged");
        logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Match, DiagnosticOutcome.Completed,
            ParentOperationId: ProcessLogContext.ParentOperationId, Counts: new(Items: metadata.Formats.Count)));
        return metadata;
    }

    public async Task<PlaylistMetadata> AnalyzePlaylistAsync(string sourceUrl, CancellationToken cancellationToken = default,
        bool detectedPlaylist = false) => await AnalyzePlaylistCoreAsync(sourceUrl, cancellationToken, detectedPlaylist, null).ConfigureAwait(false);

    internal Task<PlaylistMetadata> AnalyzeLocalPlaylistAsync(string sourceUrl, CancellationToken token, bool detectedPlaylist = false) =>
        AnalyzePlaylistCoreAsync(sourceUrl, token, detectedPlaylist, settings.Current.AllowMetadataOnlyAnalysis);

    private async Task<PlaylistMetadata> AnalyzePlaylistCoreAsync(string sourceUrl, CancellationToken cancellationToken,
        bool detectedPlaylist, bool? metadataOnly)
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
                BuildPlaylistArguments(normalizedUrl, legacyArguments, false, null, metadataOnly),
                cancellationToken: timeout.Token).ConfigureAwait(false);
            var json = result.StandardOutput.LastOrDefault(line => !string.IsNullOrWhiteSpace(line));
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("yt-dlp completed without returning playlist metadata JSON.");
            if (metadataOnly == true && result.OutputTruncated) throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete);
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
        bool useCookieFile = false, string? cookieFilePath = null, bool? metadataOnly = null, bool inspectPlaylistRow = false)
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
        if (inspectPlaylistRow) suffix.AddRange(["--no-playlist", "--no-flat-playlist"]);
        if (metadataOnly is { } allow) suffix.Add(MetadataFlag(allow));
        CookieFileService.AppendCookieArguments(suffix, useCookieFile, cookieFilePath);
        return YtDlpInvocationComposer.Compose(arguments, customArguments, suffix, normalizedUrl);
    }

    internal async Task<PlaylistFormatCheck> CheckPlaylistEntryAsync(PlaylistEntry entry, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            if (!entry.IsAvailable || string.IsNullOrWhiteSpace(entry.Id))
                return new(PlaylistCheckState.Failed, "Discovery.Identity");
            var metadata = await AnalyzeCoreAsync(entry.SourceUrl, YtDlpOperation.Metadata, settings.Current.CustomYtDlpArguments,
                limit.Token, metadataOnly: settings.Current.AllowMetadataOnlyAnalysis, inspectPlaylistRow: true).ConfigureAwait(false);
            var sameSource = LocalVodSearch.IsYoutubeUrl(entry.SourceUrl, entry.Id)
                ? LocalVodSearch.IsYoutubeUrl(metadata.WebpageUrl, entry.Id) &&
                  YtDlpArchivePolicy.Identify(metadata) == new DownloadArchiveIdentity("youtube", entry.Id)
                : TryValidateSourceUrl(metadata.WebpageUrl, out var url, out _) &&
                  TryValidateSourceUrl(entry.SourceUrl, out var expected, out _) && url == expected;
            if (!sameSource || metadata.Id != entry.Id || metadata.MediaType is "playlist" or "multi_video" or "url" or "url_transparent")
                return new(PlaylistCheckState.Failed, "Discovery.Identity");
            var availability = MediaAvailabilityPolicy.Classify(metadata);
            if (availability == MediaAvailabilityKind.MetadataOnly)
                return new(PlaylistCheckState.MetadataOnly, "Analysis.MetadataOnly",
                    new(metadata.Id, metadata.Title, metadata.DisplayChannel, metadata.DurationSeconds, metadata.UploadDate), KnownNoFormats: true);
            MediaAvailabilityPolicy.EnsureDownloadable(metadata);
            return FormatSelector.GetAvailablePresets(metadata).Count > 0
                ? new(PlaylistCheckState.Ready)
                : new(PlaylistCheckState.Failed, "Error.Download.Format", KnownNoFormats: true);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(PlaylistCheckState.Failed, "Error.Download.Timeout");
        }
        catch (Exception error) when (error is ExternalProcessException or MediaAvailabilityException or InvalidDataException)
        {
            var failure = DownloadFailureClassifier.Classify(error);
            return new(PlaylistCheckState.Failed, failure.UserMessageKey,
                KnownNoFormats: error is ExternalProcessException && failure.Category == DownloadFailureCategory.Format);
        }
    }

    private static string MetadataFlag(bool allow) => allow ? "--ignore-no-formats-error" : "--no-ignore-no-formats-error";

    internal static IReadOnlyList<string> BuildPlaylistArguments(string normalizedUrl, string? customArguments,
        bool useCookieFile = false, string? cookieFilePath = null, bool? metadataOnly = null)
    {
        var arguments = new List<string>
        {
            "--ignore-config", "--yes-playlist", "--flat-playlist", "--skip-download",
            "--dump-single-json", "--ignore-errors", "--no-warnings", "--encoding", "utf-8",
            "--playlist-end", (YtDlpSelectionPolicy.Limit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        var suffix = new List<string>();
        if (metadataOnly is { } allow) suffix.AddRange(["--flat-playlist", MetadataFlag(allow)]);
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
