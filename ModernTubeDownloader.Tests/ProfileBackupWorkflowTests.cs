using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ProfileBackupSurvivesActualShutdownAndReopensWithoutStartingWork(bool settings, bool jobs)
    {
        var source = AppPaths.Create(Path.Combine(root, "profile-backup-source"));
        var target = AppPaths.Create(Path.Combine(root, "profile-backup-target"));
        await SaveCustomToolSettingsAsync(source);
        await SaveCustomToolSettingsAsync(target);
        var job = new DownloadQueueItem { SourceUrl = "https://www.youtube.com/watch?v=AbC12345789", Title = "paused" };
        await new QueuePersistenceService(source, new NullAppLogger()).SaveAsync([job]);
        await new LiveSessionPersistenceService(source, new NullAppLogger()).SaveAsync([
            new LiveSession { State = LiveSessionState.Pending, SourceUrl = "https://www.youtube.com/live/AbC12345789" }]);
        var saved = new SavedListSource(Guid.NewGuid(), "https://www.youtube.com/playlist?list=PLabcdefghij", "test",
            new(Enabled: true)) { Current = [], Revision = Guid.NewGuid(), NextAttempt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        await SavedListService.WriteDocumentAsync(source, new(1, [saved]));
        ProfileBackupResult backup;
        using (var app = AppServices.Create(source, deferWorkStart: true))
        {
            try
            {
                app.Settings.Current.Language = "pl";
                await app.Settings.SaveAsync();
                backup = await app.Backups.CreateAsync(new(Path.Combine(root, "profile-backups"), ProfileCategory.All));
            }
            finally { await app.ShutdownAsync(); }
        }
        using (var app = AppServices.Create(target, deferWorkStart: true))
        {
            try
            {
                app.Settings.Current.Language = "en";
                app.Settings.Current.AutoResumeAfterRestart = true;
                app.Settings.Current.AutoResumeLiveAfterRestart = true;
                await app.Settings.SaveAsync();
                var categories = !settings ? ProfileCategory.All & ~ProfileCategory.Settings :
                    jobs ? ProfileCategory.All : ProfileCategory.Settings;
                var review = await app.Backups.PreviewAsync(backup.Path, categories);
                Assert.True(review.CanRestore);
                await app.Backups.PrepareAsync(review, true);
                Assert.Empty(app.Queue.Snapshot());
            }
            finally { await app.ShutdownAsync(); }
        }
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var requests = new ProfileBackupRequestProbe();
            using var app = AppServices.CreateCore(target, new HttpClient(requests), null, null, null, false,
                Theming.AppBranding.Version, ytDlpInvocations: requests, savedListReader: (_, _, _, _) =>
                {
                    Interlocked.Increment(ref requests.ProviderCalls);
                    throw new InvalidOperationException();
                });
            try
            {
                Assert.Equal(ProfileRestoreStatus.Restored, app.Backups.Restore.Status);
                Assert.Equal(settings ? "pl" : "en", app.Settings.Current.Language);
                Assert.Equal(CoreTests.FakeToolPath(), app.Settings.Current.CustomYtDlpPath);
                if (jobs)
                {
                    Assert.Equal(DownloadStatus.Cancelled, Assert.Single(app.Queue.Snapshot()).Status);
                    Assert.Equal(LiveSessionState.Cancelled, Assert.Single(app.Live.Snapshot()).State);
                    Assert.False(Assert.Single(await app.SavedLists.ReadAsync()).IsWatching);
                }
                else
                {
                    Assert.Empty(app.Queue.Snapshot());
                    Assert.Empty(app.Live.Snapshot());
                    Assert.Empty(await app.SavedLists.ReadAsync());
                }
                Assert.Equal(0, app.Processor.ActiveCount);
                Assert.Empty(app.History.Snapshot());
            }
            finally { await app.ShutdownAsync(); }
            Assert.Equal(0, requests.ProviderCalls);
        }
    }

    private sealed class ProfileBackupRequestProbe : HttpMessageHandler, IProcessRunner
    {
        internal int ProviderCalls;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref ProviderCalls);
            throw new InvalidOperationException();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host is "youtube.com" or "www.youtube.com" or "vimeo.com")
                Interlocked.Increment(ref ProviderCalls);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }
}
