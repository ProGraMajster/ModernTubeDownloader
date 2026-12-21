using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public static class DownloadOptionCompatibilityValidator
{
    // yt-dlp shares one request director between extraction, download and its native SponsorBlock processor.
    // Keep source preferences intact. An isolated server requires its own explicit approval.
    internal static void CheckNativeSponsor(SponsorBlockOptions? sponsor, Core.YtDlp.YtDlpMediaIntent? media, string? legacy)
    {
        if (sponsor is null or { Mode: SponsorBlockMode.Off }) return;
        if (media?.Workflow?.Network is { AcceptLanguage: not null } or { RequiresRouteReview: true } ||
            Utilities.CommandLineArgumentTokenizer.UsesSourceHeaders(legacy))
            throw new ArgumentException("Network.SponsorHeaders");
        if (sponsor.Mode == SponsorBlockMode.Mark &&
            (media?.Recode ?? media?.Remux ?? media?.Merge) is not (null or Core.YtDlp.YtDlpMediaContainer.Mkv))
            throw new ArgumentException("Advanced.MarkRequiresMkv");
    }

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
