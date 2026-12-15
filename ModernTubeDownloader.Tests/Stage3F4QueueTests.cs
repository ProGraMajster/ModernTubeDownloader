using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("missing", 0, false)]
    [InlineData("empty", 1, false)]
    [InlineData("vod", 1, false)]
    [InlineData("corrupt", 0, true)]
    [InlineData("duplicate", 1, true)]
    [InlineData("access-denied", 0, true)]
    [Trait("Fixture", "Stage3F4Queue")]
    public async Task StartupLoadsRegularQueuesOnceAndProtectsUnreadableStores(string kind, int fullReads, bool blocked)
    {
        var profile = AppPaths.Create(Path.Combine(root, "queue"));
        profile.EnsureCreated();
        var legacy = new Settings.LegacyYtDlpConfiguration("", Guid.Empty);
        var job = new DownloadQueueItem
        {
            SourceUrl = "https://example.invalid/source", RawMetadataJson = """{"formats":[{"format_id":"fixture"}]}""",
            MediaIntent = new(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a) { KeepVideo = false },
            AdditionalData = new() { ["futureQueueField"] = JsonSerializer.SerializeToElement(new { retained = 1 }) }
        };
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
        if (kind == "access-denied") Directory.CreateDirectory(profile.QueueFile);
        else if (kind == "corrupt") await File.WriteAllTextAsync(profile.QueueFile, "[{");
        else if (kind != "missing")
            await new QueuePersistenceService(profile, new NullAppLogger()).SaveAsync(kind switch
            { "duplicate" => [job, job], "vod" => [job], _ => [] });
        var original = File.Exists(profile.QueueFile) ? await File.ReadAllBytesAsync(profile.QueueFile) : null;
        for (var restart = 0; restart < 2; restart++)
        {
            var samples = new List<QueueStoreTrace.Sample>();
            QueueStoreTrace.Observer = samples.Add;
            try
            {
                using var http = new HttpClient(new QueueFixtureOffline());
                using var services = AppServices.Create(profile, http, deferWorkStart: true);
                Assert.Single(samples, sample => sample.Operation == "OpenAttempt");
                Assert.Equal(fullReads, samples.Count(sample => sample.Operation == "Deserialized"));
                Assert.Equal(blocked, services.Queue.LoadFailed);
                Assert.Equal(blocked, services.Queue.IsReadOnly);
                if (kind == "vod")
                {
                    var loaded = Assert.Single(services.Queue.Snapshot());
                    Assert.Equal(job.JobSessionId, loaded.JobSessionId);
                    Assert.Equal(job.RawMetadataJson, loaded.RawMetadataJson);
                    Assert.Equal(1, loaded.AdditionalData!["futureQueueField"].GetProperty("retained").GetInt32());
                    Assert.Equal(9, YtDlpJobOptions.Read(loaded, legacy)!.SchemaVersion);
                }
                else Assert.Empty(services.Queue.Snapshot());
                if (blocked) await Assert.ThrowsAsync<IOException>(() => services.Queue.SaveAsync());
                await services.Tools.StopAsync();
            }
            finally { QueueStoreTrace.Observer = null; }
        }
        Assert.Equal(original, File.Exists(profile.QueueFile) ? await File.ReadAllBytesAsync(profile.QueueFile) : null);
        if (kind == "access-denied") Assert.True(Directory.Exists(profile.QueueFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3F4Queue")]
    public async Task LegacyMigrationRereadsChangedQueueAndCanRecoverAfterDestinationWasSaved(bool interrupt)
    {
        var profile = AppPaths.Create(Path.Combine(root, "migration"));
        profile.EnsureCreated();
        var vod = new DownloadQueueItem { VideoId = "fixture-vod", RawMetadataJson = """{"fixture":"retained"}""" };
        var live = new DownloadQueueItem { VideoId = "fixture-live", SourceUrl = "https://example.invalid/live", LiveSession = new LiveSession() };
        await new QueuePersistenceService(profile, new NullAppLogger()).SaveAsync([vod, live]);
        var original = await File.ReadAllBytesAsync(profile.QueueFile);
        var obstruction = profile.QueueFile + ".tmp";
        if (interrupt)
        {
            Directory.CreateDirectory(obstruction);
            await ReopenAsync(2, blocked: true);
            Assert.Equal(original, await File.ReadAllBytesAsync(profile.QueueFile));
            Directory.Move(obstruction, obstruction + ".retained");
        }
        await ReopenAsync(2, blocked: false);
        var migrated = await File.ReadAllBytesAsync(profile.QueueFile);
        await ReopenAsync(1, blocked: false);
        Assert.Equal(migrated, await File.ReadAllBytesAsync(profile.QueueFile));

        async Task ReopenAsync(int expected, bool blocked)
        {
            var samples = new List<QueueStoreTrace.Sample>();
            QueueStoreTrace.Observer = samples.Add;
            try
            {
                using var http = new HttpClient(new QueueFixtureOffline());
                using var services = AppServices.Create(profile, http, deferWorkStart: true);
                Assert.Equal(expected, samples.Count(sample => sample.Operation == "Deserialized"));
                Assert.Equal(blocked, services.Queue.IsReadOnly);
                var sessions = await new LiveSessionPersistenceService(profile, new NullAppLogger()).LoadAsync();
                Assert.Equal(live.LiveSession!.Id, Assert.Single(sessions).Id);
                if (!blocked)
                {
                    var item = Assert.Single(services.Queue.Snapshot());
                    Assert.Equal(vod.Id, item.Id);
                    Assert.Equal(vod.RawMetadataJson, item.RawMetadataJson);
                }
                await services.Tools.StopAsync();
            }
            finally { QueueStoreTrace.Observer = null; }
        }
    }

    private sealed class QueueFixtureOffline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("The fixture is offline."));
    }
}
