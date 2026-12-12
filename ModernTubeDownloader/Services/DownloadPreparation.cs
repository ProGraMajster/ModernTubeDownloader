using ModernTubeDownloader.Models;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

internal static class DownloadPreparation
{
    internal static DownloadQueueItem PrepareVideo(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, MediaTimeRange? range = null, SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null)
    {
        var formats = FormatSelector.Select(metadata, quality, container);
        if (range?.Validate(metadata.DurationSeconds) is { } rangeError)
            throw new ArgumentException(rangeError, nameof(range));
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        var item = DownloadQueueItem.FromMetadata(metadata, quality, formats, container, range, subtitles, sponsorBlock);
        item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
            (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
        preset?.ApplyOutput(item);
        return item;
    }

    internal static IReadOnlyList<DownloadQueueItem> PreparePlaylist(PlaylistSelection selection,
        QualityPreset quality, PreferredVideoContainer container, MediaTimeRange? range = null,
        SubtitleOptions? subtitles = null, SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null)
    {
        var items = selection.CreateQueueItems(quality, container, range, subtitles, sponsorBlock);
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        foreach (var item in items)
        {
            item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
                (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
            preset?.ApplyOutput(item);
        }
        return items;
    }
}
