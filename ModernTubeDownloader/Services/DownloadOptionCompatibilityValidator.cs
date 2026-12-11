using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public static class DownloadOptionCompatibilityValidator
{
    public static DownloadOptionIssue Check(MediaTimeRange? range, SubtitleOptions? subtitles,
        SponsorBlockOptions? sponsorBlock, PreferredVideoContainer container)
        => DownloadOptionRules.Check(range, subtitles, sponsorBlock, container);

    public static void EnsureSupported(MediaTimeRange? range, SubtitleOptions? subtitles,
        SponsorBlockOptions? sponsorBlock, PreferredVideoContainer container)
    {
        var issue = Check(range, subtitles, sponsorBlock, container);
        if (issue != DownloadOptionIssue.None) throw new DownloadOptionException(issue);
    }

    public static string MessageKey(DownloadOptionIssue issue) => issue switch
    {
        DownloadOptionIssue.RangeConflict => "Advanced.RangeConflict",
        DownloadOptionIssue.RemoveSubtitleConflict => "Advanced.RemoveSubtitleConflict",
        DownloadOptionIssue.MarkRequiresMkv => "Advanced.MarkRequiresMkv",
        _ => string.Empty
    };

    public static string WebRemoteCode(DownloadOptionIssue issue) => issue switch
    {
        DownloadOptionIssue.MarkRequiresMkv => "sponsorblock-mark-requires-mkv",
        _ => "incompatible-options"
    };

    public static string? WarningKey(SponsorBlockOptions? sponsorBlock) =>
        sponsorBlock?.Mode == SponsorBlockMode.Remove ? "SponsorBlock.RemoveExperimentalWarning" : null;
}
