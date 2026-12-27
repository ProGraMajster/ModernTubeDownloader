using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Stage3JMediaTheory, Trait("Fixture", "Ytdlp03Transfer")]
    [InlineData("retry")]
    [InlineData("short")]
    [InlineData("disabled")]
    [InlineData("throttle")]
    [InlineData("switch")]
    [InlineData("weak")]
    [InlineData("ignored")]
    [InlineData("hls-retry")]
    [InlineData("hls-switch")]
    public async Task Ytdlp03TransferReopensLocalJobAndChecksEveryRequest(string scenario)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "transfer-" + scenario);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var hls = scenario.StartsWith("hls-", StringComparison.Ordinal);
        var origin = Path.Combine(home, hls ? "clip.m3u8" : "clip.mp4");
        var media = hls ? Path.Combine(home, "clip.ts") : origin;
        var runner = new AsyncProcessRunner(new NullAppLogger());
        var generated = await runner.RunAsync(new(Tool("FFMPEG"),
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=160x96:r=10:d=3",
                "-f", "lavfi", "-i", "sine=duration=3", "-c:v", "libx264", "-g", "10",
                "-c:a", "aac", .. hls ? new[] { "-hls_time", "1", "-hls_flags", "single_file" } :
                    new[] { "-movflags", "faststart" }, origin]), token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);
        var bytes = await File.ReadAllBytesAsync(media, token);
        if (!hls) Array.Resize(ref bytes, 150_000);
        var requests = new ConcurrentQueue<(string Range, string Validator)>();
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        if (hls)
        {
            server.MapGet("/clip.m3u8", () => Results.File(origin, "application/vnd.apple.mpegurl"));
            server.MapGet("/master.m3u8", () => Results.Text(
                "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=200000,RESOLUTION=160x96,CODECS=\"avc1.64000b,mp4a.40.2\"\nclip.m3u8\n",
                "application/vnd.apple.mpegurl"));
        }
        server.MapGet(hls ? "/clip.ts" : "/clip.mp4", async (HttpContext http) =>
        {
            var range = http.Request.Headers.Range.ToString();
            requests.Enqueue((range, http.Request.Headers.IfRange.ToString()));
            if (requests.Count == 1 && scenario is "retry" or "disabled" or "hls-retry" or "throttle")
            {
                http.Response.StatusCode = scenario == "throttle" ? 429 : 503;
                return;
            }
            if (requests.Count == 1 && scenario == "short")
            {
                http.Response.StatusCode = 206;
                http.Response.Headers.ContentRange = "bytes 0-65535/150000";
                http.Response.Headers.ETag = "\"a\"";
                http.Response.ContentType = "video/mp4";
                http.Response.ContentLength = 65536;
                await http.Response.Body.WriteAsync(bytes.AsMemory(0, 32768), http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
                await Task.Delay(250, http.RequestAborted);
                http.Abort();
                return;
            }
            var change = requests.Count > 1 && scenario is "switch" or "hls-switch";
            await Results.File(bytes, hls ? "video/mp2t" : "video/mp4",
                entityTag: new(change ? "\"b\"" : "\"a\"", scenario == "weak"),
                enableRangeProcessing: scenario != "ignored").ExecuteAsync(http);
        });
        await server.StartAsync(token);
        var url = server.Urls.Single() + (hls ? "/master.m3u8" : "/clip.mp4");
        Guid id;
        string policy;
        using (var app = AppServices.Create(paths))
        {
            await app.Tools.Initialization.WaitAsync(token);
            VideoMetadata metadata = hls ? await app.Metadata.AnalyzeAsync(url) :
                new() { Id = "clip", Title = "clip", WebpageUrl = url };
            YtDlpMediaIntent intent = hls
                ? new(Workflow: new(Transfer: new(Continue: true, FragmentRetries: 1)))
                : new(YtDlpFormatMode.Native, "b", Workflow: new(
                    Transfer: new(Continue: true, HttpRetries: scenario == "disabled" ? 0 : 1, HttpChunkBytes: 65536),
                    Network: new(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true)));
            var item = DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"),
                PreferredVideoContainer.Auto, media: intent, hasExplicitMedia: true, localDownloads: true);
            id = item.Id;
            app.Queue.Add(item);
            await app.Queue.SaveAsync(token);
            policy = item.YtDlpOptionSnapshot!.Value.Deserialize<YtDlpJobSnapshot>(JsonDefaults.Options)!.MediaPolicyId!;
            await app.ShutdownAsync();
        }
        requests.Clear();
        using var restarted = AppServices.Create(paths);
        try
        {
            await restarted.Tools.Initialization.WaitAsync(token);
            restarted.Queue.SetPaused(false);
            var result = await WaitForTerminalStateAsync(restarted.Queue, id, TimeSpan.FromSeconds(35));
            var sent = requests.ToArray();
            await File.WriteAllLinesAsync(Path.Combine(home, "requests.txt"),
                [$"{result.Status} {policy} {result.FailureTechnicalSummary}", .. sent.Select(r => $"{r.Range} {r.Validator}")], token);
            Assert.NotEmpty(sent);
            Assert.All(sent, r => Assert.StartsWith("bytes=", r.Range));
            if (scenario is "retry" or "short" or "hls-retry")
            {
                Assert.True(result.Status == DownloadStatus.Completed, result.FailureTechnicalSummary);
                Assert.Single(restarted.History.Snapshot(), row => row.QueueItemId == id);
                if (!hls)
                {
                    Assert.Equal(bytes, await File.ReadAllBytesAsync(result.FinalFile!, token));
                    Assert.Equal("bytes=0-65535", sent[0].Range);
                    if (scenario == "retry") Assert.Equal(sent[0], sent[1]);
                    Assert.All(sent.Skip(scenario == "short" ? 1 : 2), r => Assert.Equal("\"a\"", r.Validator));
                    Assert.All(sent, r =>
                    {
                        var span = r.Range["bytes=".Length..].Split('-');
                        Assert.InRange(long.Parse(span[1]) - long.Parse(span[0]), 0, 65535);
                    });
                }
                else
                {
                    Assert.Equal(sent[0].Range, sent[1].Range);
                    var probe = await runner.RunAsync(new(Tool("FFPROBE"),
                        ["-v", "error", "-show_entries", "stream=codec_name", "-of", "csv=p=0", result.FinalFile!]), token);
                    Assert.True(probe.IsSuccess, probe.StandardErrorText);
                    Assert.Contains("h264", probe.StandardOutputText);
                    Assert.Contains("aac", probe.StandardOutputText);
                }
            }
            else
            {
                Assert.Equal(DownloadStatus.Failed, result.Status);
                Assert.Null(result.FinalFile);
                Assert.Empty(restarted.History.Snapshot());
                Assert.Equal(scenario is "switch" or "hls-switch" ? 2 : 1, sent.Length);
            }
            Assert.NotEqual(YtDlpMediaPolicy.Id, policy);
        }
        finally { await restarted.ShutdownAsync(); }

        static string Tool(string key) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + key));
    }
}
