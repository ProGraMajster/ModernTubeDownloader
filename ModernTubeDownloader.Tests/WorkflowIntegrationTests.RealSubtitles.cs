using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage2BRealMedia")]
    public async Task RealStage2BSubtitles_QueuePublishesConvertedSidecarsAndEmbeddedStreams()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE2B_EVIDENCE") is not { Length: > 0 } evidence) return;
        var ytDlp = RequireTool("MTD_STAGE2B_YTDLP");
        var ffmpeg = RequireTool("MTD_STAGE2B_FFMPEG");
        var ffprobe = RequireTool("MTD_STAGE2B_FFPROBE");
        var deno = RequireTool("MTD_STAGE2B_DENO");
        var logger = new NullAppLogger();
        var process = new AsyncProcessRunner(logger);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        Directory.CreateDirectory(evidence);
        Directory.CreateDirectory(root);
        var fixture = Path.Combine(root, "media.m3u8");
        var generated = await process.RunAsync(new(ffmpeg,
        [
            "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=blue:s=96x64:r=10:d=1",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=1", "-c:v", "libx264", "-c:a", "aac",
            "-shortest", "-hls_time", "1", "-hls_list_size", "0", "-f", "hls", fixture
        ]), timeout.Token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        const string captions = "WEBVTT\n\n00:00:00.000 --> 00:00:00.900\nStage 2B fixture.\n";
        server.MapGet("/fixture.html", () => Results.Content(
            """<title>Stage 2B fixture</title><video src="master.m3u8"><track kind="subtitles" src="captions.vtt" srclang="en"></video>""",
            "text/html"));
        server.MapGet("/master.m3u8", () => Results.Text("""
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=200000,RESOLUTION=96x64,CODECS="avc1.64000A,mp4a.40.2"
            media.m3u8
            """, "application/vnd.apple.mpegurl"));
        server.MapGet("/media.m3u8", () => Results.File(fixture, "application/vnd.apple.mpegurl"));
        server.MapGet("/media0.ts", () => Results.File(Path.Combine(root, "media0.ts"), "video/mp2t", enableRangeProcessing: true));
        server.MapGet("/captions.vtt", () => Results.Text(captions, "text/vtt"));
        await server.StartAsync(timeout.Token);
        var url = server.Urls.Single() + "/fixture.html";

        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync();
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = ytDlp;
        settings.Current.CustomFfmpegPath = ffmpeg;
        settings.Current.CustomFfprobePath = ffprobe;
        settings.Current.CustomDenoPath = deno;
        settings.Current.TemporaryDirectory = Path.Combine(root, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
        settings.Current.RetryFailedDownloads = false;
        await settings.SaveAsync();
        using var services = AppServices.Create(paths);
        var receipt = new List<string>();
        try
        {
            await services.Tools.Initialization.WaitAsync(timeout.Token);
            var metadata = await services.Metadata.AnalyzeAsync(url, timeout.Token);
            Assert.Contains(SubtitleTrackReader.Read(metadata), track => track.LanguageCode == "en" && !track.IsAutomatic);
            foreach (var (name, container, enable, embed, keep, codec) in new[]
            {
                ("mp4-kept", PreferredVideoContainer.Mp4, true, true, true, "mov_text"),
                ("mkv-embedded-only", PreferredVideoContainer.Mkv, true, true, false, "subrip"),
                ("sidecar-only", PreferredVideoContainer.Mp4, true, false, true, ""),
                ("disabled", PreferredVideoContainer.Mp4, false, false, true, "")
            })
            {
                var options = new SubtitleOptions
                {
                    Enabled = enable, Languages = ["en"], Format = SubtitleFormat.Srt, Embed = embed, KeepFiles = keep
                };
                var item = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"), container,
                    subtitles: options, subtitleLevel: YtDlpConfigurationLevel.Job);
                item.OutputDirectory = Path.Combine(settings.Current.FinalOutputDirectory, name);
                services.Queue.Add(item);
                var completed = await WaitForTerminalStateAsync(services.Queue, item.Id, TimeSpan.FromSeconds(30));
                Assert.True(completed.Status == DownloadStatus.Completed,
                    $"{name}: {completed.Status} {completed.FailureMessageKey} {completed.ErrorMessage}");
                var final = Assert.IsType<string>(completed.FinalFile);
                var probe = await process.RunAsync(new(ffprobe, ["-v", "error", "-show_streams", "-show_format", "-of", "json", final]), timeout.Token);
                Assert.True(probe.IsSuccess, probe.StandardErrorText);
                using var result = JsonDocument.Parse(probe.StandardOutputText);
                var streams = result.RootElement.GetProperty("streams").EnumerateArray().ToArray();
                var actualContainer = result.RootElement.GetProperty("format").GetProperty("format_name").GetString()!;
                Assert.Contains(container == PreferredVideoContainer.Mkv ? "matroska" : "mp4", actualContainer.Split(','));
                Assert.Contains(streams, stream => stream.GetProperty("codec_type").GetString() == "audio");
                Assert.Contains(streams, stream => stream.GetProperty("codec_type").GetString() == "video");
                Assert.Equal(codec.Length > 0 ? new[] { codec } : [],
                    streams.Where(stream => stream.GetProperty("codec_type").GetString() == "subtitle")
                        .Select(stream => stream.GetProperty("codec_name").GetString()));
                var sidecar = Path.ChangeExtension(final, ".en.srt");
                Assert.Equal(enable && keep, File.Exists(sidecar));
                if (enable && keep)
                {
                    Assert.Contains("Stage 2B fixture.", await File.ReadAllTextAsync(sidecar, timeout.Token));
                    File.Copy(sidecar, Path.Combine(evidence, name + ".en.srt"), true);
                }
                File.Copy(final, Path.Combine(evidence, name + Path.GetExtension(final)), true);
                await File.WriteAllTextAsync(Path.Combine(evidence, name + ".ffprobe.json"), probe.StandardOutputText, timeout.Token);
                receipt.Add($"{name}: media={new FileInfo(final).Length} bytes, container={actualContainer}, subtitle codec={codec}, sidecar={File.Exists(sidecar)}");
            }
        }
        finally { await services.ShutdownAsync(); }
        services.Dispose();
        var log = string.Join('\n', Directory.EnumerateFiles(paths.LogDirectory, "*.log").Select(File.ReadAllText));
        Assert.Contains("YTDLP_REVIEWED_RUNTIME", log);
        Assert.DoesNotContain("YTDLP_COMPATIBILITY_RUNTIME", log);
        await File.WriteAllLinesAsync(Path.Combine(evidence, "real-subtitle-results.txt"), receipt, timeout.Token);

        static string RequireTool(string name)
        {
            var path = Environment.GetEnvironmentVariable(name);
            Assert.True(Path.IsPathFullyQualified(path ?? "") && File.Exists(path), $"Set {name} to the absolute fixture tool path.");
            return path!;
        }
    }
}
