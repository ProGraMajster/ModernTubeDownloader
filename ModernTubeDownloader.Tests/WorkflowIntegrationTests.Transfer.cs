using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    public void Stage3CTransfer_ValidatesUnitsDelaysAndLegacyOwnership()
    {
        Assert.Equal(1_572_864, YtDlpTransferPolicy.ParseBytes("1.5M"));
        Assert.Throws<ArgumentException>(() => YtDlpTransferPolicy.ParseBytes("1X"));
        Assert.Throws<ArgumentException>(() => YtDlpTransferPolicy.Freeze(new(HttpRetries: 21)));
        Assert.Throws<ArgumentException>(() => YtDlpTransferPolicy.Freeze(new(Part: false, Continue: true)));
        Assert.Throws<ArgumentException>(() => YtDlpTransferPolicy.RetryExpressions("http:exp=1:61:2"));
        Assert.Equal(["http:2", "fragment:linear=1:6:1", "extractor:exp=1:8:2"],
            YtDlpTransferPolicy.RetryExpressions("http:2; fragment:linear=1:6:1; extractor:exp=1:8:2"));
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.Mtd, Workflow: new(Transfer: new(ConcurrentFragments: 4, HttpRetries: 2)));
        Assert.True(CommandLineArgumentTokenizer.UsesMediaOptions("-N4 -R2", workflow: intent.Workflow));
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("-Rinfinite"));
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("--file-access-retries=infinite"));
        Assert.True(CommandLineArgumentTokenizer.AllowsMissingFragments("--no-abort-on-unavailable-fragments"));
        Assert.False(CommandLineArgumentTokenizer.AllowsMissingFragments("--skip-unavailable-fragments --no-skip-unavailable-fragments"));
        var snapshot = YtDlpJobOptions.Capture(new SubtitleOptions(), YtDlpConfigurationLevel.Job,
            new AppSettings().LegacyArguments, intent);
        Assert.Equal(intent, YtDlpJobOptions.Read(new DownloadQueueItem { YtDlpOptionSnapshot = snapshot },
            new AppSettings().LegacyArguments)?.Media);
    }

    [Fact]
    [Trait("Fixture", "Stage3CRealTransfer")]
    public async Task Stage3CTransfer_RealRetryAndInterruptedHttpRangeUseCompleteBytes()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3C_TRANSFER_EVIDENCE") is not { Length: > 0 } evidence) return;
        var ytDlp = Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_YTDLP"));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var process = new AsyncProcessRunner(new NullAppLogger());
        var payload = RandomNumberGenerator.GetBytes(2 * 1024 * 1024);
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var interruptions = 0;
        var retryResponses = 0;
        var rateLimitedRequests = 0;
        var cancellationRequests = 0;
        var interrupt = true;
        server.MapGet("/http.html", () => Results.Text("""<title>Retry proof</title><video src="/retry.mp4"></video>""", "text/html"));
        server.MapGet("/resume.html", () => Results.Text("""<title>Range proof</title><video src="/range.mp4"></video>""", "text/html"));
        server.MapGet("/limited.html", () => Results.Text("""<title>Rate limit proof</title><video src="/limited.mp4"></video>""", "text/html"));
        server.MapGet("/cancel.html", () => Results.Text("""<title>Cancellation proof</title><video src="/cancel.mp4"></video>""", "text/html"));
        server.MapGet("/limited.mp4", (HttpContext http) =>
        {
            Interlocked.Increment(ref rateLimitedRequests);
            http.Response.Headers.RetryAfter = "30";
            return Results.StatusCode(429);
        });
        server.MapGet("/cancel.mp4", () =>
        {
            Interlocked.Increment(ref cancellationRequests);
            return Results.StatusCode(503);
        });
        server.MapGet("/retry.mp4", async (HttpContext http) =>
        {
            if (Interlocked.Increment(ref retryResponses) == 1) http.Response.StatusCode = 503;
            else await Results.File(payload, "video/mp4", enableRangeProcessing: true).ExecuteAsync(http);
        });
        server.MapGet("/range.mp4", async (HttpContext http) =>
        {
            requests.Enqueue(http.Request.Headers.Range.ToString());
            if (!Volatile.Read(ref interrupt))
            {
                await Results.File(payload, "video/mp4", enableRangeProcessing: true).ExecuteAsync(http);
                return;
            }
            Interlocked.Increment(ref interruptions);
            http.Response.ContentType = "video/mp4";
            http.Response.ContentLength = payload.Length;
            await http.Response.Body.WriteAsync(payload.AsMemory(0, 262_144), http.RequestAborted);
            await http.Response.Body.FlushAsync(http.RequestAborted);
            await Task.Delay(350, http.RequestAborted);
            http.Abort();
        });
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var retried = Path.Combine(root, "retry.mp4");
        var retry = await Run("http.html", retried, "2");
        Assert.True(retry.IsSuccess, retry.StandardErrorText);
        Assert.Equal(2, retryResponses);
        Assert.Equal(payload, await File.ReadAllBytesAsync(retried, token));
        var resumed = Path.Combine(root, "resumed.mp4");
        var interrupted = await Run("resume.html", resumed, "0");
        Assert.False(interrupted.IsSuccess);
        var partial = new FileInfo(resumed + ".part");
        Assert.True(partial.Exists, interrupted.StandardErrorText);
        var partSize = partial.Length;
        Assert.InRange(partSize, 1, payload.Length - 1);
        Assert.False(File.Exists(resumed));
        Volatile.Write(ref interrupt, false);
        var continuation = await Run("resume.html", resumed, "0");
        Assert.True(continuation.IsSuccess, continuation.StandardErrorText);
        Assert.Contains($"bytes={partSize}-", requests);
        Assert.Equal(payload, await File.ReadAllBytesAsync(resumed, token));
        var limitedPath = Path.Combine(root, "limited.mp4");
        var limited = await Run("limited.html", limitedPath, "2");
        Assert.False(limited.IsSuccess);
        Assert.Contains("429", limited.StandardErrorText);
        Assert.Equal(1, rateLimitedRequests);
        Assert.False(File.Exists(limitedPath));

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        var waitingForRetry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelPath = Path.Combine(root, "cancel.mp4");
        var cancelling = process.RunAsync(new(ytDlp, Arguments("cancel.html", cancelPath, "2", "http:30"))
        {
            StandardErrorLine = ObserveRetry,
            StandardOutputLine = ObserveRetry
        }, cancel.Token);
        try { await waitingForRetry.Task.WaitAsync(TimeSpan.FromSeconds(10), token); }
        finally { cancel.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelling);
        Assert.Equal(1, cancellationRequests);
        Assert.False(File.Exists(cancelPath));

        Directory.CreateDirectory(evidence);
        await File.WriteAllLinesAsync(Path.Combine(evidence, "http-transfer.txt"),
            [$"503 then success, requests={retryResponses}", $"Interrupted requests={interruptions}, Range={string.Join("|", requests)}",
                $"429 rejected with requests={rateLimitedRequests}; cancellation during HTTP backoff made requests={cancellationRequests}.",
                $"Full and resumed SHA-256={Convert.ToHexString(SHA256.HashData(payload))}"], token);

        void ObserveRetry(string line)
        {
            if (line.Contains("Retrying", StringComparison.OrdinalIgnoreCase)) waitingForRetry.TrySetResult();
        }

        Task<ProcessRunResult> Run(string endpoint, string target, string retries) =>
            process.RunAsync(new(ytDlp, Arguments(endpoint, target, retries, "http:0")), token);

        string[] Arguments(string endpoint, string target, string retries, string delay) =>
            ["--ignore-config", "--no-playlist", "--no-mtime", "--proxy", "", "--continue", "--part",
                "--retries", retries, "--retry-sleep", delay, "-o", target, "--", origin + "/" + endpoint];
    }

    [Fact]
    [Trait("Fixture", "Stage3CRealTransfer")]
    public async Task Stage3CTransfer_RealHlsAbortsOnMissingFragmentUnlessExplicitlyAllowed()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3C_TRANSFER_EVIDENCE") is not { Length: > 0 } evidence) return;
        var ytDlp = Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_YTDLP"));
        var ffmpeg = Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG"));
        var ffprobe = Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE"));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = limit.Token;
        var process = new AsyncProcessRunner(new NullAppLogger());
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "fixture.ts");
        var generated = await process.RunAsync(new(ffmpeg,
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=96x64:r=10:d=1", "-c:v", "libx264", "-f", "mpegts", source]), token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var missing = 0;
        server.MapGet("/vod.m3u8", () => Results.Text("""
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-TARGETDURATION:1
            #EXT-X-MEDIA-SEQUENCE:0
            #EXTINF:1,
            fragment-0.ts
            #EXTINF:1,
            fragment-1.ts
            #EXT-X-DISCONTINUITY
            #EXTINF:1,
            fragment-2.ts
            #EXT-X-ENDLIST
            """, "application/vnd.apple.mpegurl"));
        server.MapGet("/fragment-0.ts", () => Results.File(source, "video/mp2t"));
        server.MapGet("/fragment-1.ts", () =>
        {
            Interlocked.Increment(ref missing);
            return Results.NotFound();
        });
        server.MapGet("/fragment-2.ts", () => Results.File(source, "video/mp2t"));
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var strict = Path.Combine(root, "strict.ts");
        var stopped = await Run(strict, "--abort-on-unavailable-fragments");
        Assert.False(stopped.IsSuccess);
        Assert.False(File.Exists(strict));
        Assert.Equal(1, missing);
        var partial = Path.Combine(root, "partial.ts");
        var allowed = await Run(partial, "--skip-unavailable-fragments");
        Assert.True(allowed.IsSuccess, allowed.StandardErrorText);
        Assert.Equal(2, missing);
        var inspected = await process.RunAsync(new(ffprobe,
            ["-v", "error", "-show_entries", "format=format_name", "-of", "csv=p=0", partial]), token);
        Assert.True(inspected.IsSuccess, inspected.StandardErrorText);
        Assert.Equal("mpegts", inspected.StandardOutputText.Trim());
        Directory.CreateDirectory(evidence);
        await File.WriteAllTextAsync(Path.Combine(evidence, "hls-fragments.txt"),
            "One 404 per run. Strict mode left no final output. Explicit skip produced an MPEG-TS partial output.", token);

        Task<ProcessRunResult> Run(string target, string policy) => process.RunAsync(new(ytDlp,
            ["--ignore-config", "--no-playlist", "--proxy", "", "--downloader", "native", "--hls-use-mpegts", "--fixup", "never",
                "--fragment-retries", "0", policy, "-o", target, "--", origin + "/vod.m3u8"]), token);
    }
}
