using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    public void Stage3CNetwork_RejectsSecretsAndKeepsPacingInItsOperation()
    {
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(new(Proxy: YtDlpProxyMode.Explicit,
            ProxyEndpoint: "http://name:secret@localhost:8080", WithoutCredentials: true)));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(new(Proxy: YtDlpProxyMode.Explicit,
            ProxyEndpoint: "https://localhost:8443")));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(new(AcceptLanguage: "en\r\nAuthorization: canary")));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(new(IpFamily: YtDlpIpFamily.IPv6, SourceAddress: "127.0.0.1")));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(new(MaxSleepDownload: 10)));
        var network = new YtDlpNetworkIntent(Proxy: YtDlpProxyMode.Direct, SocketTimeout: 5, SleepDownload: 1.5m,
            SleepSubtitles: 2, WithoutCredentials: true, Extractor: YtDlpExtractorProfile.Generic);
        Assert.True(CommandLineArgumentTokenizer.UsesMediaOptions("-4 --proxy http://localhost", workflow: new(Network: network)));
        Assert.Equal("managed:--no-check-certificates", Assert.Throws<CustomArgumentException>(() =>
            CommandLineArgumentTokenizer.UsesMediaOptions("--no-check-certificates", workflow: new(Network: network))).Reason);
        var download = YtDlpNetworkPolicy.Arguments(network, YtDlpOperation.Vod);
        Assert.Contains("--sleep-interval", download);
        Assert.DoesNotContain("--sleep-subtitles", download);
        var subtitles = YtDlpNetworkPolicy.Arguments(network, YtDlpOperation.Subtitles);
        Assert.Contains("--sleep-subtitles", subtitles);
        Assert.DoesNotContain("--sleep-interval", subtitles);
        Assert.Contains("--no-cookies-from-browser", subtitles);
    }

    [Fact]
    [Trait("Fixture", "Stage3CRealNetwork")]
    public async Task Stage3CNetwork_RealProxyAndDirectJobUseProfileWithoutReadingCookieFile()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3C_NETWORK_EVIDENCE") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = limit.Token;
        var logger = new NullAppLogger();
        var process = new AsyncProcessRunner(logger);
        string Tool(string variable) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + variable));
        Directory.CreateDirectory(root);
        var sample = Path.Combine(root, "fixture.mp4");
        var generated = await process.RunAsync(new(Tool("FFMPEG"),
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=96x64:r=10:d=1", "-c:v", "libx264", sample]), token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);

        var requests = new ConcurrentQueue<(string Host, string Language, string Cookie)>();
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/fixture.mp4", (HttpContext http) =>
        {
            requests.Enqueue((http.Request.Host.Host, http.Request.Headers.AcceptLanguage.ToString(), http.Request.Headers.Cookie.ToString()));
            return Results.File(sample, "video/mp4", enableRangeProcessing: true);
        });
        var stalledRequests = 0;
        server.MapGet("/stall.mp4", async (HttpContext http) =>
        {
            Interlocked.Increment(ref stalledRequests);
            await Task.Delay(TimeSpan.FromSeconds(15), http.RequestAborted);
        });
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var paths = AppPaths.Create(Path.Combine(root, "net-profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Tool("YTDLP");
        settings.Current.CustomFfmpegPath = Tool("FFMPEG");
        settings.Current.CustomFfprobePath = Tool("FFPROBE");
        settings.Current.CustomDenoPath = Tool("DENO");
        settings.Current.CookieSource = AuthenticationSource.ManualFile;
        settings.Current.CookieFilePath = Path.Combine(root, "must-never-be-opened.txt");
        await File.WriteAllTextAsync(settings.Current.CookieFilePath, "# Netscape HTTP Cookie File\n", token);
        settings.Current.TemporaryDirectory = Path.Combine(root, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
        settings.Current.RetryFailedDownloads = true;
        await settings.SaveAsync(token);
        using var services = AppServices.Create(paths);
        await services.Tools.Initialization.WaitAsync(token);
        using var lockedCookieFile = File.Open(settings.Current.CookieFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var direct = new YtDlpNetworkIntent(Proxy: YtDlpProxyMode.Direct, SourceAddress: IPAddress.Loopback.ToString(),
            SocketTimeout: 5, AcceptLanguage: "pl-PL,en", WithoutCredentials: true, ExtractorRetries: 0,
            Extractor: YtDlpExtractorProfile.Generic);
        VideoMetadata proxied;
        try
        {
            proxied = await services.Metadata.AnalyzeJobAsync("http://fixture.invalid/fixture.mp4", "", token,
                direct with { Proxy = YtDlpProxyMode.Explicit, ProxyEndpoint = origin });
        }
        catch (ExternalProcessException error)
        {
            throw new InvalidOperationException($"Proxy requests: {requests.Count}. {error.Result?.StandardErrorText}", error);
        }
        Assert.Equal("fixture", proxied.Id);
        Assert.Contains(requests, request => request == ("fixture.invalid", "pl-PL,en", ""));
        var afterProxy = requests.Count;
        await Assert.ThrowsAsync<ExternalProcessException>(() => services.Metadata.AnalyzeJobAsync(origin + "/fixture.mp4", "", token,
            direct with { Extractor = YtDlpExtractorProfile.YouTube }));
        Assert.Equal(afterProxy, requests.Count);
        var stalled = await Assert.ThrowsAsync<ExternalProcessException>(() =>
            services.Metadata.AnalyzeJobAsync(origin + "/stall.mp4", "", token, direct with { SocketTimeout = 1 }));
        Assert.Contains("timed out", stalled.Result?.StandardErrorText ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, stalledRequests);
        var local = await services.Metadata.AnalyzeJobAsync(origin + "/fixture.mp4", "", token, direct);
        var item = DownloadPreparation.PrepareVideo(local, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(Mode: YtDlpFormatMode.Native, Format: "b", Workflow: new(Network: direct)), hasExplicitMedia: true);
        services.Queue.Add(item);
        var terminal = await WaitForTerminalStateAsync(services.Queue, item.Id, TimeSpan.FromSeconds(30));
        Assert.True(terminal.Status == DownloadStatus.Completed, terminal.FailureTechnicalSummary ?? terminal.ErrorMessage);
        Assert.Equal(1, terminal.MaximumAttempts);
        Assert.True(File.Exists(terminal.FinalFile));
        Assert.Contains(requests, request => request == ("127.0.0.1", "pl-PL,en", ""));
        Assert.All(requests, request => Assert.Empty(request.Cookie));

        var partial = DownloadPreparation.PrepareVideo(local, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(Mode: YtDlpFormatMode.Native, Format: "b", Workflow: new(Network: direct,
                Transfer: new(Continue: true, KeepFragments: true, SkipMissingFragments: true))), hasExplicitMedia: true);
        partial.OutputDirectory = Path.Combine(settings.Current.FinalOutputDirectory, "partial");
        var oldWorkspace = Path.Combine(settings.Current.TemporaryDirectory, "sessions", partial.JobSessionId.ToString("N"),
            "formats-unverified", "managed");
        Directory.CreateDirectory(oldWorkspace);
        var retained = Path.Combine(oldWorkspace, "fixture.mp4.part");
        await File.WriteAllTextAsync(retained, "different source bytes", token);
        services.Queue.Add(partial);
        var partialResult = await WaitForTerminalStateAsync(services.Queue, partial.Id, TimeSpan.FromSeconds(30));
        Assert.True(partialResult.Status == DownloadStatus.Partial, partialResult.FailureTechnicalSummary ?? partialResult.ErrorMessage);
        Assert.Equal("Transfer.PotentiallyIncomplete", partialResult.StatusMessageKey);
        Assert.True(File.Exists(partialResult.FinalFile));
        Assert.Equal("different source bytes", await File.ReadAllTextAsync(retained, token));
        Assert.Equal(await File.ReadAllBytesAsync(sample, token), await File.ReadAllBytesAsync(partialResult.FinalFile!, token));
        var binding = Assert.Single(Directory.EnumerateFiles(settings.Current.TemporaryDirectory, ".mtd-runtime", SearchOption.AllDirectories));
        await using var executable = File.OpenRead(Tool("YTDLP"));
        Assert.Equal(Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(executable, token)),
            await File.ReadAllTextAsync(binding, token));
        Assert.Contains(services.History.Snapshot(), row => row.QueueItemId == partial.Id && row.WasPartial);
        Directory.CreateDirectory(evidence);
        await File.WriteAllLinesAsync(Path.Combine(evidence, "managed-network.txt"),
            [$"Requests with typed language and no cookies={requests.Count}", "HTTP proxy metadata and Windows direct VOD queue passed.",
                "A one-second socket timeout stopped a single request to a server withholding the response.",
                $"Published bytes={new FileInfo(terminal.FinalFile!).Length}; attempts={terminal.AttemptCount}",
                "The skip-fragment policy published with partial History and a binding to the actual executable digest."], token);
    }
}
