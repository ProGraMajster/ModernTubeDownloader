using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3CRuntime")]
    public async Task RuntimeLeaseChoosesNewestReviewedRetainedBuildAndFallsBackAfterReplacement()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3C_OLD") is not { Length: > 0 } old ||
            Environment.GetEnvironmentVariable("MTD_STAGE3C_NEW") is not { Length: > 0 } current) return;
        var logger = new NullAppLogger();
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync();
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Path.Combine(AppContext.BaseDirectory, "ModernTubeDownloader.FakeTool.exe");
        settings.Current.CustomFfmpegPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG");
        settings.Current.CustomFfprobePath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE");
        settings.Current.CustomDenoPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO");
        await settings.SaveAsync();

        var state = new ToolManagerState();
        var releases = YtDlpReviewedReleases.Windows.OrderBy(release => release.Version).ToArray();
        foreach (var (source, release) in new[] { (old, releases[0]), (current, releases[1]) })
        {
            var folder = Path.Combine("yt-dlp", "versions", release.Version + "-" + release.Sha256);
            var relative = Path.Combine(folder, "yt-dlp.exe");
            var path = Path.Combine(paths.ToolsDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(source, path);
            state.ManagedVersions[folder] = new(ExternalToolKind.YtDlp,
                new ToolInstallationState { ExecutableRelativePath = relative, Version = release.Version, Sha256 = release.Sha256 }, new([], []));
        }
        await AtomicJsonFile.WriteAsync(paths.ToolStateFile, state);
        using var services = AppServices.Create(paths);
        try
        {
            var verifier = new YtDlpRuntimeVerifier(new AsyncProcessRunner(logger));
            string path;
            await using (var lease = await services.Tools.AcquireReviewedYtDlpAsync(YtDlpMediaPolicy.Id, verifier, CancellationToken.None))
            {
                Assert.NotNull(lease);
                Assert.Equal(releases[1].Version, lease.RuntimeEvidence!.Identity.Version);
                path = lease.ExecutablePath;
                Assert.Throws<IOException>(() => File.OpenWrite(path));
            }
            await File.AppendAllTextAsync(path, "replacement canary");
            await using var fallback = await services.Tools.AcquireReviewedYtDlpAsync(YtDlpMediaPolicy.Id, verifier, CancellationToken.None);
            Assert.NotNull(fallback);
            Assert.Equal(releases[0].Version, fallback.RuntimeEvidence!.Identity.Version);
            Assert.Null(await services.Tools.AcquireReviewedYtDlpAsync("unregistered-policy", verifier, CancellationToken.None));
        }
        finally { await services.ShutdownAsync(); }
    }
}
