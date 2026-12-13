using ModernTubeDownloader.Models;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

internal static class DownloadPreparation
{
    internal static DownloadQueueItem PrepareVideo(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, MediaTimeRange? range = null, SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null, YtDlpMediaIntent? media = null, bool hasExplicitMedia = false)
    {
        var effectiveMedia = YtDlpMediaPolicy.Freeze(hasExplicitMedia ? media : preset?.Media);
        var formats = SelectFormats(metadata, quality, container, effectiveMedia);
        if (range?.Validate(metadata.DurationSeconds) is { } rangeError)
            throw new ArgumentException(rangeError, nameof(range));
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        var item = DownloadQueueItem.FromMetadata(metadata, quality, formats, container, range, subtitles, sponsorBlock);
        item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
            (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
        preset?.ApplyOutput(item);
        if (hasExplicitMedia) item.MediaIntent = effectiveMedia;
        if (hasExplicitMedia) item.MediaProvenance = YtDlpConfigurationLevel.Job;
        return item;
    }

    internal static IReadOnlyList<DownloadQueueItem> PreparePlaylist(PlaylistSelection selection,
        QualityPreset quality, PreferredVideoContainer container, MediaTimeRange? range = null,
        SubtitleOptions? subtitles = null, SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null, YtDlpMediaIntent? media = null, bool hasExplicitMedia = false)
    {
        var items = selection.CreateQueueItems(quality, container, range, subtitles, sponsorBlock);
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        var effectiveMedia = YtDlpMediaPolicy.Freeze(hasExplicitMedia ? media : preset?.Media);
        foreach (var item in items)
        {
            item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
                (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
            preset?.ApplyOutput(item);
            if (hasExplicitMedia)
            {
                item.MediaIntent = effectiveMedia;
                item.MediaProvenance = YtDlpConfigurationLevel.Job;
            }
        }
        return items;
    }

    internal static FormatSelection SelectFormats(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, YtDlpMediaIntent? media) => media is { Mode: not YtDlpFormatMode.Mtd }
        ? new FormatSelection(null, null, "", null, false, false) : FormatSelector.Select(metadata, quality, container);
}
