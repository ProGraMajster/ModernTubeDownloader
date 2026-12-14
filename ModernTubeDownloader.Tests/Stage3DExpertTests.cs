using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("--config-locations=config.txt")]
    [InlineData("--alias a --help")]
    [InlineData("--exec anything --simulate https://example.invalid/video")]
    [InlineData("--load-info-json input.json")]
    [InlineData("--print-to-file title output.txt --simulate https://example.invalid/video")]
    [InlineData("--simulate file:///local/example.mp4")]
    [InlineData("--print %(http_headers)s https://example.invalid/video")]
    [InlineData("--version --help")]
    [InlineData("--simulate https://name:secret@example.invalid/video")]
    [InlineData("--dump-single-json https://example.invalid/video --no-quiet")]
    public void Stage3DExpertRejectsUnreviewedEffects(string command) =>
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(command));

    [Fact]
    public void Stage3DExpertResolvesNativeAliasesAndRedactsTheSourceFromPreview()
    {
        var plan = YtDlpExpertService.Prepare("-v -O \"%(title)s\" -- \"https://example.invalid/żółć?token=CANARY\"");
        Assert.Contains("--verbose", plan.Arguments);
        Assert.Contains("--print", plan.Arguments);
        Assert.Contains("--simulate", plan.Arguments);
        Assert.EndsWith("token=CANARY", plan.Arguments[^1]);
        Assert.DoesNotContain("CANARY", string.Join(" ", plan.Preview));
        Assert.Contains("--no-plugin-dirs", plan.Arguments);
        Assert.Contains("--no-cookies-from-browser", plan.Arguments);
    }

    [Theory]
    [InlineData("2026.12.06", "MTD_STAGE3D_OLD")]
    [InlineData("2026.12.12", "MTD_STAGE3D_NEW")]
    [Trait("Fixture", "Stage3DExpert")]
    public async Task Stage3DExpertRunsReviewedUtilityAndSourceCommandsWithoutQueueEffects(string version, string executableEnv)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3D_EXPERT") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var logger = new NullAppLogger();
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Assert.IsType<string>(Environment.GetEnvironmentVariable(executableEnv));
        settings.Current.CustomFfmpegPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG");
        settings.Current.CustomFfprobePath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE");
        settings.Current.CustomDenoPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO");
        await settings.SaveAsync(token);
        using var services = AppServices.Create(paths);
        var expert = new YtDlpExpertService(paths, services.Tools);
        await services.Tools.Initialization.WaitAsync(token);

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var media = RandomNumberGenerator.GetBytes(32 * 1024);
        var requests = 0;
        var variants = new ConcurrentQueue<int>();
        var segment = Path.Combine(root, "format-probe.ts");
        var generated = await new AsyncProcessRunner(logger).RunAsync(new(
            Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG")),
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=96x64:r=10:d=0.6", "-c:v", "libx264", "-f", "mpegts", segment]), token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MapGet("/synthetic.mp4", () =>
        {
            Interlocked.Increment(ref requests);
            return Results.File(media, "video/mp4", enableRangeProcessing: true);
        });
        server.MapGet("/stall.mp4", async (HttpContext http) =>
        {
            stalled.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), http.RequestAborted);
        });
        server.MapGet("/variants/master.m3u8", () => Results.Text("#EXTM3U\n" + string.Concat(Enumerable.Range(0, 8)
            .Select(index => string.Create(CultureInfo.InvariantCulture,
                $"#EXT-X-STREAM-INF:BANDWIDTH={100_000 * (index + 1)},RESOLUTION={96 + index * 16}x{64 + index * 16},CODECS=\"avc1.42001e,mp4a.40.2\"\n{index}/video.m3u8\n"))),
            "application/vnd.apple.mpegurl"));
        server.MapGet("/variants/{index:int}/video.m3u8", async (int index, HttpContext http) =>
        {
            variants.Enqueue(index);
            if (index == 0) return Results.NotFound();
            if (index == 1) await Task.Delay(350, http.RequestAborted);
            return Results.Text("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n#EXTINF:0.6,\nsegment.ts\n#EXT-X-ENDLIST\n",
                "application/vnd.apple.mpegurl");
        });
        server.MapGet("/variants/{index:int}/segment.ts", () => Results.File(segment, "video/mp2t"));
        await server.StartAsync(token);
        var url = server.Urls.Single();
        var help = await expert.RunAsync("--help", version, null, token);
        Assert.True(help.Process.IsSuccess, help.Process.StandardErrorText);
        Assert.Contains("--list-formats", help.Process.StandardOutputText);
        var requestedVersion = await expert.RunAsync("--version", version, null, token);
        Assert.Equal(version, requestedVersion.Process.StandardOutputText.Trim());
        var results = new List<string>();
        foreach (var command in new[] { "--list-extractors", "--extractor-descriptions", "--list-impersonate-targets", "--ap-list-mso" })
        {
            var utility = await expert.RunAsync(command, version, null, token);
            Assert.Empty(utility.Files);
            Assert.NotEmpty(utility.Process.StandardOutputText + utility.Process.StandardErrorText);
            results.Add($"{command}: exit {utility.Process.ExitCode}");
        }
        var listing = await expert.RunAsync($"-F -- {url}/synthetic.mp4", version, null, token);
        Assert.True(listing.Process.IsSuccess, listing.Process.StandardErrorText);
        Assert.Contains("mp4", listing.Process.StandardOutputText);
        var compatibleListing = await expert.RunAsync($"--compat-options list-formats -F -- {url}/synthetic.mp4", version, null, token);
        Assert.True(compatibleListing.Process.IsSuccess, compatibleListing.Process.StandardErrorText);
        Assert.Contains("mp4", compatibleListing.Process.StandardOutputText);
        var beforeProbe = requests;
        var analyzed = await expert.RunAsync($"-J --check-all-formats -- {url}/synthetic.mp4", version, null, token);
        Assert.True(analyzed.Process.IsSuccess, analyzed.Process.StandardErrorText);
        Assert.Contains("\"id\"", analyzed.Process.StandardOutputText);
        Assert.True(requests > beforeProbe);
        Assert.Empty(analyzed.Files);
        var selectedProbe = await expert.RunAsync($"-J --check-formats -- {url}/variants/master.m3u8", version, null, token);
        Assert.True(selectedProbe.Process.IsSuccess, selectedProbe.Process.StandardErrorText);
        var selectedRequests = variants.Count;
        Assert.True(selectedRequests > 0);
        var allProbe = await expert.RunAsync($"-J --check-all-formats -- {url}/variants/master.m3u8", version, null, token);
        Assert.True(allProbe.Process.IsSuccess, allProbe.Process.StandardErrorText);
        var allVariants = variants.Skip(selectedRequests).Distinct().Order().ToArray();
        Assert.Equal(Enumerable.Range(0, 8), allVariants);
        Assert.True(variants.Count - selectedRequests > selectedRequests);
        var export = Path.Combine(root, "expert-result.txt");
        await expert.ExportAsync(export, listing with { Process = listing.Process with { StandardError = ["canary"] } }, token);
        Assert.Contains("canary", await File.ReadAllTextAsync(export, token));
        await Assert.ThrowsAsync<IOException>(() => expert.ExportAsync(export, listing, token));
        var configFile = Path.Combine(root, "report.conf");
        await File.WriteAllTextAsync(configFile, $"--print-to-file id {YtDlpExpertPolicy.ReportName}", token);
        var config = await YtDlpExpertConfiguration.PrepareAsync(configFile, $"-- {url}/synthetic.mp4", token);
        var report = await expert.RunAsync(config, version, root, token);
        Assert.True(report.Process.IsSuccess, report.Process.StandardErrorText);
        Assert.Equal("synthetic", report.Report?.Trim());
        Assert.Equal(YtDlpExpertPolicy.ReportName, Assert.Single(report.Files));
        Assert.False(File.Exists(Path.Combine(root, YtDlpExpertPolicy.ReportName)));
        await File.WriteAllTextAsync(configFile, "--print title", token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => expert.RunAsync(config, version, root, token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => expert.RunAsync($"-F -- {url}/synthetic.mp4", version,
            null, token, enableDeno: true));

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        var pending = expert.RunAsync($"-J -- {url}/stall.mp4", version, null, cancel.Token);
        try { await stalled.Task.WaitAsync(TimeSpan.FromSeconds(12), token); }
        finally { cancel.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(services.Queue.Snapshot());
        Assert.Empty(services.History.Snapshot());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-cli")));
        Directory.CreateDirectory(evidence);
        await File.WriteAllLinesAsync(Path.Combine(evidence, $"expert-{version}.txt"),
            [.. results, $"Requests with all-format probing of one source format: {requests - beforeProbe}",
                $"Single-format probe milliseconds: {analyzed.Process.Duration.TotalMilliseconds:F0}",
                $"Eight HLS variants: selected {selectedRequests} playlist requests in {selectedProbe.Process.Duration.TotalMilliseconds:F0} ms.",
                $"Eight HLS variants: all {variants.Count - selectedRequests} playlist requests in {allProbe.Process.Duration.TotalMilliseconds:F0} ms. Includes a 404 and 350 ms delay.",
                "Explicit cancellation reached an active request. Queue and History remained empty."], token);
        await services.ShutdownAsync();
    }
}
