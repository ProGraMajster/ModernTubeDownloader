using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

// The two literal destinations belong to this job. There is no mutable preset lookup at execution.
internal static class LocalRouteApproval
{
    internal static bool SupportsSource(string? source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" &&
        url.UserInfo.Length == 0 && !YoutubeHttpContinuity.Applies(source) &&
        !url.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

    internal static string AnalysisSource(string source, string legacy)
    {
        if (!string.IsNullOrWhiteSpace(legacy) ||
            !YtDlpMetadataService.TryValidateSourceUrl(source, out var normalized, out _) ||
            !SupportsSource(normalized) || YtDlpMetadataService.IsPlaylistUrl(normalized))
            throw new ArgumentException("Network.RouteJob");
        return normalized;
    }

    internal static void CheckDiscovery(VideoMetadata video, string source)
    {
        if (video.WebpageUrl != source || video.MediaType is not (null or "video") ||
            video.IsLive == true || MediaAvailabilityPolicy.Classify(video) != MediaAvailabilityKind.Ready ||
            video.Formats.Count == 0 || string.IsNullOrWhiteSpace(video.Id) ||
            video.Extractor?.StartsWith("youtube", StringComparison.OrdinalIgnoreCase) == true)
            throw new ArgumentException("Network.RouteJob");
    }

    // Some native HLS playlists report neither codec for their only combined rendition.
    // Do not guess for automatic selection. Require explicit b and probe both tracks.
    internal static bool NeedsCombinedProbe(VideoMetadata? metadata, YtDlpMediaIntent? media) =>
        media is { Mode: YtDlpFormatMode.Native, Format: "b", Audio: null,
            Workflow.Network: { Proxy: YtDlpProxyMode.Explicit, WithoutCredentials: true } network } &&
        YtDlpNetworkPolicy.IsHttpRoute(network.ProxyEndpoint) &&
        metadata is { MetadataOnly: false, IsLive: not true, Formats: [{ Protocol: "m3u8_native", Extension: "mp4",
            Height: > 0, AudioCodec: null, VideoCodec: null } opaque] } &&
        (!opaque.AdditionalData.TryGetValue("has_drm", out var drm) || drm.ValueKind == JsonValueKind.False) &&
        SupportsSource(metadata.WebpageUrl);

    internal static void CheckOptions(YtDlpMediaIntent media, SubtitleOptions subtitles, SponsorBlockOptions sponsor, string legacy)
    {
        if (media.Workflow?.Network is not { RequiresRouteReview: true } network) return;
        YtDlpNetworkPolicy.Freeze(network);
        if (subtitles.Enabled || sponsor.Mode != SponsorBlockMode.Off || !string.IsNullOrWhiteSpace(legacy) ||
            media.Workflow != new YtDlpWorkflowIntent(Archive: media.Workflow.Archive, Network: network) ||
            media != new YtDlpMediaIntent(Workflow: media.Workflow) &&
            media != new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Workflow: media.Workflow))
            throw new ArgumentException("Network.RouteJob");
    }

    private static byte[] Binding(DownloadQueueItem item, YtDlpMediaIntent media, string legacy)
    {
        CheckOptions(media, item.SubtitleOptions, item.SponsorBlockOptions, legacy);
        if (item.PlaylistId is not null || item.PlaylistImportId is not null || item.VerifyForPlaylistJoin ||
            item.PlaylistJoin is not null || item.LiveSession is not null || item.SponsorApproval is not null ||
            item.QualityPresetId == QualityPreset.Original.Id || item.RequestedRange is not { Mode: MediaRangeMode.Full } ||
            !SupportsSource(item.SourceUrl))
            throw new ArgumentException("Network.RouteJob");
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = 15, item.Id, item.JobSessionId, item.SourceUrl, item.VideoId,
            item.QualityPresetId, item.PreferredVideoContainer, Media = media
        }, JsonDefaults.Options));
    }

    internal static string Create(DownloadQueueItem item, YtDlpMediaIntent media) =>
        Convert.ToBase64String(ProtectedData.Protect(Binding(item, media, ""), null, DataProtectionScope.CurrentUser));

    internal static void Verify(DownloadQueueItem? target, YtDlpMediaIntent? media, string legacy)
    {
        if (media?.Workflow?.Network?.RequiresRouteReview != true && target?.LocalRouteApproval is null) return;
        try
        {
            if (media?.Workflow?.Network?.RequiresRouteReview == true &&
                target?.LocalRouteApproval is { Length: > 0 and < 4096 } proof &&
                CryptographicOperations.FixedTimeEquals(Binding(target, media, legacy),
                    ProtectedData.Unprotect(Convert.FromBase64String(proof), null, DataProtectionScope.CurrentUser))) return;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { }
        throw new ArgumentException("Network.RouteJob");
    }
}
