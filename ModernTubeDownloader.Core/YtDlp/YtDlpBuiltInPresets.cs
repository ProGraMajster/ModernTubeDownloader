using System.Collections.Immutable;
using System.Globalization;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpPresetChange(string Option, string? Value, string Origin, string? Preset, int Order)
{
    public bool Analysis => Option is "--format" or "--format-sort" or "--sleep-requests";
    public bool Repeated => Option == "--format-sort";
}

public sealed record YtDlpPresetPlan(YtDlpReviewedRelease Release, ImmutableArray<YtDlpPresetChange> Changes)
{
    public bool Effective(YtDlpPresetChange change) => change.Repeated ||
        !Changes.Any(other => other.Order > change.Order && other.Option == change.Option);

    // Project the same approved effects to values the existing media/workflow snapshot can freeze.
    public YtDlpMediaIntent ForVideo(YtDlpMediaIntent? current)
    {
        var media = current ?? YtDlpMediaIntent.Default;
        foreach (var change in Changes.Where(Effective))
        {
            var value = change.Value;
            var workflow = media.Workflow ?? new();
            var network = workflow.Network ?? new();
            decimal Seconds() => decimal.Parse(value!, CultureInfo.InvariantCulture);
            YtDlpMediaIntent Pace(YtDlpNetworkIntent next) => media with { Workflow = workflow with { Network = next } };
            media = change.Option switch
            {
                "--format" => media with { Mode = YtDlpFormatMode.Native, Format = value },
                "--extract-audio" when Changes.Any(c => c.Option == "--audio-format") => media,
                "--audio-format" => media with { Audio = Enum.Parse<YtDlpAudioFormat>(value!, true) },
                "--merge-output-format" => media with { Merge = Enum.Parse<YtDlpMediaContainer>(value!, true) },
                "--remux-video" => media with { Remux = Enum.Parse<YtDlpMediaContainer>(value!, true) },
                "--format-sort" => media with { SortProgram = media.SortProgram is null ? value : media.SortProgram + ";" + value },
                "--sleep-requests" => Pace(network with { SleepRequests = Seconds() }),
                "--sleep-subtitles" => Pace(network with { SleepSubtitles = Seconds() }),
                "--sleep-interval" => Pace(network with { SleepDownload = Seconds() }),
                "--max-sleep-interval" => Pace(network with { MaxSleepDownload = Seconds() }),
                _ => throw new ArgumentException("Expert.Blocked")
            };
        }
        // Native's ordinary VOD selector with an available merger. Never discard an explicit ID.
        if (media.Mode == YtDlpFormatMode.Mtd && Changes.Any(c => c.Option == "--merge-output-format"))
            media = media with { Mode = YtDlpFormatMode.Native, Format = YtDlpBuiltInPresets.VideoSelector };
        return YtDlpMediaPolicy.Freeze(media)!;
    }
}

public static class YtDlpBuiltInPresets
{
    public const string VideoSelector = "bv*+ba/b";
    public const string Mp4Sort = "vcodec:h264,lang,quality,res,fps,hdr:12,acodec:aac";
    public static ImmutableArray<string> Names { get; } = ["mp3", "aac", "mp4", "mkv", "sleep"];

    // Reviewed options.py at 8e2116f5 and 86991dfe. A future trust profile does not opt into this table.
    public static YtDlpReviewedRelease Reviewed(string? version) =>
        version is "2026.12.06" or "2026.12.12" &&
        YtDlpReviewedReleases.Windows.SingleOrDefault(r => r.Version == version && !r.Withdrawn) is { } release
            ? release : throw new ArgumentException("Expert.RuntimeUnavailable");

    public static YtDlpPresetPlan Single(string? version, string name) =>
        new(Reviewed(version), Expand(name, "yt-dlp", 1));

    internal static ImmutableArray<YtDlpPresetChange> Expand(string name, string origin, int order)
    {
        YtDlpPresetChange Field(string option, string? value = null) => new(option, value, origin, name, order);
        return name switch
        {
            "mp3" => [Field("--format", "ba[acodec^=mp3]/ba/b"), Field("--extract-audio"), Field("--audio-format", "mp3")],
            "aac" => [Field("--format", "ba[acodec^=aac]/ba[acodec^=mp4a.40.]/ba/b"), Field("--extract-audio"), Field("--audio-format", "aac")],
            "mp4" => [Field("--merge-output-format", "mp4"), Field("--remux-video", "mp4"), Field("--format-sort", Mp4Sort)],
            "mkv" => [Field("--merge-output-format", "mkv"), Field("--remux-video", "mkv")],
            "sleep" => [Field("--sleep-subtitles", "5"), Field("--sleep-requests", "0.75"),
                Field("--sleep-interval", "10"), Field("--max-sleep-interval", "20")],
            _ => throw new ArgumentException("Expert.PresetName")
        };
    }
}
