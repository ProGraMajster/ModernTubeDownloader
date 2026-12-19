using System.Globalization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

public sealed partial class FfmpegService
{
    internal async Task RequireSponsorToolsAsync(CancellationToken token)
    {
        try
        {
            await using var tools = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
            if (!File.Exists(tools.ExecutablePath) || !File.Exists(tools.FfprobePath))
                throw new InvalidDataException("PostOptions.FfmpegFailed");
        }
        catch (InvalidOperationException) { throw new InvalidDataException("PostOptions.FfmpegFailed"); }
    }

    internal async Task<double> VerifySponsorMediaAsync(string path, double? expected, List<ChapterInfo>? chapters, CancellationToken token)
    {
        await using var lease = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        var probe = await AdvancedProbeAsync(lease, path, token).ConfigureAwait(false);
        var streams = probe.GetProperty("streams").EnumerateArray().Where(s => Text(s, "codec_type") != "data").ToArray();
        var format = probe.GetProperty("format");
        if (streams.Length != 2 || !streams.Any(s => Text(s, "codec_name") == "h264" && !IsAttachedPicture(s)) ||
            !streams.Any(s => Text(s, "codec_name") == "aac") || Text(format, "format_name")?.Contains("mp4") != true ||
            Time(format, "duration") is not (> 0 and <= 7200) ||
            expected is not (> 0 and <= 7200)) throw new InvalidDataException("SponsorServer.Scope");
        var duration = Time(format, "duration")!.Value;
        var actual = ReadChapters(probe);
        if (Math.Abs(expected.Value - duration) > (chapters is null ? 1 : .15) ||
            streams.Any(s => Time(s, "duration") is not { } length || !double.IsFinite(length) || Math.Abs(length - duration) > .15) ||
            actual.Length != (chapters?.Count ?? 0) || chapters is not null && actual.Zip(chapters).Any(pair =>
                pair.First.Title != pair.Second.Title ||
                Math.Abs((pair.First.StartTime ?? -1) - pair.Second.StartTime!.Value) > .002 ||
                Math.Abs((pair.First.EndTime ?? -1) - pair.Second.EndTime!.Value) > .002))
            throw new InvalidDataException("SponsorServer.Source");
        return duration;
    }

    internal async Task<string> ApplySponsorAsync(string source, string workspace, DownloadQueueItem item,
        double duration, SponsorInterval[] segments, CancellationToken token)
    {
        var grant = item.LocalSponsor!;
        List<ChapterInfo> chapters = [];
        string result;
        if (grant.Mode == SponsorBlockMode.Remove)
        {
            var ranges = string.Join(';', segments.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Start:0.######}-{s.End:0.######}")));
            result = await RemoveIntervalsAsync(source, workspace, new(RemoveChapters: ranges, ForceKeyframes: true), token).ConfigureAwait(false);
            duration -= segments.Sum(s => s.End - s.Start);
        }
        else
        {
            double cursor = 0;
            foreach (var segment in segments)
            {
                if (segment.Start > cursor) chapters.Add(new() { StartTime = cursor, EndTime = segment.Start, Title = "Video" });
                var category = segment.Category;
                var title = (grant.Title ?? "[SponsorBlock] %(name)s").Replace("%(category)s", category, StringComparison.Ordinal)
                    .Replace("%(name)s", char.ToUpperInvariant(category[0]) + category[1..], StringComparison.Ordinal);
                chapters.Add(new() { StartTime = segment.Start, EndTime = segment.End, Title = title });
                cursor = segment.End;
            }
            if (duration > cursor) chapters.Add(new() { StartTime = cursor, EndTime = duration, Title = "Video" });
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.SponsorChaptersStarted);
            result = await ApplyAdvancedAsync(source, workspace, new() { Chapters = chapters }, item,
                new(EmbedChapters: true), token).ConfigureAwait(false);
        }
        await VerifySponsorMediaAsync(result, duration, chapters, token).ConfigureAwait(false);
        return result;
    }
}
