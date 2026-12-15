using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public enum MediaAvailabilityKind { Ready, ActiveLive, Upcoming, Processing, Private, Unavailable, MetadataOnly, Incomplete }

public sealed class MediaAvailabilityException(MediaAvailabilityKind kind) : InvalidOperationException($"Media is not downloadable: {kind}.")
{
    public MediaAvailabilityKind Kind { get; } = kind;
}

public static class MediaAvailabilityPolicy
{
    public static MediaAvailabilityKind Classify(VideoMetadata metadata)
    {
        var availability = metadata.Availability?.Trim().ToLowerInvariant();
        if (availability is "private" or "needs_auth" ||
            availability is "premium_only" or "subscriber_only" &&
            metadata.Formats.Count == 0 && string.IsNullOrWhiteSpace(metadata.MediaUrl))
            return MediaAvailabilityKind.Private;
        if (availability == "unavailable")
            return MediaAvailabilityKind.Unavailable;

        // yt-dlp's explicit status wins over legacy flags: was_live is a replay, not a live stream.
        var state = metadata.LiveStatus?.ToLowerInvariant() switch
        {
            "is_live" => MediaAvailabilityKind.ActiveLive,
            "is_upcoming" => MediaAvailabilityKind.Upcoming,
            "post_live" => MediaAvailabilityKind.Processing,
            "was_live" or "not_live" => MediaAvailabilityKind.Ready,
            _ => metadata.IsLive == true ? MediaAvailabilityKind.ActiveLive : MediaAvailabilityKind.Ready
        };
        return state == MediaAvailabilityKind.Ready && metadata.MetadataOnly ? MediaAvailabilityKind.MetadataOnly : state;
    }

    public static void EnsureDownloadable(VideoMetadata metadata)
    {
        var kind = Classify(metadata);
        if (kind != MediaAvailabilityKind.Ready)
            throw new MediaAvailabilityException(kind);
    }
}
