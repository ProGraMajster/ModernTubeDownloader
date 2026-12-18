using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;

namespace ModernTubeDownloader.Views;

internal static class PresetPresentation
{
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
        return lines.Count == 0 ? text["Advanced.NoChanges"] : string.Join('\n', lines);

        void Change(string key, object? from, object? to)
        {
            if (!Equals(from, to))
                lines.Add($"{(key.StartsWith('-') ? key : text[key])}  {from ?? "—"} → {to ?? "—"}");
        }
    }
}
