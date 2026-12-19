using System.Globalization;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed partial class FfmpegService
{
    internal async Task<string> RemoveIntervalsAsync(string source, string workspace, YtDlpPostprocessIntent post,
        CancellationToken token)
    {
        var ranges = YtDlpPostprocessPolicy.RemovalIntervals(post.RemoveChapters);
        if (ranges.Length == 0) return source;
        if (!Path.GetExtension(source).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("PostOptions.ContainerUnsupported");
        await using var lease = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        var probe = await AdvancedProbeAsync(lease, source, token).ConfigureAwait(false);
        var streams = probe.GetProperty("streams").EnumerateArray().ToArray();
        if (streams.Count(stream => Text(stream, "codec_type") == "video" && !IsAttachedPicture(stream)) != 1 ||
            streams.Count(stream => Text(stream, "codec_type") == "audio") > 1 ||
            streams.Any(stream => Text(stream, "codec_type") == "subtitle" || IsAttachedPicture(stream)) ||
            Time(probe.GetProperty("format"), "duration") is not { } duration || !double.IsFinite(duration) || duration is <= 0 or > 7200)
            throw new InvalidDataException("PostOptions.ContainerUnsupported");
        var remain = new List<(double Start, double End)>();
        var cursor = 0d;
        foreach (var (start, end) in ranges.OrderBy(range => range.Start))
        {
            if ((double)start >= duration || (double)end > duration) throw new InvalidDataException("PostOptions.InvalidChapters");
            if ((double)start > cursor) remain.Add((cursor, (double)start));
            cursor = Math.Max(cursor, (double)end);
        }
        if (duration > cursor) remain.Add((cursor, duration));
        var retainedDuration = remain.Sum(segment => segment.End - segment.Start);
        if (retainedDuration is < 0.1 || retainedDuration >= duration) throw new InvalidDataException("PostOptions.InvalidChapters");
        var audio = streams.Any(stream => Text(stream, "codec_type") == "audio");
        var filters = new StringBuilder();
        var inputs = new StringBuilder();
        for (var index = 0; index < remain.Count; index++)
        {
            var (start, end) = remain[index];
            filters.Append(CultureInfo.InvariantCulture, $"[0:V:0]trim=start={start:0.######}:end={end:0.######},setpts=PTS-STARTPTS[v{index}];");
            inputs.Append(CultureInfo.InvariantCulture, $"[v{index}]");
            if (audio)
            {
                filters.Append(CultureInfo.InvariantCulture, $"[0:a:0]atrim=start={start:0.######}:end={end:0.######},asetpts=PTS-STARTPTS[a{index}];");
                inputs.Append(CultureInfo.InvariantCulture, $"[a{index}]");
            }
        }
        filters.Append(CultureInfo.InvariantCulture, $"{inputs}concat=n={remain.Count}:v=1:a={(audio ? 1 : 0)}[v]");
        if (audio) filters.Append("[a]");
        var output = Path.Combine(workspace, "removed-" + Guid.NewGuid().ToString("N") + ".mp4");
        var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file",
            "-format_whitelist", AllowedDemuxers, "-i", source, "-filter_complex", filters.ToString(), "-map", "[v]" };
        if (audio) args.AddRange(["-map", "[a]", "-c:a", "aac"]);
        args.AddRange(["-map_chapters", "-1", "-map_metadata", "-1", "-c:v", "libx264", "-preset", "veryfast"]);
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.IntervalEncodingStarted);
        await ExecuteAdvancedAsync(lease, args, output, token).ConfigureAwait(false);
        var verified = await AdvancedProbeAsync(lease, output, token).ConfigureAwait(false);
        var actual = Time(verified.GetProperty("format"), "duration");
        var outputStreams = verified.GetProperty("streams").EnumerateArray();
        if (actual is not { } measured || !double.IsFinite(measured) || measured >= duration ||
            Math.Abs(retainedDuration - measured) > 0.40 || !outputStreams.Any(stream => Text(stream, "codec_type") == "video") ||
            outputStreams.Any(stream => Text(stream, "codec_type") == "audio") != audio)
            throw new InvalidDataException("PostOptions.RemovalUnverified");
        return output;
    }

    internal async Task<string> ApplyAdvancedAsync(string source, string workspace, VideoMetadata? metadata,
        DownloadQueueItem item, YtDlpPostprocessIntent post, CancellationToken token)
    {
        if (post is not ({ EmbedMetadata: true } or { EmbedCover: true } or { EmbedChapters: true })) return source;
        var extension = Path.GetExtension(source).ToLowerInvariant();
        if (extension is not (".mp4" or ".m4a" or ".mp3" or ".mkv" or ".mov") ||
            post.EmbedCover == true && extension is not (".mp4" or ".m4a" or ".mp3"))
            throw new InvalidDataException("PostOptions.ContainerUnsupported");
        var output = Path.Combine(workspace, "postprocessed-" + Guid.NewGuid().ToString("N") + extension);
        await using var lease = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file",
            "-format_whitelist", AllowedDemuxers, "-i", source };
        var sourceInfo = await AdvancedProbeAsync(lease, source, token).ConfigureAwait(false);
        var next = 1;
        int? coverIndex = null;
        if (post.EmbedCover == true)
        {
            var image = Path.Combine(workspace, "managed", "source.jpg");
            if (OrganizerPathSafety.CheckAncestors(image) is not { } attributes || (attributes & FileAttributes.Directory) != 0 ||
                new FileInfo(image).Length is <= 0 or > 16_777_216)
                throw new InvalidDataException("PostOptions.CoverMissing");
            using (var input = File.OpenRead(image))
            using (var cover = SkiaSharp.SKCodec.Create(input))
                if (cover is null || cover.EncodedFormat != SkiaSharp.SKEncodedImageFormat.Jpeg ||
                    (long)cover.Info.Width * cover.Info.Height is <= 0 or > 16_000_000)
                    throw new InvalidDataException("PostOptions.CoverMissing");
            args.AddRange(["-protocol_whitelist", "file", "-f", "image2", "-pattern_type", "none", "-i", image]);
            coverIndex = next++;
        }
        int? chapterIndex = null;
        ChapterInfo[] chapters = [];
        if (post.EmbedChapters == true)
        {
            chapters = ChapterList(metadata, sourceInfo);
            if (chapters.Length == 0) throw new InvalidDataException("PostOptions.InvalidChapters");
            var chapterFile = Path.Combine(workspace, "chapters-" + Guid.NewGuid().ToString("N") + ".ffmeta");
            var content = new StringBuilder(";FFMETADATA1\n");
            foreach (var chapter in chapters)
            {
                var name = DownloadOutputArtifacts.PublicText(chapter.Title) ?? "Chapter";
                name = new string(name.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                foreach (var tokenToEscape in new[] { "\\", "=", ";", "#" }) name = name.Replace(tokenToEscape, "\\" + tokenToEscape, StringComparison.Ordinal);
                content.Append(CultureInfo.InvariantCulture, $"[CHAPTER]\nTIMEBASE=1/1000\nSTART={chapter.StartTime!.Value * 1000:0}\nEND={chapter.EndTime!.Value * 1000:0}\ntitle={name}\n");
            }
            await File.WriteAllTextAsync(chapterFile, content.ToString(), token).ConfigureAwait(false);
            args.AddRange(["-f", "ffmetadata", "-i", chapterFile]);
            chapterIndex = next;
        }
        args.AddRange(["-map", "0"]);
        if (chapterIndex is not null)
        {
            // Replace the existing QuickTime chapter track, while leaving unrelated data tracks alone.
            foreach (var track in sourceInfo.GetProperty("streams").EnumerateArray().Where(stream =>
                Text(stream, "codec_type") == "data" && Text(stream, "codec_tag_string") == "text" &&
                stream.TryGetProperty("tags", out var tags) && Text(tags, "handler_name") == "SubtitleHandler"))
                args.AddRange(["-map", FormattableString.Invariant($"-0:{track.GetProperty("index").GetInt32()}")]);
        }
        if (coverIndex is { } imageIndex)
        {
            var videoCount = sourceInfo.GetProperty("streams").EnumerateArray().Count(stream => Text(stream, "codec_type") == "video");
            if (sourceInfo.GetProperty("streams").EnumerateArray().Any(IsAttachedPicture))
                throw new InvalidDataException("PostOptions.CoverConflict");
            args.AddRange(["-map", $"{imageIndex}:v:0", $"-disposition:v:{videoCount}", "attached_pic"]);
        }
        args.AddRange(["-c", "copy"]);
        if (chapterIndex is { } chapterInput) args.AddRange(["-map_chapters", chapterInput.ToString(CultureInfo.InvariantCulture)]);
        string? title = null;
        if (post.EmbedMetadata == true)
        {
            args.AddRange(["-map_metadata", "-1"]);
            var fields = new Dictionary<string, string?>(DownloadOutputArtifacts.Fields(metadata, item))
            { ["description"] = DownloadOutputArtifacts.PublicText(metadata?.Description), ["language"] = metadata?.Language };
            foreach (var (name, value) in YtDlpPostprocessPolicy.ApplyTags(post, fields))
            {
                if (DownloadOutputArtifacts.PublicText(value) is not { } safe) continue;
                safe = new string(safe.Take(1024).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                args.AddRange(["-metadata", $"{name}={safe}"]);
                if (name == "title") title = safe;
            }
        }
        await ExecuteAdvancedAsync(lease, args, output, token).ConfigureAwait(false);
        var verified = await AdvancedProbeAsync(lease, output, token).ConfigureAwait(false);
        if (coverIndex is not null && !verified.GetProperty("streams").EnumerateArray().Any(IsAttachedPicture) ||
            title is not null && (!verified.GetProperty("format").TryGetProperty("tags", out var tags) ||
                !tags.EnumerateObject().Any(tag => tag.Name.Equals("title", StringComparison.OrdinalIgnoreCase) && tag.Value.GetString() == title)) ||
            chapterIndex is not null && ReadChapters(verified).Length != chapters.Length)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        return output;
    }

    internal async Task<IReadOnlyList<ArtifactInput>> SplitChaptersAsync(string source, string workspace,
        VideoMetadata? metadata, YtDlpPostprocessIntent post, CancellationToken token)
    {
        if (post.SplitChapters != true) return [];
        await using var lease = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        var probe = await AdvancedProbeAsync(lease, source, token).ConfigureAwait(false);
        var streams = probe.GetProperty("streams").EnumerateArray().ToArray();
        if (streams.Count(stream => Text(stream, "codec_type") == "video" && !IsAttachedPicture(stream)) != 1 ||
            streams.Count(stream => Text(stream, "codec_type") == "audio") > 1 ||
            streams.Any(stream => Text(stream, "codec_type") == "subtitle"))
            throw new InvalidDataException("PostOptions.ContainerUnsupported");
        var chapters = ChapterList(metadata, probe);
        var selected = YtDlpPostprocessPolicy.SelectChapters(post.ChapterSelection);
        if (selected.Length == 0) selected = Enumerable.Range(1, chapters.Length).ToArray();
        if (selected.Length is 0 or > 16 || selected[^1] > chapters.Length ||
            selected.Sum(index => chapters[index - 1].EndTime!.Value - chapters[index - 1].StartTime!.Value) > 7200)
            throw new InvalidDataException("PostOptions.InvalidChapters");
        var outputs = new List<ArtifactInput>();
        foreach (var index in selected)
        {
            var chapter = chapters[index - 1];
            var duration = chapter.EndTime!.Value - chapter.StartTime!.Value;
            var output = Path.Combine(workspace, $"clip-{index:D2}-{Guid.NewGuid():N}.mp4");
            var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file", "-format_whitelist",
                AllowedDemuxers, "-i", source, "-ss", chapter.StartTime!.Value.ToString("0.######", CultureInfo.InvariantCulture),
                "-t", duration.ToString("0.######", CultureInfo.InvariantCulture), "-map", "0:V:0", "-map", "0:a:0?",
                "-map_chapters", "-1", "-map_metadata", "-1", "-c:v", "libx264", "-preset", "veryfast", "-c:a", "aac",
                "-metadata", "title=" + (DownloadOutputArtifacts.PublicText(chapter.Title) ?? $"Chapter {index}") };
            await ExecuteAdvancedAsync(lease, args, output, token).ConfigureAwait(false);
            var verified = await AdvancedProbeAsync(lease, output, token).ConfigureAwait(false);
            var format = verified.GetProperty("format");
            if (!verified.GetProperty("streams").EnumerateArray().Any(stream => Text(stream, "codec_type") == "video") ||
                !double.TryParse(Text(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var actual) ||
                !double.IsFinite(actual) || Math.Abs(actual - duration) > 0.35)
                throw new InvalidDataException("OutputOptions.InvalidArtifact");
            outputs.Add(new(DownloadArtifactKind.Chapter, "mp4", output, true, $"chapter-{index:D2}"));
        }
        return outputs;
    }

    internal async Task<string> PreserveSelectedLanguagesAsync(string path, string workspace, string?[] languages, CancellationToken token)
    {
        var output = Path.Combine(workspace, "stream-languages.mkv");
        var args = new List<string> { "-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file",
            "-format_whitelist", "matroska", "-max_streams", "64", "-i", path, "-map", "0", "-c", "copy" };
        for (var index = 0; index < languages.Length; index++)
            if (languages[index] is { } language) args.AddRange([$"-metadata:s:a:{index}", "language=" + language]);
        await using var lease = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        await ExecuteAdvancedAsync(lease, args, output, token).ConfigureAwait(false);
        var probe = await AdvancedProbeAsync(lease, output, token).ConfigureAwait(false);
        var audio = probe.GetProperty("streams").EnumerateArray().Where(stream => Text(stream, "codec_type") == "audio").ToArray();
        if (audio.Length != languages.Length || languages.Where((language, index) => language is not null &&
                (!audio[index].TryGetProperty("tags", out var tags) || Text(tags, "language") != language)).Any())
            throw new InvalidDataException("MediaOptions.StreamTopology");
        return output;
    }

    private async Task ExecuteAdvancedAsync(ToolUsageLease lease, List<string> args, string output, CancellationToken token)
    {
        args.Add(output);
        var result = await processRunner.RunAsync(new ProcessRunRequest(lease.ExecutablePath, args), token).ConfigureAwait(false);
        if (!result.IsSuccess) throw new InvalidDataException("PostOptions.FfmpegFailed", new ExternalProcessException("FFmpeg", result));
        if (!File.Exists(output) || new FileInfo(output).Length == 0) throw new InvalidDataException("OutputOptions.InvalidArtifact");
    }

    private async Task<JsonElement> AdvancedProbeAsync(ToolUsageLease lease, string path, CancellationToken token)
    {
        if (lease.FfprobePath is null || OrganizerPathSafety.CheckAncestors(path) is null)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var result = await processRunner.RunAsync(new ProcessRunRequest(lease.FfprobePath, ["-v", "error", "-protocol_whitelist", "file",
            "-format_whitelist", AllowedDemuxers, "-max_streams", "64", "-show_streams", "-show_chapters", "-show_format", "-of", "json", path])
            { CaptureCharactersPerStream = 131_072 }, limit.Token).ConfigureAwait(false);
        if (!result.IsSuccess || result.OutputTruncated) throw new InvalidDataException("OutputOptions.InvalidArtifact");
        using var json = JsonDocument.Parse(result.StandardOutputText);
        return json.RootElement.Clone();
    }

    private static bool IsAttachedPicture(JsonElement stream) => stream.TryGetProperty("disposition", out var disposition) &&
        disposition.TryGetProperty("attached_pic", out var picture) && picture.TryGetInt32(out var value) && value == 1;

    private static ChapterInfo[] ChapterList(VideoMetadata? metadata, JsonElement probe)
    {
        var source = metadata is { Chapters.Count: > 0 } ? metadata.Chapters.ToArray() : ReadChapters(probe);
        if (source.Length > 64 || source.Any(chapter => chapter.StartTime is not { } start || chapter.EndTime is not { } end ||
            !double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start || end > 86_400) ||
            source.Zip(source.Skip(1), (left, right) => left.EndTime > right.StartTime).Any(overlap => overlap))
            throw new InvalidDataException("PostOptions.InvalidChapters");
        return source;
    }

    private static ChapterInfo[] ReadChapters(JsonElement probe) => probe.TryGetProperty("chapters", out var list) ?
        list.EnumerateArray().Select(chapter => new ChapterInfo
        {
            StartTime = Time(chapter, "start_time"), EndTime = Time(chapter, "end_time"),
            Title = chapter.TryGetProperty("tags", out var tags) ? Text(tags, "title") : null
        }).ToArray() : [];

    private static double? Time(JsonElement element, string key) =>
        double.TryParse(Text(element, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ? time : null;
}
