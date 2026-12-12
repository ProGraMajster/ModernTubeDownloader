using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Models;

internal sealed record DownloadPresetOptions(
    string? Quality = null,
    PreferredVideoContainer? Container = null,
    SubtitleOptions? Subtitles = null,
    SponsorBlockOptions? SponsorBlock = null,
    bool? StoreMetadata = null,
    bool? WriteSidecar = null,
    bool? UsePublishDate = null,
    bool? IncludeThumbnail = null,
    string? Directory = null);

internal sealed record DownloadPreset(Guid Id, string Name, int SchemaVersion, DownloadPresetOptions Options);

internal sealed record EffectiveDownloadPreset(string Name, QualityPreset Quality, PreferredVideoContainer Container,
    SubtitleOptions Subtitles, SponsorBlockOptions SponsorBlock, string Directory, DownloadOutputOptions Output)
{
    public YtDlpConfigurationLevel SubtitleLevel { get; init; } = YtDlpConfigurationLevel.Preset;

    internal void ApplyOutput(DownloadQueueItem item)
    {
        item.OutputDirectory = Directory;
        item.OutputOptions = Output;
        if (!Output.IncludeThumbnail) item.ThumbnailUrl = null;
    }
}
