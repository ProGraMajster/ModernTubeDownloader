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
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3FKeepVideo")]
    public async Task RequiredOriginalSurvivesCancellationOrInsufficientDestinationSpace(bool cancel)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3F_EVIDENCE") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var directory = Directory.CreateDirectory(Path.Combine(evidence, $"keep-{(cancel ? "cancel" : "space")}-{Guid.NewGuid():N}")).FullName;
        var logger = new NullAppLogger();
        var source = Path.Combine(directory, "fixture.mp4");
        var process = new AsyncProcessRunner(logger);
        var generated = await process.RunAsync(new(Tool("FFMPEG"),
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=96x64:r=10:d=1",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=1", "-threads", "1",
                "-c:v", "libx264", "-c:a", "aac", "-movflags", "faststart", source]), limit.Token);
        Assert.True(generated.IsSuccess, generated.StandardErrorText);

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/fixture.mp4", () => Results.File(source, "video/mp4"));
        await server.StartAsync(limit.Token);
        var paths = AppPaths.Create(Path.Combine(directory, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync(limit.Token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Tool("YTDLP");
        settings.Current.CustomFfmpegPath = Tool("FFMPEG");
        settings.Current.CustomFfprobePath = Tool("FFPROBE");
        settings.Current.CustomDenoPath = Tool("DENO");
        settings.Current.TemporaryDirectory = Path.Combine(directory, "work");
        var output = settings.Current.FinalOutputDirectory = Path.Combine(directory, "output");
        var sourceBytes = new FileInfo(source).Length;
        var storage = new QueueStorageSafety(new DestinationBudget(output, cancel ? long.MaxValue : 67_108_864 + sourceBytes));
        await settings.SaveAsync(limit.Token);

        using var services = AppServices.Create(paths, deferWorkStart: true);
        await services.Tools.Initialization.WaitAsync(limit.Token);
        var executor = new DownloadJobExecutor(paths, services.Settings, new(process, services.Tools, logger), services.Metadata,
            new(process, services.Tools, logger), services.History, logger, storage);
        var media = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a) { KeepVideo = true };
        var item = DownloadPreparation.PrepareVideo(new() { Id = "fixture", Title = "fixture",
            WebpageUrl = $"{server.Urls.Single()}/fixture.mp4" }, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: media, hasExplicitMedia: true);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, settings.Current.LegacyArguments);
        var failure = await Record.ExceptionAsync(() => executor.ExecuteAsync(item, (update, _) =>
        {
            update(item);
            if (cancel && item.Status == DownloadStatus.Finalizing) operation.Cancel();
        }, operation.Token));
        if (cancel) Assert.IsAssignableFrom<OperationCanceledException>(failure);
        else
        {
            Assert.IsType<StorageSpaceException>(failure);
            Assert.Equal(StorageFailureKind.InsufficientSpace, storage.State.Kind);
        }
        Assert.Empty(Directory.GetFiles(output));
        Assert.Empty(services.History.Snapshot());
        var retained = Assert.Single(Directory.GetFiles(settings.Current.TemporaryDirectory, "*.mp4", SearchOption.AllDirectories));
        var expected = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(source, limit.Token)));
        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(retained, limit.Token))));
        await services.ShutdownAsync();
        await File.WriteAllTextAsync(Path.Combine(directory, "evidence.txt"), $"Failure={failure!.GetType().Name}; retained SHA-256={expected}.", limit.Token);

        string Tool(string kind) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + kind));
    }

    private sealed class DestinationBudget(string output, long bytes) : IQueueStorageProbe
    {
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string directory) => directory == output ? bytes : null;
    }
}
