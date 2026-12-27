using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("intact")]
    [InlineData("missing")]
    [InlineData("changed")]
    [InlineData("sameBytesDifferentFile")]
    [InlineData("invalidReceipt")]
    [InlineData("otherSource")]
    [InlineData("otherRange")]
    [InlineData("missingReceipt")]
    public async Task OrdinaryVodRetryRequiresOriginalPublication(string scenario)
    {
        var paths = AppPaths.Create(root);
        await SaveCustomToolSettingsAsync(paths);
        var destination = Path.Combine(root, "output");
        var store = new QueuePersistenceService(paths, new NullAppLogger());
        DownloadQueueItem interrupted;
        string original;
        DateTimeOffset completedAt;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            await app.Tools.Initialization;
            var settings = app.Settings.Current;
            settings.TemporaryDirectory = Path.Combine(root, "work");
            settings.FinalOutputDirectory = destination;
            settings.AutoResumeAfterRestart = false;
            settings.SaveMetadataJsonSidecar = false;
            settings.OverwriteExistingFiles = true;
            await app.Settings.SaveAsync();
            var metadata = await app.Metadata.AnalyzeLocalAsync("https://example.test/legacy");
            var preset = QualityPreset.Find("best");
            var item = DownloadQueueItem.FromMetadata(metadata, preset, FormatSelector.Select(metadata, preset));
            Assert.Null(item.MediaIntent);
            app.Queue.Add(item);
            await app.Queue.SaveAsync();
            interrupted = Assert.Single(await store.LoadAsync());
            interrupted.Status = DownloadStatus.Finalizing;
            await app.StartWorkAsync();
            var completed = await WaitForTerminalStateAsync(app.Queue, item.Id, TimeSpan.FromSeconds(20));
            Assert.Equal(DownloadStatus.Completed, completed.Status);
            original = Assert.IsType<string>(completed.FinalFile);
            await app.ShutdownAsync();
            completedAt = Assert.Single(app.History.Snapshot()).CompletedAt;
        }

        // Recreate a durable History write followed by a lost terminal queue write.
        var retained = original + ".retained";
        var firstId = PublicationFileIdentity.Read(original);
        Assert.NotNull(firstId);
        switch (scenario)
        {
            case "missing": File.Move(original, retained); break;
            case "changed": await File.AppendAllTextAsync(original, "changed"); break;
            case "sameBytesDifferentFile":
                File.Move(original, retained);
                File.Copy(retained, original);
                Assert.NotEqual(firstId, PublicationFileIdentity.Read(original));
                break;
            case "invalidReceipt":
                var folder = Directory.CreateDirectory(Path.Combine(root, "publications"));
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, $"{interrupted.Id:N}-{interrupted.JobSessionId:N}.json"), "null");
                break;
            case "missingReceipt":
                var path = Path.Combine(root, "publications", $"{interrupted.Id:N}-{interrupted.JobSessionId:N}.json");
                if (File.Exists(path)) File.Move(path, path + ".retained");
                interrupted.Status = DownloadStatus.Waiting; // History is the only remaining witness.
                break;
            case "otherRange": interrupted.RequestedRange = new(MediaRangeMode.Custom, TimeSpan.FromSeconds(1)); break;
            case "otherSource": interrupted.SourceUrl = "https://example.test/other"; break;
        }
        var expected = File.Exists(original) ? await File.ReadAllBytesAsync(original) : null;
        var expectedId = File.Exists(original) ? PublicationFileIdentity.Read(original) : null;
        await store.SaveAsync([interrupted]);
        for (var restart = 0; restart < 2; restart++)
        {
            using var app = AppServices.Create(paths, deferWorkStart: true);
            await app.Tools.Initialization;
            Assert.Equal(DownloadStatus.Interrupted, app.Queue.Find(interrupted.Id)!.Status);
            if (restart == 1)
            {
                Assert.True(app.Queue.Retry(interrupted.Id));
                await app.StartWorkAsync();
                var result = await WaitForTerminalStateAsync(app.Queue, interrupted.Id, TimeSpan.FromSeconds(20));
                Assert.Equal(scenario == "intact" ? DownloadStatus.Completed : DownloadStatus.Failed, result.Status);
                if (scenario == "intact")
                {
                    Assert.Equal(original, result.FinalFile);
                    Assert.False(app.Queue.Retry(result.Id));
                }
                else
                {
                    Assert.Equal(1, result.AttemptCount);
                    Assert.Contains(result.FailureMessageKey, new[] { "OutputOptions.InvalidJournal", "OutputOptions.InvalidArtifact" });
                }
            }
            await app.ShutdownAsync();
            var history = Assert.Single(app.History.Snapshot());
            Assert.Equal(completedAt, history.CompletedAt);
            Assert.Equal(original, history.FinalPath);
            Assert.Equal(expected is null ? 0 : 1, Directory.GetFiles(destination, "*.mp4").Length);
            if (expected is not null)
            {
                Assert.Equal(expectedId, PublicationFileIdentity.Read(original));
                Assert.Equal(expected, await File.ReadAllBytesAsync(original));
            }
            if (scenario is "missing" or "sameBytesDifferentFile")
                Assert.Equal(firstId, PublicationFileIdentity.Read(retained));
        }
    }

    [Fact]
    public async Task OrdinaryVodRetryWithoutLegacyReceiptStopsEvenWhenAutomaticResumeIsEnabled()
    {
        var paths = AppPaths.Create(root);
        await SaveCustomToolSettingsAsync(paths);
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        settings.Current.AutoResumeAfterRestart = true;
        settings.Current.TemporaryDirectory = Path.Combine(root, "work");
        settings.Current.FinalOutputDirectory = Directory.CreateDirectory(Path.Combine(root, "out")).FullName;
        await settings.SaveAsync();
        var job = new DownloadQueueItem
        {
            Status = DownloadStatus.Finalizing, ProgressPercent = 99, VideoId = "sample123",
            SourceUrl = "https://example.test/legacy", QualityPresetId = "best"
        };
        var file = Path.Combine(settings.Current.FinalOutputDirectory, "Integration Sample [sample123].mp4");
        await File.WriteAllTextAsync(file, "unowned");
        await new QueuePersistenceService(paths, new NullAppLogger()).SaveAsync([job]);
        for (var restart = 0; restart < 2; restart++)
        {
            using var app = AppServices.Create(paths, deferWorkStart: true);
            await app.Tools.Initialization;
            var pending = Assert.Single(app.Queue.Snapshot());
            Assert.Equal(DownloadStatus.Interrupted, pending.Status);
            Assert.Equal("OutputOptions.InvalidJournal", pending.FailureMessageKey);
            if (restart == 1)
            {
                Assert.True(app.Queue.Retry(job.Id));
                await app.StartWorkAsync();
                var result = await WaitForTerminalStateAsync(app.Queue, job.Id, TimeSpan.FromSeconds(15));
                Assert.Equal(DownloadStatus.Failed, result.Status);
                Assert.Equal("OutputOptions.InvalidJournal", result.FailureMessageKey);
            }
            await app.ShutdownAsync();
            Assert.Empty(app.History.Snapshot());
            Assert.Equal(file, Assert.Single(Directory.GetFiles(settings.Current.FinalOutputDirectory)));
            Assert.Equal("unowned", await File.ReadAllTextAsync(file));
        }
    }
}
