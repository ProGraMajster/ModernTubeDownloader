using System.Collections.Concurrent;
using System.Security.Cryptography;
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
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3FFragments")]
    public async Task SegmentedRetryStartsAtFirstFragmentAfterManifestReplacement(bool hls)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3F_EVIDENCE") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var token = limit.Token;
        var directory = Directory.CreateDirectory(Path.Combine(evidence, $"segments-{(hls ? "hls" : "dash")}-{Guid.NewGuid():N}")).FullName;
        var manifest = hls ? "index.m3u8" : "index.mpd";
        var firstSegment = hls ? "segment-001.ts" : "segment-001.m4s";
        var secondSegment = hls ? "segment-002.ts" : "segment-002.m4s";
        var logger = new NullAppLogger();
        var runner = new AsyncProcessRunner(logger);
        var old = await MakeGeneration("before", "96x64");
        var current = await MakeGeneration("after", "160x96");
        Assert.NotEqual(Hash(Path.Combine(old, firstSegment)), Hash(Path.Combine(current, firstSegment)));
        var requests = new ConcurrentQueue<(string Name, bool Replacement, string Range)>();
        var awaitingInterruption = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = false;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/{name}", async (string name, HttpContext http) =>
        {
            if (name != manifest && name != "init.mp4" && !name.StartsWith("segment-", StringComparison.Ordinal))
            {
                http.Response.StatusCode = 404;
                return;
            }
            var changed = Volatile.Read(ref replacement);
            requests.Enqueue((name, changed, http.Request.Headers.Range.ToString()));
            if (!changed && name == secondSegment)
            {
                awaitingInterruption.TrySetResult();
                await Task.Delay(Timeout.Infinite, http.RequestAborted);
                return;
            }
            var path = Path.Combine(changed ? current : old, name);
            var mime = name == manifest ? hls ? "application/vnd.apple.mpegurl" : "application/dash+xml" : "video/mp4";
            await Results.File(path, mime, enableRangeProcessing: true).ExecuteAsync(http);
        });
        await server.StartAsync(token);
        var profile = AppPaths.Create(Path.Combine(directory, "profile"));
        profile.EnsureCreated();
        var settings = new SettingsService(profile, logger);
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Tool("YTDLP");
        settings.Current.CustomFfmpegPath = Tool("FFMPEG");
        settings.Current.CustomFfprobePath = Tool("FFPROBE");
        settings.Current.CustomDenoPath = Tool("DENO");
        settings.Current.FinalOutputDirectory = Path.Combine(directory, "output");
        settings.Current.TemporaryDirectory = Path.Combine(directory, "work");
        settings.Current.PreservePartialDownloadsOnFailure = true;
        settings.Current.AutoResumeAfterRestart = false;
        settings.Current.RetryFailedDownloads = false;
        await settings.SaveAsync(token);
        var item = DownloadPreparation.PrepareVideo(new()
        {
            Id = "fixture", Title = "fixture", WebpageUrl = $"{server.Urls.Single()}/{manifest}"
        }, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(YtDlpFormatMode.Native, "b*", Output: new(Template: "one.%(ext)s"),
                Workflow: new(Transfer: new(Continue: true, ConcurrentFragments: 1))), hasExplicitMedia: true);

        using (var first = AppServices.Create(profile))
        {
            await first.Tools.Initialization.WaitAsync(token);
            first.Queue.Add(item);
            var finished = WaitForTerminalStateAsync(first.Queue, item.Id, TimeSpan.FromSeconds(30));
            if (await Task.WhenAny(awaitingInterruption.Task, finished).WaitAsync(TimeSpan.FromSeconds(25), token) == finished)
                throw new InvalidOperationException($"Download exited before the second segment: {(await finished).FailureTechnicalSummary}");
            Assert.True(first.Processor.CancelActive(item.Id));
            Assert.Equal(DownloadStatus.Cancelled, (await WaitForTerminalStateAsync(first.Queue, item.Id, TimeSpan.FromSeconds(15))).Status);
            Assert.Empty(first.History.Snapshot());
            await first.ShutdownAsync();
        }
        var previousFiles = Directory.EnumerateFiles(settings.Current.TemporaryDirectory, "*.part*", SearchOption.AllDirectories)
            .Where(file => new FileInfo(file).Length > 0).ToDictionary(file => file, Hash);
        Assert.NotEmpty(previousFiles);
        Volatile.Write(ref replacement, true);
        using var reopened = AppServices.Create(profile);
        await reopened.Tools.Initialization.WaitAsync(token);
        Assert.True(reopened.Queue.Retry(item.Id));
        var completed = await WaitForTerminalStateAsync(reopened.Queue, item.Id, TimeSpan.FromSeconds(25));
        Assert.True(completed.Status == DownloadStatus.Completed, completed.FailureTechnicalSummary);
        Assert.Equal(item.JobSessionId, completed.JobSessionId);
        Assert.Equal(await Frames(Path.Combine(current, "source.mp4")), await Frames(completed.FinalFile!));
        Assert.All(previousFiles, previous => Assert.Equal(previous.Value, Hash(previous.Key)));
        Assert.Single(reopened.History.Snapshot(), row => row.QueueItemId == item.Id);
        Assert.Contains(requests, request => request.Name == firstSegment && !request.Replacement);
        Assert.Contains(requests, request => request.Name == firstSegment && request.Replacement && request.Range == "");
        await reopened.ShutdownAsync();
        await File.WriteAllTextAsync(Path.Combine(directory, "evidence.json"), JsonSerializer.Serialize(new
        {
            type = hls ? "HLS" : "DASH", item.Id, item.JobSessionId, requests = requests.Select(row => new { row.Name, row.Replacement, row.Range }),
            previous = previousFiles.Values, newSegment = Hash(Path.Combine(current, firstSegment)), final = Hash(completed.FinalFile!)
        }, new JsonSerializerOptions { WriteIndented = true }), token);

        string Tool(string kind) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + kind));
        string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        async Task<string> MakeGeneration(string generation, string size)
        {
            var folder = Directory.CreateDirectory(Path.Combine(directory, generation)).FullName;
            var input = Path.Combine(folder, "source.mp4");
            var generated = await runner.RunAsync(new(Tool("FFMPEG"),
                ["-v", "error", "-f", "lavfi", "-i", $"testsrc2=s={size}:r=10:d=3", "-c:v", "libx264",
                    "-g", "10", "-keyint_min", "10", "-sc_threshold", "0", "-threads", "1", input]), token);
            Assert.True(generated.IsSuccess, generated.StandardErrorText);
            string[] packaging = hls
                ? ["-f", "hls", "-hls_time", "1", "-hls_list_size", "0", "-start_number", "1",
                    "-hls_segment_filename", Path.Combine(folder, "segment-%03d.ts")]
                : ["-f", "dash", "-seg_duration", "1", "-init_seg_name", "init.mp4", "-media_seg_name", "segment-$Number%03d$.m4s"];
            var segmented = await runner.RunAsync(new(Tool("FFMPEG"),
                ["-v", "error", "-i", input, "-c", "copy", .. packaging, Path.Combine(folder, manifest).Replace('\\', '/')]), token);
            Assert.True(segmented.IsSuccess, segmented.StandardErrorText);
            return folder;
        }
        async Task<string[]> Frames(string path)
        {
            var result = await runner.RunAsync(new(Tool("FFMPEG"),
                ["-v", "error", "-i", path, "-map", "0:v:0", "-f", "framemd5", "-"]), token);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            var frames = result.StandardOutput.Where(line => line.Length > 0 && !line.StartsWith('#'))
                .Select(line => line.Split(',')[^1].Trim()).ToArray();
            Assert.Equal(30, frames.Length);
            return frames;
        }
    }
}
