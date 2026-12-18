using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;

namespace ModernTubeDownloader.Views;

internal static class PresetPresentation
{
    internal static string Forecast(YtDlpMediaIntent intent, LocalizationService text)
    {
        var format = intent.Audio switch
        {
            YtDlpAudioFormat.Aac => "AAC · ADTS (.aac) / MP4 (.m4a)",
            YtDlpAudioFormat.M4a => "AAC · MP4 (.m4a)",
            _ => (intent.Remux ?? intent.Recode) switch
            {
                YtDlpMediaContainer.Mp4 => "MP4",
                YtDlpMediaContainer.Mkv => "MKV",
                _ => null
            }
        };
        if (format is null) return "";
        var preference = intent.SortProgram?.Contains(YtDlpBuiltInPresets.Mp4Sort, StringComparison.Ordinal) == true
            ? " · " + text["MediaOptions.CodecPreference"] : "";
        return $"{text["MediaOptions.Expected"]} · {format}{preference}";
    }

    internal static string Describe(YtDlpPresetPlan plan, LocalizationService text)
    {
        var lines = new List<string> { $"yt-dlp {plan.Release.Version} · SHA-256 {plan.Release.Sha256}" };
        foreach (var field in plan.Changes)
        {
            var phase = text[field.Analysis ? "Expert.PresetAnalysis" : "Expert.PresetSave"];
            var status = !plan.Effective(field) ? text["Expert.PresetReplaced"] : phase;
            lines.Add($"#{field.Order} {field.Origin} {field.Preset} · {status} · {field.Option} {field.Value}");
        }
        return string.Join('\n', lines);
    }

    internal static string Compare(YtDlpMediaIntent? before, YtDlpMediaIntent after, LocalizationService text)
    {
        var old = before ?? YtDlpMediaIntent.Default;
        var lines = new List<string>();
        var a = old.Workflow?.Network;
        var b = after.Workflow?.Network;
        Change("MediaOptions.Mode", old.Mode, after.Mode);
        Change("--format", old.Format, after.Format);
        Change("--format-sort", old.SortProgram, after.SortProgram);
        Change("--merge-output-format", old.Merge, after.Merge);
        Change("--remux-video", old.Remux, after.Remux);
        Change("--audio-format", old.Audio, after.Audio);
        Change("--sleep-requests", a?.SleepRequests, b?.SleepRequests);
        Change("--sleep-interval", a?.SleepDownload, b?.SleepDownload);
        Change("--max-sleep-interval", a?.MaxSleepDownload, b?.MaxSleepDownload);
        Change("--sleep-subtitles", a?.SleepSubtitles, b?.SleepSubtitles);
        if (lines.Count == 0) lines.Add(text["Advanced.NoChanges"]);
        if (Forecast(after, text) is { Length: > 0 } forecast) lines.Insert(0, forecast);
        return string.Join('\n', lines);

        void Change(string key, object? from, object? to)
        {
            if (!Equals(from, to))
                lines.Add($"{(key.StartsWith('-') ? key : text[key])}  {from ?? "—"} → {to ?? "—"}");
        }
    }
}
