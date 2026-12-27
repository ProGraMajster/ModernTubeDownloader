using System.Net;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal sealed partial class VerifiedHttpTransfer
{
    // Older builds reject a different policy id. Never infer the new behavior
    // from a pre-existing snapshot containing formerly inactive fields.
    internal const string OptionsPolicy = "mtd-windows-verified-transfer-v1";

    internal static bool HasOptions(YtDlpMediaIntent? media) =>
        media?.Workflow?.Transfer is { HttpRetries: not null } or { HttpChunkBytes: not null } or { FragmentRetries: not null };

    internal static bool IsFile(Uri source) =>
        AllowedAddress(source) && extensions.Contains(Path.GetExtension(source.AbsolutePath));

    internal static bool IsPlaylist(Uri source) =>
        AllowedAddress(source) && source.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

    // Re-use the exact eligibility rules for anonymous downloads. Only the
    // parameters consumed by the managed client may be removed from this check.
    internal static YtDlpMediaIntent RoutingIntent(YtDlpMediaIntent intent)
    {
        var workflow = intent.Workflow!;
        return intent with { Workflow = workflow with
        {
            Transfer = workflow.Transfer! with { HttpRetries = null, HttpChunkBytes = null, FragmentRetries = null }
        } };
    }

    internal static bool AcceptsOptions(YtDlpMediaIntent media, string? url, SubtitleOptions subtitles,
        SponsorBlockOptions sponsor, string legacy)
    {
        if (!HasOptions(media) || legacy.Length != 0 || sponsor.Mode != SponsorBlockMode.Off || subtitles.Enabled ||
            !Uri.TryCreate(url, UriKind.Absolute, out var address)) return false;
        var transfer = media.Workflow!.Transfer!;
        var route = RoutingIntent(media);
        if (transfer.FragmentRetries is null)
            return SelectSource(url, route, MediaTimeRange.Full, subtitles, sponsor, legacy) is not null;
        return transfer is { HttpRetries: null, HttpChunkBytes: null, SkipMissingFragments: not true, Continue: not null } &&
            IsPlaylist(address) && PlaylistOptions(route);
    }

    internal static bool AcceptsOptions(YtDlpMediaIntent media, DownloadQueueItem item, SubtitleOptions subtitles, string legacy) =>
        item is { PlaylistId: null, LiveSession: null, VerifyForPlaylistJoin: false, ExpectedYoutubeMediaId: null,
            RequestedRange.Mode: MediaRangeMode.Full, SponsorApproval: null, LocalRouteApproval: null } &&
        item.QualityPresetId != QualityPreset.Original.Id &&
        AcceptsOptions(media, item.SourceUrl, subtitles, item.SponsorBlockOptions, legacy);

    private static bool Transient(Exception error) => error is TimeoutException or
        HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.InternalServerError or
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } or
        HttpRequestException { StatusCode: null, HttpRequestError: HttpRequestError.ConnectionError or
            HttpRequestError.ResponseEnded or HttpRequestError.Unknown };

    private static async Task<T> RetryAsync<T>(Func<Task<T>> run, int retries, CancellationToken token)
    {
        if (retries is < 0 or > 20) throw new ArgumentOutOfRangeException(nameof(retries));
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return await run().ConfigureAwait(false); }
            catch (Exception error) when (attempt < retries && !token.IsCancellationRequested && Transient(error))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 << Math.Min(attempt, 4)), token).ConfigureAwait(false);
            }
        }
    }

    private static void CheckStatus(HttpResponseMessage response)
    {
        // Never shorten a server's requested delay or retry a rate limit.
        if (!response.IsSuccessStatusCode && response.Headers.Contains("Retry-After") &&
            response.StatusCode != HttpStatusCode.TooManyRequests)
            throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
        response.EnsureSuccessStatusCode();
    }
}
