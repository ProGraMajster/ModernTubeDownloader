using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Models;

public sealed record DownloadOutputOptions(bool StoreMetadata, bool WriteSidecar, bool UsePublishDate, bool IncludeThumbnail);

public sealed record DownloadPreferences(QualityPreset Quality, PreferredVideoContainer Container,
    SubtitleOptions Subtitles, SponsorBlockOptions SponsorBlock, DownloadOutputOptions Output);

public sealed record DownloadPreferenceOverrides(
    string? Quality = null,
    PreferredVideoContainer? Container = null,
    SubtitleOptions? Subtitles = null,
    SponsorBlockOptions? SponsorBlock = null,
    bool? StoreMetadata = null,
    bool? WriteSidecar = null,
    bool? UsePublishDate = null,
    bool? IncludeThumbnail = null);

public static class DownloadPreferenceResolver
{
    public static DownloadPreferences Resolve(DownloadPreferences defaults, DownloadPreferenceOverrides preset,
        DownloadPreferenceOverrides overrides, MediaTimeRange range)
    {
        var subtitles = (overrides.Subtitles ?? preset.Subtitles ?? defaults.Subtitles).Copy();
        var sponsorBlock = (overrides.SponsorBlock ?? preset.SponsorBlock ?? defaults.SponsorBlock).Copy();
        if (!subtitles.Enabled) subtitles = new();
        if (sponsorBlock.Mode == SponsorBlockMode.Off) sponsorBlock = new();
        subtitles.Validate();
        sponsorBlock.ToYtDlpCategories();

        var container = overrides.Container ?? preset.Container ?? defaults.Container;
        var issue = DownloadOptionRules.Check(range, subtitles, sponsorBlock, container);
        if (issue != DownloadOptionIssue.None) throw new DownloadOptionException(issue);

        return new(QualityPreset.Find(overrides.Quality ?? preset.Quality ?? defaults.Quality.Id), container,
            subtitles, sponsorBlock, new(
                overrides.StoreMetadata ?? preset.StoreMetadata ?? defaults.Output.StoreMetadata,
                overrides.WriteSidecar ?? preset.WriteSidecar ?? defaults.Output.WriteSidecar,
                overrides.UsePublishDate ?? preset.UsePublishDate ?? defaults.Output.UsePublishDate,
                overrides.IncludeThumbnail ?? preset.IncludeThumbnail ?? defaults.Output.IncludeThumbnail));
    }
}
