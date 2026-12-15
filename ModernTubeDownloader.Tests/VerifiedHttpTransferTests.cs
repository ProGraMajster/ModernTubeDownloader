using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("same")]
    [InlineData("changed")]
    [InlineData("bad-range")]
    [InlineData("416")]
    [InlineData("corrupt")]
    [InlineData("weak")]
    [InlineData("redirect")]
    [Trait("Fixture", "Stage3EHttp")]
    public async Task VerifiedHttpReopensAndAppendsOnlyTheProvenRepresentation(string scenario)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = limit.Token;
        var original = Enumerable.Repeat((byte)77, 262_144).ToArray();
        var other = Enumerable.Repeat((byte)88, original.Length).ToArray();
        var requests = new ConcurrentQueue<(string Path, string Range, string IfRange)>();
        var first = 1;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/{path}", async (HttpContext http) =>
        {
            var range = http.Request.Headers.Range.ToString();
            requests.Enqueue((http.Request.Path.ToString(), range, http.Request.Headers.IfRange.ToString()));
            if (Interlocked.Exchange(ref first, 0) == 1)
            {
                http.Response.ContentType = "video/mp4";
                http.Response.ContentLength = original.Length;
                http.Response.Headers.ETag = scenario == "weak" ? "W/\"first\"" : "\"first\"";
                await http.Response.Body.WriteAsync(original.AsMemory(0, 65_536), http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
                await Task.Delay(350, http.RequestAborted);
                http.Abort();
                return;
            }
            if (scenario == "redirect" && http.Request.Path == "/clip.mp4")
            {
                http.Response.Redirect("/replacement.mp4");
                return;
            }
            if (range.Length != 0 && scenario is "416" or "bad-range")
            {
                http.Response.StatusCode = scenario == "416" ? (int)HttpStatusCode.RequestedRangeNotSatisfiable :
                    (int)HttpStatusCode.PartialContent;
                http.Response.Headers.ContentRange = scenario == "416" ? $"bytes */{original.Length}" : $"bytes 0-127/{original.Length}";
                http.Response.Headers.ETag = "\"first\"";
                if (scenario == "bad-range") await http.Response.Body.WriteAsync(other.AsMemory(0, 128), http.RequestAborted);
                return;
            }
            var same = scenario == "same";
            await Results.File(same ? original : other, "video/mp4", entityTag: new(same ? "\"first\"" : "\"second\""),
                enableRangeProcessing: true).ExecuteAsync(http);
        });
        await server.StartAsync(token);
        var source = new Uri(new Uri(server.Urls.Single()), "/clip.mp4");
        var work = Path.Combine(root, "origin");
        var firstOutput = Directory.CreateDirectory(Path.Combine(root, "one")).FullName;
        var secondOutput = Directory.CreateDirectory(Path.Combine(root, "two")).FullName;
        var failure = await Record.ExceptionAsync(() => new VerifiedHttpTransfer(null).DownloadAsync(source, work, firstOutput, null, token));
        Assert.True(failure is IOException or HttpRequestException, failure?.ToString());
        var previous = Assert.Single(Directory.GetFiles(work, "*.part"));
        var prefix = await File.ReadAllBytesAsync(previous, token);
        Assert.Equal(original[..65_536], prefix);
        if (scenario == "corrupt")
        {
            prefix[0] = 2;
            await File.WriteAllBytesAsync(previous, prefix, token);
        }

        var logger = new VodRecordingLogger();
        var job = Guid.NewGuid();
        using var telemetry = new VodAttemptDiagnostics(logger, job, 2);
        using var context = ProcessLogContext.Begin(job, 2, "download", telemetry);
        telemetry.SetPhase(DownloadStatus.DownloadingVideo);
        var item = new DownloadQueueItem();
        var progress = DownloadJobExecutor.CreateDownloadProgress((mutate, persist) =>
        {
            Assert.False(persist);
            mutate(item);
        }, DownloadStatus.DownloadingVideo, "Loopback");
        var completed = await new VerifiedHttpTransfer(null).DownloadAsync(source, work, secondOutput, progress, token);
        telemetry.Finish(DiagnosticOutcome.Completed);
        var sample = Assert.Single(logger.Events, entry => entry.Outcome == DiagnosticOutcome.Completed).Vod!;
        Assert.Equal(VodTransport.ManagedHttp, sample.Transport);
        Assert.Equal(scenario == "same" ? original.Length - prefix.Length : original.Length, sample.TotalObservedBytes);
        if (scenario == "same") SaveSamples("vod-managed-http-resume", [sample]);
        Assert.Equal(scenario == "same" ? original : other, await File.ReadAllBytesAsync(completed, token));
        var sent = requests.ToArray();
        if (scenario is "corrupt" or "weak")
            Assert.Equal(("/clip.mp4", "", ""), sent[1]);
        else
            Assert.Equal(("/clip.mp4", "bytes=65536-", "\"first\""), sent[1]);
        if (scenario is "bad-range" or "416" or "redirect")
            Assert.Equal((scenario == "redirect" ? "/replacement.mp4" : "/clip.mp4", "", ""), sent[2]);
        if (scenario == "same") Assert.False(File.Exists(previous));
        else Assert.Equal(prefix, await File.ReadAllBytesAsync(previous, token));
    }
}
