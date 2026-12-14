using System.Collections.Concurrent;
using System.Security.Cryptography;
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3DRecovery")]
    public async Task Stage3DRecoveryReopensPersistedQueueAndStartsFromZeroAfterSameLengthOriginChange(bool direct)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3D_RECOVERY") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var logger = new NullAppLogger();
        Directory.CreateDirectory(root);
        var processor = new AsyncProcessRunner(logger);
        var oldBytes = await MakeSample("old", "96x64");
        var replacement = await MakeSample("replacement", "160x96");
        var length = Math.Max(262_144, Math.Max(oldBytes.Length, replacement.Length));
        Array.Resize(ref oldBytes, length);
        Array.Resize(ref replacement, length);
        var requests = new ConcurrentQueue<string>();
        var trip = true;
        var rejected = 0;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/origin.html", () => Results.Text("""<title>Origin</title><video src="/clip.mp4"></video>""", "text/html"));
        server.MapGet("/limited.html", () => Results.Text("""<title>Limited</title><video src="/429.mp4"></video>""", "text/html"));
        server.MapGet("/429.mp4", (HttpContext http) =>
        {
            Interlocked.Increment(ref rejected);
            http.Response.Headers.RetryAfter = "60";
            return Results.StatusCode(429);
        });
        server.MapGet("/clip.mp4", async (HttpContext http) =>
        {
            requests.Enqueue(http.Request.Headers.Range.ToString());
            if (!Volatile.Read(ref trip))
            {
                await Results.File(replacement, "video/mp4", entityTag: new("\"new\""), enableRangeProcessing: true).ExecuteAsync(http);
                return;
            }
            http.Response.Headers.ETag = "\"old\"";
            http.Response.ContentType = "video/mp4";
            http.Response.ContentLength = oldBytes.Length;
            await http.Response.Body.WriteAsync(oldBytes.AsMemory(0, 65_536), http.RequestAborted);
            await http.Response.Body.FlushAsync(http.RequestAborted);
            await Task.Delay(350, http.RequestAborted);
            http.Abort();
        });
        await server.StartAsync(token);
        var address = server.Urls.Single();
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Tool("YTDLP");
        settings.Current.CustomFfmpegPath = Tool("FFMPEG");
        settings.Current.CustomFfprobePath = Tool("FFPROBE");
        settings.Current.CustomDenoPath = Tool("DENO");
        settings.Current.TemporaryDirectory = Path.Combine(root, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
        settings.Current.ResumeInterruptedDownloads = true;
        settings.Current.RetryFailedDownloads = true;
        if (direct) settings.Current.AdditionalRetryAttempts = 0;
        await settings.SaveAsync(token);
        var item = direct ? DownloadPreparation.PrepareVideo(
            new() { Id = "direct", Title = "direct", WebpageUrl = $"{address}/clip.mp4" },
            QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(YtDlpFormatMode.Native, "b", Workflow: new(Transfer: new(Continue: true),
                Network: new(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true))), hasExplicitMedia: true) : Prepare("origin");
        string retained;
        string hash;
        using (var first = AppServices.Create(paths))
        {
            await first.Tools.Initialization.WaitAsync(token);
            first.Queue.Add(item);
            var failed = await WaitForTerminalStateAsync(first.Queue, item.Id, TimeSpan.FromSeconds(20));
            Assert.Equal(DownloadStatus.Failed, failed.Status);
            Assert.Null(failed.FinalFile);
            retained = Assert.Single(Directory.EnumerateFiles(settings.Current.TemporaryDirectory, "*.part", SearchOption.AllDirectories));
            var partial = await File.ReadAllBytesAsync(retained, token);
            Assert.InRange(partial.Length, 1, oldBytes.Length - 1);
            Assert.Equal(oldBytes[..partial.Length], partial);
            hash = Convert.ToHexString(SHA256.HashData(partial));
            await first.ShutdownAsync();
        }
        var before = requests.Count;
        Volatile.Write(ref trip, false);
        using (var restarted = AppServices.Create(paths))
        {
            await restarted.Tools.Initialization.WaitAsync(token);
            Assert.Equal(item.JobSessionId, restarted.Queue.Find(item.Id)?.JobSessionId);
            Assert.True(restarted.Queue.Retry(item.Id));
            var completed = await WaitForTerminalStateAsync(restarted.Queue, item.Id, TimeSpan.FromSeconds(20));
            Assert.True(completed.Status == DownloadStatus.Completed, completed.FailureTechnicalSummary);
            Assert.Equal(replacement, await File.ReadAllBytesAsync(completed.FinalFile!, token));
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(retained, token))));
            if (direct) Assert.Equal($"bytes={new FileInfo(retained).Length}-", Assert.Single(requests.Skip(before)));
            else Assert.All(requests.Skip(before), value => Assert.Equal("", value));
            Assert.Single(restarted.History.Snapshot(), row => row.QueueItemId == item.Id);
            var limited = Prepare("limited", retries: null);
            restarted.Queue.Add(limited);
            var limitedResult = await WaitForTerminalStateAsync(restarted.Queue, limited.Id, TimeSpan.FromSeconds(20));
            Assert.Equal(DownloadStatus.Failed, limitedResult.Status);
            Assert.Equal(429, limitedResult.FailureHttpStatus);
            Assert.Equal(1, rejected);
            await restarted.ShutdownAsync();
        }
        Directory.CreateDirectory(evidence);
        await File.WriteAllTextAsync(Path.Combine(evidence, direct ? "queue-verified-origin-change.txt" : "queue-origin-change.txt"),
            $"Persisted job reopened. Both sources were {length} bytes. Old prefix SHA-256={hash}. Replacement requests={requests.Count - before}. 429 requests={rejected}.", token);

        DownloadQueueItem Prepare(string endpoint, int? retries = 2) => DownloadPreparation.PrepareVideo(
            new() { Id = endpoint, Title = endpoint, WebpageUrl = $"{address}/{endpoint}.html" },
            QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(YtDlpFormatMode.Native, "b", Workflow: new(Transfer: new(Continue: true, HttpRetries: retries))), hasExplicitMedia: true);

        string Tool(string key) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + key));
        async Task<byte[]> MakeSample(string name, string size)
        {
            var file = Path.Combine(root, $"{name}.mp4");
            var generated = await processor.RunAsync(new(Tool("FFMPEG"),
                ["-v", "error", "-f", "lavfi", "-i", $"testsrc2=s={size}:r=10:d=1", "-c:v", "libx264", "-movflags", "faststart", file]), token);
            Assert.True(generated.IsSuccess, generated.StandardErrorText);
            return await File.ReadAllBytesAsync(file, token);
        }
    }
}
