using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public enum DownloadOptionIssue { None, RangeConflict, RemoveSubtitleConflict, MarkRequiresMkv }

public sealed class DownloadOptionException(DownloadOptionIssue issue) : NotSupportedException(issue.ToString())
{
    public DownloadOptionIssue Issue { get; } = issue;
}

public static class DownloadOptionRules
{
    public static DownloadOptionIssue Check(MediaTimeRange? range, SubtitleOptions? subtitles,
        SponsorBlockOptions? sponsorBlock, PreferredVideoContainer container)
    {
        if (range?.Mode == MediaRangeMode.Custom &&
            (subtitles?.Enabled == true || sponsorBlock?.Mode != SponsorBlockMode.Off && sponsorBlock is not null))
            return DownloadOptionIssue.RangeConflict;
        if (subtitles?.Enabled == true && sponsorBlock?.Mode == SponsorBlockMode.Remove)
            return DownloadOptionIssue.RemoveSubtitleConflict;
        // Only explicit MKV Mark has been verified with a correct chapter timeline.
        if (sponsorBlock?.Mode == SponsorBlockMode.Mark && container != PreferredVideoContainer.Mkv)
            return DownloadOptionIssue.MarkRequiresMkv;
        return DownloadOptionIssue.None;
    }
}
