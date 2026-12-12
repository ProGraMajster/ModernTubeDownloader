using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed class YtDlpStage2BTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mtd-stage2b-" + Guid.NewGuid().ToString("N"));
    private readonly IAppLogger logger = new NullAppLogger();

    [Fact]
    public async Task CheckpointAndRetryRetainIntentAndRejectAChangedLegacyConfiguration()
    {
        var paths = AppPaths.Create(root);
        paths.EnsureCreated();
        var settings = new SettingsService(paths, logger);
        await settings.LoadAsync();
        settings.Current.CustomYtDlpArguments = "--add-headers X-Sample:private-value";
        await settings.SaveAsync();
        var store = new QueuePersistenceService(paths, logger);
        var legacy = new DownloadQueueItem { VideoId = "release-1.4.1" };
        var future = new DownloadQueueItem
        {
            VideoId = "future", YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(new { schemaVersion = 2, sample = "opaque" })
        };
        await store.SaveAsync([legacy, future]);
        var queue = new DownloadQueueService(store, logger, settings);
        await queue.LoadAsync();
        var item = new DownloadQueueItem
        {
            SourceUrl = "https://example.test/clip?signature=private-url",
            SubtitleOptions = new() { Enabled = true, Source = SubtitleSource.Manual, Languages = ["en"] },
            SubtitleProvenance = YtDlpConfigurationLevel.Preset
        };
        queue.Add(item);
        var original = item.YtDlpOptionSnapshot!.Value;
        Assert.DoesNotContain("private-value", original.GetRawText());
        Assert.DoesNotContain("private-url", original.GetRawText());
        item.SubtitleOptions.Languages[0] = "pl"; // Legacy mutable projection, not the snapshot.
        queue.Update(item.Id, row => row.Status = DownloadStatus.Cancelled, persist: true);
        await queue.SaveAsync();

        var reopenedSettings = new SettingsService(paths, logger);
        await reopenedSettings.LoadAsync();
        reopenedSettings.Current.SubtitleDefaults.Enabled = false;
        var reopened = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger, reopenedSettings);
        await reopened.LoadAsync();
        Assert.True(reopened.Retry(item.Id));
        var restored = reopened.Find(item.Id)!;
        var profile = reopenedSettings.Current.LegacyArguments;
        var snapshot = Assert.IsType<YtDlpJobSnapshot>(YtDlpJobOptions.Read(restored, profile));
        Assert.Equal(YtDlpConfigurationLevel.Preset, snapshot.SubtitleProvenance);
        Assert.Equal("en", Assert.Single(snapshot.Subtitles.Languages));
        Assert.Null(YtDlpJobOptions.Read(reopened.Find(legacy.Id)!, profile));
        Assert.True(JsonElement.DeepEquals(original, restored.YtDlpOptionSnapshot!.Value));
        var futureItem = reopened.Find(future.Id)!;
        Assert.Equal("opaque", futureItem.YtDlpOptionSnapshot!.Value.GetProperty("sample").GetString());
        Assert.Equal(YtDlpJobOptionError.SnapshotUnsupported,
            Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(futureItem, profile)).Reason);

        reopenedSettings.Current.CustomYtDlpArguments = "--retries 4";
        var error = Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(restored, reopenedSettings.Current.LegacyArguments));
        Assert.Equal(YtDlpJobOptionError.LegacyChanged, error.Reason);
        Assert.False(DownloadFailureClassifier.Classify(error).Retryable);
        await reopened.SaveAsync();
    }

    [Fact]
    public async Task ExecutableInspectionCachesTheLeasedFileAndInvalidatesAfterReplacement()
    {
        Directory.CreateDirectory(root);
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "ModernTubeDownloader.FakeTool*"))
            File.Copy(source, Path.Combine(root, Path.GetFileName(source)));
        var path = Path.Combine(root, Path.GetFileName(CoreTests.FakeToolPath()));
        await using var lease = new ToolUsageLease(ExternalToolKind.YtDlp, path, null,
            () => ValueTask.CompletedTask, "stale-cache-version", managed: false);
        var verifier = new YtDlpRuntimeVerifier(new AsyncProcessRunner(logger));
        YtDlpRuntimeEvidence first;
        await using (var file = YtDlpRuntimeVerifier.OpenLeasedExecutable(lease))
        {
            first = await verifier.InspectAsync(lease, file, CancellationToken.None);
            Assert.Equal("2026.08.30-test", first.Identity.Version);
            Assert.Equal(YtDlpReviewStatus.Custom, first.Status);
            Assert.Contains("--write-subs", first.AdvertisedOptions);
            Assert.Throws<IOException>(() => File.Move(path, path + ".blocked"));
        }
        await using (var unchanged = YtDlpRuntimeVerifier.OpenLeasedExecutable(lease))
            Assert.Same(first, await verifier.InspectAsync(lease, unchanged, CancellationToken.None));

        File.Move(path, path + ".previous");
        File.Copy(path + ".previous", path);
        await File.AppendAllTextAsync(path, "fixture replacement");
        YtDlpRuntimeEvidence second;
        await using (var replacement = YtDlpRuntimeVerifier.OpenLeasedExecutable(lease))
            second = await verifier.InspectAsync(lease, replacement, CancellationToken.None);
        Assert.NotEqual(first.Identity.Sha256, second.Identity.Sha256);
        // Write within the existing PE overlay so the executable ID and length stay the same.
        await using (var writer = File.OpenWrite(path))
        {
            writer.Seek(-1, SeekOrigin.End);
            writer.WriteByte(0);
        }
        await using var modified = YtDlpRuntimeVerifier.OpenLeasedExecutable(lease);
        Assert.NotEqual(second.Identity.Sha256, (await verifier.InspectAsync(lease, modified, CancellationToken.None)).Identity.Sha256);
    }

    [Fact]
    public async Task FallbackOnlyEmitsAdvertisedHistoricalOptionsAndManagedArgumentsStayProtected()
    {
        const YtDlpToolRequirement tools = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript | YtDlpToolRequirement.Ffmpeg;
        var identity = new YtDlpRuntimeIdentity("2027.1.1", "fixture", new string('a', 64));
        Assert.Equal(YtDlpReviewStatus.Newer, YtDlpRuntimeVerifier.Classify(identity.Version, identity.Sha256, true));
        Assert.Equal(YtDlpReviewStatus.Older, YtDlpRuntimeVerifier.Classify("2025.9.9", identity.Sha256, true));
        Assert.Equal(YtDlpReviewStatus.UnreviewedBuild, YtDlpRuntimeVerifier.Classify(YtDlpSubtitlePolicy.Version, identity.Sha256, true));
        Assert.Equal(YtDlpReviewStatus.Reviewed, YtDlpRuntimeVerifier.Classify(YtDlpSubtitlePolicy.Version,
            YtDlpSubtitlePolicy.WindowsX64Sha256, false));
        var intent = YtDlpSubtitlePolicy.Capture(new()
        {
            Enabled = true, Source = SubtitleSource.Automatic, Languages = ["en"], Format = SubtitleFormat.Vtt
        }, YtDlpConfigurationLevel.Job, Guid.Empty, false);
        var fallback = new YtDlpRuntimeEvidence(identity, YtDlpReviewStatus.Newer,
            new HashSet<string> { "--write-auto-subs", "--sub-langs", "--sub-format", "--convert-subs" });
        Assert.Equal(["--write-auto-subs", "--sub-langs", "en", "--sub-format", "vtt/best", "--convert-subs", "vtt"],
            YtDlpInvocationComposer.SubtitleArguments(new(intent, "vtt"), fallback, tools));
        Assert.Equal(YtDlpJobOptionError.RuntimeUnsupported, Assert.Throws<YtDlpJobOptionException>(() =>
            YtDlpInvocationComposer.SubtitleArguments(new(intent, "vtt"), fallback with { AdvertisedOptions = new HashSet<string>() }, tools)).Reason);
        Assert.Equal(YtDlpJobOptionError.ComponentsUnavailable, Assert.Throws<YtDlpJobOptionException>(() =>
            YtDlpInvocationComposer.SubtitleArguments(new(intent, "vtt"), fallback, YtDlpToolRequirement.YtDlp)).Reason);
        var reviewed = fallback with { Status = YtDlpReviewStatus.Reviewed,
            AdvertisedOptions = YtDlpSubtitlePolicy.Catalog.Options.Select(option => option.Name).ToHashSet() };
        Assert.Contains("--no-write-subs", YtDlpInvocationComposer.SubtitleArguments(new(intent, "vtt"), reviewed, tools));
        const string url = "https://example.test/video";
        var runner = new YtDlpProcessRunner(new AsyncProcessRunner(logger), null!, logger);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunManagedAsync(YtDlpOperationContract.For(YtDlpOperation.Metadata),
            url, ["--", url], subtitles: new(intent, "vtt")));
        Assert.Throws<CustomArgumentException>(() => YtDlpInvocationComposer.Compose([], "--write-srt", [], url));
        Assert.Throws<CustomArgumentException>(() => YtDlpInvocationComposer.Compose([], "--all-subs", [], url));
    }

    [Fact]
    public void MigrationReviewMapsBoundedValuesAndKeepsConflictsAndPrivateValuesOutOfDiagnostics()
    {
        var review = CommandLineArgumentTokenizer.ReviewForMigration(
            "-R=ignored --retries 3 --concurrent-fragments=4 --add-headers X-Fixture:private-value");
        Assert.Null(review.BlockReason);
        Assert.Equal(["--retries"], review.Conflicts);
        Assert.Equal(2, review.RetainedOptions);
        var candidate = Assert.Single(review.Candidates);
        Assert.Equal("--concurrent-fragments", candidate.Spelling);
        Assert.Equal(4, Assert.IsType<YtDlpArgument.Integer>(candidate.Arguments[0]).Value);
        Assert.DoesNotContain("private-value", review.ToString());
        var blocked = CommandLineArgumentTokenizer.ReviewForMigration("--add-headers Authorization:private-token");
        Assert.Equal("credential-header", blocked.BlockReason);
        Assert.DoesNotContain("private-token", blocked.ToString());
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
