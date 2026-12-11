using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal static class DownloadPreparation
{
    internal static DownloadQueueItem PrepareVideo(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, MediaTimeRange? range = null, SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null)
    {
        var formats = FormatSelector.Select(metadata, quality, container);
        if (range?.Validate(metadata.DurationSeconds) is { } rangeError)
            throw new ArgumentException(rangeError, nameof(range));
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        var item = DownloadQueueItem.FromMetadata(metadata, quality, formats, container, range, subtitles, sponsorBlock);
        preset?.ApplyOutput(item);
        return item;
    }

    internal static IReadOnlyList<DownloadQueueItem> PreparePlaylist(PlaylistSelection selection,
        QualityPreset quality, PreferredVideoContainer container, MediaTimeRange? range = null,
        SubtitleOptions? subtitles = null, SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null)
    {
        var items = selection.CreateQueueItems(quality, container, range, subtitles, sponsorBlock);
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (preset is not null)
            foreach (var item in items) preset.ApplyOutput(item);
        return items;
    }
}
