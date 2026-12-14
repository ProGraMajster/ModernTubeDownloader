using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3ARealMedia")]
    public async Task RealStage3A_QueueUsesNativeSortingAndPublishesVerifiedMediaWithoutGlobalFfmpeg()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3A_EVIDENCE") is not { Length: > 0 } evidence) return;
        var ytDlp = Tool("MTD_STAGE3A_YTDLP");
        var ffmpeg = Tool("MTD_STAGE3A_FFMPEG");
        var ffprobe = Tool("MTD_STAGE3A_FFPROBE");
        var deno = Tool("MTD_STAGE3A_DENO");
        Assert.DoesNotContain((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator),
            path => File.Exists(Path.Combine(path, "ffmpeg.exe")));
        var logger = new NullAppLogger();
        var process = new AsyncProcessRunner(logger);
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = limit.Token;
        Directory.CreateDirectory(evidence);
        var mediaRoot = Path.Combine(root, "media-fixtures");
        Directory.CreateDirectory(mediaRoot);
        string FileIn(string name) => Path.Combine(mediaRoot, name);
        async Task<string> Run(string executable, params string[] args)
        {
            var result = await process.RunAsync(new(executable, args), token);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            return result.StandardOutputText;
        }

        foreach (var (name, size, fps, tone) in new[] { ("small", "96x64", 10, 440), ("large", "160x96", 15, 660) })
        {
            await Run(ffmpeg, "-v", "error", "-f", "lavfi", "-i", $"testsrc2=s={size}:r={fps}:d=1",
                "-f", "lavfi", "-i", $"sine=frequency={tone}:duration=1", "-c:v", "libx264", "-c:a", "aac", "-shortest", FileIn(name + ".mp4"));
            await Run(ffmpeg, "-v", "error", "-i", FileIn(name + ".mp4"), "-c", "copy", "-hls_time", "1",
                "-hls_list_size", "0", "-f", "hls", FileIn(name + ".m3u8"));
        }
        foreach (var (name, input, omit) in new[] { ("video", "large", "-an"), ("video-low", "small", "-an"), ("polish", "small", "-vn"), ("english", "large", "-vn") })
            await Run(ffmpeg, "-v", "error", "-i", FileIn(input + ".mp4"), omit, "-c", "copy", "-hls_time", "1",
                "-hls_list_size", "0", "-f", "hls", FileIn(name + ".m3u8"));
        await File.WriteAllTextAsync(FileIn("sort.m3u8"), """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=160000,RESOLUTION=96x64,FRAME-RATE=10,CODECS="avc1.64000A,mp4a.40.2"
            small.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=330000,RESOLUTION=160x96,FRAME-RATE=15,CODECS="avc1.64000A,mp4a.40.2"
            large.m3u8
            """ + "\n", token);
        await File.WriteAllTextAsync(FileIn("separate.m3u8"), """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="sound",NAME="Polish",LANGUAGE="pl",DEFAULT=NO,AUTOSELECT=YES,URI="polish.m3u8"
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="sound",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="english.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=330000,RESOLUTION=160x96,FRAME-RATE=15,CODECS="avc1.64000A,mp4a.40.2",AUDIO="sound"
            video.m3u8
            """ + "\n", token);
        await File.WriteAllTextAsync(FileIn("tracks.m3u8"), """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="sound",NAME="Polish",LANGUAGE="pl",DEFAULT=NO,AUTOSELECT=YES,URI="polish.m3u8"
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="sound",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="english.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=160000,RESOLUTION=96x64,FRAME-RATE=10,CODECS="avc1.64000A,mp4a.40.2",AUDIO="sound"
            video-low.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=330000,RESOLUTION=160x96,FRAME-RATE=15,CODECS="avc1.64000A,mp4a.40.2",AUDIO="sound"
            video.m3u8
            """ + "\n", token);
        await File.WriteAllTextAsync(FileIn("captions.vtt"), "WEBVTT\n\n00:00:00.000 --> 00:00:00.800\nStage 3A subtitle.\n", token);
        await Run(ffmpeg, "-v", "error", "-i", FileIn("small.mp4"), "-frames:v", "1", FileIn("poster.jpg"));
        await File.WriteAllTextAsync(FileIn("chapters.ffmeta"), """
            ;FFMETADATA1
            [CHAPTER]
            TIMEBASE=1/1000
            START=0
            END=1500
            title=First part
            [CHAPTER]
            TIMEBASE=1/1000
            START=1500
            END=3100
            title=Second part
            """ + "\n", token);
        await Run(ffmpeg, "-v", "error", "-stream_loop", "3", "-i", FileIn("large.mp4"), "-f", "ffmetadata", "-i", FileIn("chapters.ffmeta"),
            "-map", "0:v", "-map", "0:a", "-map_chapters", "1", "-c", "copy", FileIn("chapters.mp4"));

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        foreach (var file in Directory.EnumerateFiles(mediaRoot))
        {
            var type = Path.GetExtension(file) switch
            {
                ".m3u8" => "application/vnd.apple.mpegurl", ".ts" => "video/mp2t", ".vtt" => "text/vtt",
                ".jpg" => "image/jpeg", _ => "video/mp4"
            };
            server.MapGet("/" + Path.GetFileName(file), () => Results.File(file, type, enableRangeProcessing: true));
        }
        server.MapGet("/fixture.html", () => Results.Content(
            """<title>Stage 3A</title><video src="sort.m3u8"><track kind="subtitles" src="captions.vtt" srclang="en"></video>""", "text/html"));
        server.MapGet("/output.html", (HttpContext http) => Results.Content($$"""
            <title>Filed media</title><meta property="og:description" content="Public description https://example.invalid/?token=CANARY">
            <meta property="og:image" content="http://{{http.Request.Host}}/poster.jpg">
            <video src="sort.m3u8"><track kind="subtitles" src="captions.vtt" srclang="en"></video>
            """, "text/html"));
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = ytDlp;
        settings.Current.CustomFfmpegPath = ffmpeg;
        settings.Current.CustomFfprobePath = ffprobe;
        settings.Current.CustomDenoPath = deno;
        settings.Current.TemporaryDirectory = Path.Combine(root, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
        settings.Current.RetryFailedDownloads = false;
        await settings.SaveAsync(token);
        using var services = AppServices.Create(paths);
        var summaries = new List<string>();
        try
        {
            await services.Tools.Initialization.WaitAsync(token);
            var sort = await services.Metadata.AnalyzeAsync(origin + "/fixture.html", token);
            Assert.Contains(sort.Formats, format => format.Width == 96);
            Assert.Contains(sort.Formats, format => format.Width == 160);
            var selected = await Queue("sorted", sort,
                new(YtDlpFormatMode.Native, "b[height>2000]/b", "res; reset; +res,fps", ForceSort: true, PreferFree: false),
                new() { Enabled = true, Source = SubtitleSource.Manual, Languages = ["en"], Format = SubtitleFormat.Srt });
            using (var probe = await Probe("sorted", selected))
            {
                var video = Assert.Single(Streams(probe, "video"));
                Assert.Equal(96, video.GetProperty("width").GetInt32());
                Assert.Equal("10/1", video.GetProperty("r_frame_rate").GetString());
                Assert.Equal("h264", video.GetProperty("codec_name").GetString());
                Assert.Equal("aac", Assert.Single(Streams(probe, "audio")).GetProperty("codec_name").GetString());
                Assert.Contains("Stage 3A subtitle.", await File.ReadAllTextAsync(Path.ChangeExtension(selected, ".en.srt"), token));
            }

            var outputMetadata = await services.Metadata.AnalyzeAsync(origin + "/output.html", token);
            var outputFile = await Queue("output-plan", outputMetadata, new(YtDlpFormatMode.Native, "b", "+res",
                Output: new("fixture/%(title)s-%(height)s.%(ext)s", Description: true, Metadata: true, Thumbnail: true, Shortcut: true)),
                new() { Enabled = true, Source = SubtitleSource.Manual, Languages = ["en"], Format = SubtitleFormat.Srt });
            Assert.Equal("fixture", Path.GetFileName(Path.GetDirectoryName(outputFile)));
            Assert.StartsWith("Filed media", Path.GetFileName(outputFile), StringComparison.Ordinal);
            Assert.EndsWith("-64.mp4", outputFile, StringComparison.Ordinal);
            var outputItem = services.Queue.Snapshot().Single(item => item.FinalFile == outputFile);
            Assert.Equal(5, outputItem.Artifacts!.Value.Count(artifact => artifact.State == DownloadArtifactState.Published));
            Assert.Contains(outputItem.Artifacts.Value, artifact => artifact is { Kind: DownloadArtifactKind.InternetShortcut, State: DownloadArtifactState.OptionalMissing });
            Assert.True(outputItem.HasPostProcessingWarnings);
            Assert.Contains("Public description", await File.ReadAllTextAsync(Path.ChangeExtension(outputFile, ".description"), token));
            Assert.DoesNotContain("CANARY", await File.ReadAllTextAsync(Path.ChangeExtension(outputFile, ".description"), token));
            Assert.DoesNotContain("http", await File.ReadAllTextAsync(Path.ChangeExtension(outputFile, ".json"), token));
            foreach (var artifact in outputItem.Artifacts.Value.Where(artifact => artifact.State == DownloadArtifactState.Published))
                File.Copy(artifact.Path!, Path.Combine(evidence, "output-plan-" + Path.GetFileName(artifact.Path)), true);
            summaries.Add("Output plan: primary media, subtitle, description, safe JSON, JPEG, and one visible optional shortcut warning.");

            foreach (var (format, expected) in new[] { (YtDlpThumbnailFormat.Png, SkiaSharp.SKEncodedImageFormat.Png),
                         (YtDlpThumbnailFormat.Webp, SkiaSharp.SKEncodedImageFormat.Webp) })
            {
                var name = format.ToString().ToLowerInvariant();
                var file = await Queue($"thumbnail-{name}", outputMetadata, new(YtDlpFormatMode.Native, "b",
                    Output: new($"thumbnail-{name}.%(ext)s", Thumbnail: true, ThumbnailFormat: format)));
                var job = services.Queue.Snapshot().Single(item => item.FinalFile == file);
                Assert.Equal(8, job.YtDlpOptionSnapshot!.Value.GetProperty("schemaVersion").GetInt32());
                var image = Assert.Single(job.Artifacts!.Value, artifact => artifact.Kind == DownloadArtifactKind.Thumbnail);
                Assert.Equal(DownloadArtifactState.Published, image.State);
                Assert.Equal(name, image.Format);
                using var encoded = File.OpenRead(image.Path!);
                using var decoded = SkiaSharp.SKCodec.Create(encoded);
                Assert.Equal(expected, decoded.EncodedFormat);
                summaries.Add($"Published {name} thumbnail with verified encoded format and snapshot 8.");
            }

            var decorated = await Queue("decorated", outputMetadata, new(YtDlpFormatMode.Native, "b", "+res",
                Output: new("decorated.%(ext)s"), Postprocess: new(EmbedMetadata: true, EmbedCover: true,
                    TagValues: "title=Draft demonstration\nalbum=Local fixture", TagReplacements: "title|Draft|Final")));
            using (var probe = await Probe("decorated", decorated))
            {
                var videos = Streams(probe, "video");
                Assert.Single(videos, video => video.GetProperty("disposition").GetProperty("attached_pic").GetInt32() == 1);
                Assert.Single(videos, video => video.GetProperty("codec_name").GetString() == "h264");
                Assert.Equal("Final demonstration", probe.RootElement.GetProperty("format").GetProperty("tags").GetProperty("title").GetString());
                Assert.Equal("Local fixture", probe.RootElement.GetProperty("format").GetProperty("tags").GetProperty("album").GetString());
            }
            Assert.Equal(await Essence(selected, "0:v:0"), await Essence(decorated, "0:v:0"));

            var chapterMetadata = await services.Metadata.AnalyzeAsync(origin + "/chapters.mp4", token);
            var chapterPrimary = await Queue("chapters", chapterMetadata, new(YtDlpFormatMode.Native, "b",
                Output: new("primary.%(ext)s"), Postprocess: new(EmbedChapters: true, SplitChapters: true, ChapterSelection: "1-2")));
            using (var probe = await Probe("chapters", chapterPrimary))
            {
                Assert.Equal(2, probe.RootElement.GetProperty("chapters").GetArrayLength());
                Assert.Single(Streams(probe, "data"));
            }
            var clips = services.Queue.Snapshot().Single(item => item.FinalFile == chapterPrimary).Artifacts!.Value
                .Where(artifact => artifact.Kind == DownloadArtifactKind.Chapter).OrderBy(artifact => artifact.Path).ToArray();
            Assert.Equal(2, clips.Length);
            for (var index = 0; index < clips.Length; index++)
            {
                Assert.True(clips[index].Required);
                using var clip = await Probe($"chapter-{index + 1}", clips[index].Path!);
                Assert.Single(Streams(clip, "video"));
                Assert.Single(Streams(clip, "audio"));
                var clipDuration = double.Parse(clip.RootElement.GetProperty("format").GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
                Assert.InRange(clipDuration, index == 0 ? 1.4 : 1.5, index == 0 ? 1.7 : 1.8);
            }
            var removed = await Queue("removed", chapterMetadata, new(YtDlpFormatMode.Native, "b",
                Output: new("removed.%(ext)s"), Postprocess: new(RemoveChapters: "0.7-3.1", ForceKeyframes: true)));
            using (var probe = await Probe("removed", removed))
            {
                var duration = double.Parse(probe.RootElement.GetProperty("format").GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
                Assert.InRange(duration, 1.4, 2.1);
            }
            var unapprovedCut = Assert.Throws<ArgumentException>(() => DownloadPreparation.PrepareVideo(chapterMetadata, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                media: new(YtDlpFormatMode.Native, "b", Output: new("unchanged.%(ext)s"),
                    Postprocess: new(RemoveChapters: "1-2")), hasExplicitMedia: true));
            Assert.Equal("PostOptions.RemovalRequiresRecode", unapprovedCut.Message);

            var direct = await services.Metadata.AnalyzeAsync(origin + "/large.mp4", token);
            var remux = await Queue("remux", direct,
                new(YtDlpFormatMode.FormatId, Assert.Single(direct.Formats).Id, Remux: YtDlpMediaContainer.Mkv));
            using (var probe = await Probe("remux", remux))
            {
                Assert.Contains("matroska", probe.RootElement.GetProperty("format").GetProperty("format_name").GetString());
                Assert.Single(Streams(probe, "video"));
                Assert.Single(Streams(probe, "audio"));
            }
            foreach (var stream in new[] { "0:v:0", "0:a:0" })
                Assert.Equal(await Essence(FileIn("large.mp4"), stream), await Essence(remux, stream));

            var incompatible = DownloadPreparation.PrepareVideo(direct, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                media: new(YtDlpFormatMode.Native, "b", Remux: YtDlpMediaContainer.Webm), hasExplicitMedia: true);
            incompatible.OutputDirectory = Path.Combine(settings.Current.FinalOutputDirectory, "incompatible");
            services.Queue.Add(incompatible);
            var failed = await WaitForTerminalStateAsync(services.Queue, incompatible.Id, TimeSpan.FromSeconds(35));
            Assert.Equal(DownloadStatus.Failed, failed.Status);
            Assert.Contains(failed.FailureMessageKey, new[] { "MediaOptions.ContainerMismatch", "MediaOptions.ContainerPostprocessFailed" });
            Assert.True(string.IsNullOrEmpty(failed.FinalFile));
            Assert.False(Directory.Exists(incompatible.OutputDirectory) && Directory.EnumerateFiles(incompatible.OutputDirectory).Any());
            var recovery = Path.Combine(settings.Current.TemporaryDirectory, "sessions", failed.JobSessionId.ToString("N"));
            var retained = Assert.Single(Directory.GetFiles(recovery, "*.mp4", SearchOption.AllDirectories));
            foreach (var stream in new[] { "0:v:0", "0:a:0" })
                Assert.Equal(await Essence(FileIn("large.mp4"), stream), await Essence(retained, stream));
            summaries.Add($"Incompatible H.264/AAC to WebM: {failed.FailureMessageKey}, no publication, original stream payloads retained.");

            var recoded = await Queue("recode", direct, new(YtDlpFormatMode.Native, "b", Recode: YtDlpMediaContainer.Webm));
            using (var probe = await Probe("recode", recoded))
            {
                Assert.Equal(".webm", Path.GetExtension(recoded));
                Assert.Equal("vp9", Assert.Single(Streams(probe, "video")).GetProperty("codec_name").GetString());
                Assert.Equal("opus", Assert.Single(Streams(probe, "audio")).GetProperty("codec_name").GetString());
            }

            var audio = await Queue("audio", direct, new(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a,
                Workflow: new(Streams: new(Availability: YtDlpFormatAvailability.Selected))));
            using (var probe = await Probe("audio", audio))
            {
                Assert.Empty(Streams(probe, "video"));
                Assert.Equal("aac", Assert.Single(Streams(probe, "audio")).GetProperty("codec_name").GetString());
            }
            Assert.Equal(await Essence(FileIn("large.mp4"), "0:a:0"), await Essence(audio, "0:a:0"));

            foreach (var (target, quality) in new[] { (YtDlpAudioFormat.Mp3, "4"), (YtDlpAudioFormat.Opus, "64K"), (YtDlpAudioFormat.Flac, null) })
            {
                var name = YtDlpMediaPolicy.Name(target);
                var converted = await Queue(name, direct, new(YtDlpFormatMode.Native, "b", Audio: target, AudioQuality: quality));
                using var probe = await Probe(name, converted);
                Assert.Empty(Streams(probe, "video"));
                Assert.Equal(name, Assert.Single(Streams(probe, "audio")).GetProperty("codec_name").GetString());
            }

            var separate = await services.Metadata.AnalyzeAsync(origin + "/separate.m3u8", token);
            var tracks = await services.Metadata.AnalyzeAsync(origin + "/tracks.m3u8", token);
            var multistream = await Queue("multistream", tracks, new(YtDlpFormatMode.Native,
                "bv[height=96]+bv[height=64]+ba[language=pl]+ba[language=en]", Merge: YtDlpMediaContainer.Mkv,
                Workflow: new(Streams: new(Video: true, Audio: true, Availability: YtDlpFormatAvailability.Skip),
                    ScopedMedia: new(YtDlpFixup.Warn, SplitHls: false))));
            using (var probe = await Probe("multistream", multistream))
            {
                Assert.Equal([96, 64], Streams(probe, "video").Select(stream => stream.GetProperty("height").GetInt32()).ToArray());
                var audioStreams = Streams(probe, "audio").ToArray();
                Assert.Equal(["pl", "en"], audioStreams.Select(stream => stream.GetProperty("tags").GetProperty("language").GetString() ?? "").ToArray());
                Assert.Equal([1, 0], audioStreams.Select(stream => stream.GetProperty("disposition").GetProperty("default").GetInt32()).ToArray());
            }
            Assert.Equal(await Essence(FileIn("small.mp4"), "0:a:0"), await Essence(multistream, "0:a:0"));
            Assert.Equal(await Essence(FileIn("large.mp4"), "0:a:0"), await Essence(multistream, "0:a:1"));
            var videoId = Assert.Single(separate.Formats, format => format.HasVideo && !format.HasAudio).Id;
            var audioId = Assert.Single(separate.Formats, format => format.Id.Contains("Polish", StringComparison.OrdinalIgnoreCase)).Id;
            var merged = await Queue("merge-polish", separate,
                new(YtDlpFormatMode.Native, $"{videoId}+{audioId}", Merge: YtDlpMediaContainer.Mkv));
            using (var probe = await Probe("merge-polish", merged))
            {
                Assert.Contains("matroska", probe.RootElement.GetProperty("format").GetProperty("format_name").GetString());
                Assert.Single(Streams(probe, "video"));
                Assert.Single(Streams(probe, "audio"));
            }
            var polishCrossings = await CrossingRate(FileIn("polish.m3u8"));
            var englishCrossings = await CrossingRate(FileIn("english.m3u8"));
            var selectedCrossings = await CrossingRate(merged);
            Assert.InRange(polishCrossings, 0.018, 0.022);
            Assert.InRange(englishCrossings, 0.028, 0.032);
            Assert.InRange(Math.Abs(polishCrossings - selectedCrossings), 0, 0.001);
            Assert.True(Math.Abs(englishCrossings - selectedCrossings) > 0.007);
            summaries.Add(string.Create(CultureInfo.InvariantCulture,
                $"Selected Polish fixture: zero-crossing rate {selectedCrossings:F6}; Polish {polishCrossings:F6}; English {englishCrossings:F6}."));
        }
        finally { await services.ShutdownAsync(); }
        await File.WriteAllLinesAsync(Path.Combine(evidence, "real-media-results.txt"), summaries, token);

        async Task<string> Queue(string id, VideoMetadata metadata, YtDlpMediaIntent intent, SubtitleOptions? subtitles = null)
        {
            var item = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                subtitles: subtitles, media: intent, hasExplicitMedia: true);
            item.OutputDirectory = Path.Combine(settings.Current.FinalOutputDirectory, id);
            services.Queue.Add(item);
            var completed = await WaitForTerminalStateAsync(services.Queue, item.Id, TimeSpan.FromSeconds(35));
            Assert.True(completed.Status == DownloadStatus.Completed,
                $"{id}: {completed.Status} {completed.FailureMessageKey} {completed.ErrorMessage}");
            Assert.Equal(intent.Output?.ThumbnailFormat is not null ? 8 :
                intent.Workflow is { Streams: not null } or { ScopedMedia: not null } ? 7 :
                intent.Workflow is not null ? 6 : intent.Postprocess is not null ? 5 : intent.Output is not null ? 4 : intent.Recode is null ? 2 : 3,
                completed.YtDlpOptionSnapshot!.Value.GetProperty("schemaVersion").GetInt32());
            return Assert.IsType<string>(completed.FinalFile);
        }

        async Task<JsonDocument> Probe(string id, string file)
        {
            var report = await Run(ffprobe, "-v", "error", "-show_streams", "-show_chapters", "-show_format", "-of", "json", file);
            File.Copy(file, Path.Combine(evidence, id + Path.GetExtension(file)), true);
            await File.WriteAllTextAsync(Path.Combine(evidence, id + ".ffprobe.json"), report, token);
            summaries.Add($"{id}: {new FileInfo(file).Length} bytes; {Path.GetExtension(file)}");
            return JsonDocument.Parse(report);
        }

        async Task<string> Essence(string file, string stream)
        {
            var output = await Run(ffmpeg, "-v", "error", "-i", file, "-map", stream,
                "-c", "copy", "-f", "hash", "-hash", "sha256", "-");
            var row = Assert.Single(output.Split('\n'), line => line.Contains("SHA256=", StringComparison.Ordinal));
            return row[(row.IndexOf("SHA256=", StringComparison.Ordinal) + 7)..].Trim();
        }
        async Task<double> CrossingRate(string file)
        {
            const string label = "Zero crossings rate: ";
            var result = await process.RunAsync(new(ffmpeg, ["-hide_banner", "-i", file, "-vn", "-af",
                "atrim=start=0.15:end=0.75,astats=reset=0", "-f", "null", "-"]), token);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            var row = Assert.Single(result.StandardError, line => line.Contains(label, StringComparison.Ordinal));
            return double.Parse(row[(row.IndexOf(label, StringComparison.Ordinal) + label.Length)..],
                System.Globalization.CultureInfo.InvariantCulture);
        }
        static IEnumerable<JsonElement> Streams(JsonDocument probe, string type) => probe.RootElement.GetProperty("streams")
            .EnumerateArray().Where(stream => stream.GetProperty("codec_type").GetString() == type);
        static string Tool(string key) => Environment.GetEnvironmentVariable(key) is { } path && Path.IsPathFullyQualified(path) && File.Exists(path)
            ? path : throw new InvalidOperationException($"Set {key} to an existing absolute tool path.");
    }
}
