using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("history", false)]
    [InlineData("history", true)]
    [InlineData("archive", true)]
    [InlineData("queue", true)]
    [Trait("Fixture", "Stage3EDurability")]
    public async Task PublishedArtifactReplaysCompletionAfterPersistenceFault(string point, bool archived)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = limit.Token;
        var profile = AppPaths.Create(Path.Combine(root, "profile"));
        await SaveCustomToolSettingsAsync(profile);
        var logger = new NullAppLogger();
        var workspace = Directory.CreateDirectory(Path.Combine(root, "workspace")).FullName;
        var destination = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        var source = Path.Combine(workspace, "verified.mp4");
        await File.WriteAllTextAsync(source, "verified publication bytes", token);
        var identity = new DownloadArchiveIdentity("youtube", "Synthetic");
        var item = DownloadPreparation.PrepareVideo(new() { Id = identity.MediaId, Title = "Synthetic",
                WebpageUrl = "https://example.invalid/synthetic" }, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(YtDlpFormatMode.Native, "b", Output: new(), Workflow: archived
                ? new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain)) : null), hasExplicitMedia: true);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, new("", Guid.Empty));
        var store = new QueuePersistenceService(profile, logger);
        await store.SaveAsync([item], token);
        var receipt = archived ? new DownloadArchiveReceipt("fixture", identity, item.Id) : null;
        var published = Assert.Single(await new DownloadArtifactPublisher(profile, null).PublishAsync(item, workspace, destination,
            "verified.mp4", [new(DownloadArtifactKind.PrimaryMedia, "mp4", source, true)], false, FileConflictBehavior.Fail, token, receipt));
        File.Move(source, Path.Combine(workspace, "retained.mp4"));
        using (var first = AppServices.Create(profile, deferWorkStart: true))
        {
            var obstacle = point switch
            {
                "history" => profile.HistoryFile,
                "archive" => Path.Combine(profile.RootDirectory, "download-archives", "fixture.json"),
                _ => null
            };
            if (obstacle is not null) Directory.CreateDirectory(obstacle);
            var failure = await Record.ExceptionAsync(() => Executor(first).ExecuteAsync(item, (_, _) =>
                throw new IOException("Injected queue checkpoint fault."), token));
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
            if (point == "queue") Assert.Equal("Injected queue checkpoint fault.", failure!.Message);
            else Assert.NotEqual("Injected queue checkpoint fault.", failure!.Message);
            if (obstacle is not null) Directory.Move(obstacle, Path.Combine(root, "retained-obstacle"));
            Assert.Equal(point == "history" ? 0 : 1, first.History.Snapshot().Count);
            Assert.Equal(point == "queue", await first.Archives.ContainsAsync("fixture", identity, token));
            await first.ShutdownAsync();
        }

        using var reopened = AppServices.Create(profile, deferWorkStart: true);
        var restored = Assert.Single(reopened.Queue.Snapshot());
        Assert.Equal(item.JobSessionId, restored.JobSessionId);
        var executor = Executor(reopened);
        await executor.ExecuteAsync(restored, (change, _) => change(restored), token);
        await store.SaveAsync([restored], token);
        await executor.ExecuteAsync(restored, (change, _) => change(restored), token);
        Assert.Equal(DownloadStatus.Completed, restored.Status);
        Assert.Equal(published.Path, restored.FinalFile);
        Assert.Equal("verified publication bytes", await File.ReadAllTextAsync(restored.FinalFile!, token));
        Assert.Single(Directory.GetFiles(destination));
        Assert.Single(reopened.History.Snapshot(), row => row.QueueItemId == item.Id && row.FinalPath == restored.FinalFile);
        Assert.Equal(archived ? 1 : 0, (await reopened.Archives.SearchAsync("fixture", "", 10, token)).Count);
        await reopened.ShutdownAsync();

        DownloadJobExecutor Executor(AppServices services)
        {
            var process = new AsyncProcessRunner(logger);
            return new(profile, services.Settings, new(process, services.Tools, logger), services.Metadata,
                new(process, services.Tools, logger), services.History, logger);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [Trait("Fixture", "Stage3EDurability")]
    public async Task SnapshotSchemaReopensWithOriginalPolicy(int version)
    {
        YtDlpMediaIntent? media = version switch
        {
            1 => null,
            2 => new(YtDlpFormatMode.Native, "b"),
            3 => new(YtDlpFormatMode.Native, "b", Recode: YtDlpMediaContainer.Webm),
            4 => new(Output: new(Thumbnail: true)),
            5 => new(Postprocess: new(EmbedMetadata: true)),
            6 => new(Workflow: new(Transfer: new(Continue: true))),
            7 => new(Workflow: new(ScopedMedia: new(YtDlpFixup.Warn))),
            8 => new(Output: new(Thumbnail: true, ThumbnailFormat: YtDlpThumbnailFormat.Webp)),
            9 => new(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a) { KeepVideo = false },
            _ => throw new ArgumentOutOfRangeException(nameof(version))
        };
        var legacy = new LegacyYtDlpConfiguration("", Guid.Empty);
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        var store = new QueuePersistenceService(paths, new NullAppLogger());
        var item = new DownloadQueueItem
        {
            SourceUrl = "https://example.invalid/media",
            YtDlpOptionSnapshot = YtDlpJobOptions.Capture(new(), YtDlpConfigurationLevel.Job, legacy, media)
        };
        await store.SaveAsync([item]);
        var reopened = Assert.Single(await new QueuePersistenceService(paths, new NullAppLogger()).LoadAsync());
        var result = Assert.IsType<YtDlpJobSnapshot>(YtDlpJobOptions.Read(reopened, legacy));
        Assert.Equal(version, result.SchemaVersion);
        Assert.Equal(media, result.Media);
    }
}
