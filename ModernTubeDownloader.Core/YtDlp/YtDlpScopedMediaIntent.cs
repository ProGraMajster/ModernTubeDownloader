namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpFixup { Warn, DetectOrWarn, Never }

public sealed record YtDlpScopedMediaIntent(YtDlpFixup? Fixup = null, bool? DynamicDash = null, bool? SplitHls = null)
{
    public static YtDlpScopedMediaIntent? Freeze(YtDlpScopedMediaIntent? intent)
    {
        if (intent?.Fixup is { } fixup && !Enum.IsDefined(fixup))
            throw new ArgumentException("MediaOptions.InvalidChoice");
        return intent == new YtDlpScopedMediaIntent() ? null : intent;
    }

    public static bool OwnsOption(string name) => name is "--fixup" or "--allow-dynamic-mpd" or "--ignore-dynamic-mpd" or
        "--hls-split-discontinuity" or "--no-hls-split-discontinuity";
}
