using System.Collections.Concurrent;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class SkipImportFactAttribute : FactAttribute
{
    public SkipImportFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3P_EXPORT") is null)
            Skip = "Supply the two-row file from the Stage 3P controls run.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3P")]
    public void SourceEditOrCancelDiscardsQueuedResponse(bool edit)
    {
        using var fixture = new Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var list = new ExpertSkipList(fixture.Root, async (request, _) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return Stage3PFileTests.Respond(request);
        }, folder => folder);
        using var host = ModernFormsTestHost.Create();
        using var form = new ExpertSkipListForm(list, "2026.12.06", new("en"), null);
        host.Show(form, 700, 600);
        var body = Root(form);
        var source = Find<TextBox>(body, "SkipSource");
        Ui(host, () => source.Text = Url);
        Click(host, body, "SkipSimulate");
        Pump(host, () => entered.Task.IsCompleted);
        if (edit) Ui(host, () => source.Text = Url[..^1] + "2");
        else Click(host, body, "SkipCancel");
        release.SetResult();
        Pump(host, () => Find<Button>(body, "SkipSimulate").Enabled);
        Assert.Empty(list.Entries);
        Assert.False(Find<Button>(body, "SkipExport").Enabled);
        Assert.Equal(edit ? Url[..^1] + "2" : Url, source.Text);
    }

    private sealed class VariantRunner(Stage3OReplay replay) : IProcessRunner
    {
        internal Action? BeforeTransfer;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            if (request.Arguments.Contains("--no-simulate")) BeforeTransfer?.Invoke();
            return replay.RunAsync(request, token);
        }
    }

    [SkipImportFact]
    [Trait("Fixture", "Stage3PImport")]
    public async Task SeparateImportPreviewAndPublicationPreserveProvenanceAcrossReopens()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var token = limit.Token;
        var export = Environment.GetEnvironmentVariable("MTD_STAGE3P_EXPORT")!;
        Assert.Equal("youtube mtd3o000001\r\nyoutube mtd3o000002\r\n"u8.ToArray(), File.ReadAllBytes(export));
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "import");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        var runner = new VariantRunner(replay);
        AppServices Open() => AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: runner);
        async Task AssertOrigins(AppServices app, Guid? published = null)
        {
            var rows = await app.Archives.SearchAsync("fixture", "", 20, token);
            Assert.Equal(2, rows.Count);
            var first = Assert.Single(rows, row => row.Identity == new DownloadArchiveIdentity("youtube", Id));
            Assert.Equal(published is null ? DownloadArchiveOrigin.Imported : DownloadArchiveOrigin.VerifiedPublication, first.Origin);
            Assert.Equal(published, first.JobId);
            var second = Assert.Single(rows, row => row.Identity.MediaId == "mtd3o000002");
            Assert.Equal(DownloadArchiveOrigin.Imported, second.Origin);
            Assert.Null(second.JobId);
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
        }

        using (var app = Open())
        {
            try
            {
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
                Assert.Equal((2, 0), await app.Archives.ImportAsync("fixture", export, token));
                await AssertOrigins(app);
                Assert.Empty(app.Queue.Snapshot());
                Assert.Empty(app.History.Snapshot());
            }
            finally { await app.ShutdownAsync(); }
        }
        Guid completed;
        using (var app = Open())
        {
            try
            {
                await AssertOrigins(app);
                await app.Tools.Initialization.WaitAsync(token);
                var skip = new DownloadArchiveIntent("fixture", DownloadArchiveMode.SkipExisting);
                var again = skip with { Mode = DownloadArchiveMode.DownloadAgain };
                var entries = new[] { 2, 3, 1 }.Select((suffix, index) =>
                    new PlaylistEntry(Id[..^1] + suffix, "Video " + suffix, Url[..^1] + suffix, index + 1, null, null, null, null, null));
                using (var host = ModernFormsTestHost.Create())
                using (var form = new Form())
                {
                    var preview = new PlaylistPreviewControl(app.Localization) { Dock = DockStyle.Fill };
                    form.Controls.Add(preview);
                    host.Show(form, 980, 710);
                    Ui(host, () => preview.ShowPlaylist(new("fixture", "Collection", "Channel",
                        "https://www.youtube.com/playlist?list=PLfixture", null, entries.ToArray()), "best"));
                    void Apply(DownloadArchiveIntent intent)
                    {
                        Task applied = null!;
                        Ui(host, () => applied = preview.ApplyArchiveAsync(app.Archives, intent, token));
                        Pump(host, () => applied.IsCompleted);
                        Assert.True(applied.IsCompletedSuccessfully, applied.Exception?.ToString());
                    }
                    Apply(skip);
                    var selection = preview.Selection!;
                    Assert.Equal("mtd3o000003", Assert.Single(DownloadPreparation.PreparePlaylist(selection,
                        QualityPreset.Find("best"), PreferredVideoContainer.Auto, media: Stage3OReplay.Plan(null), hasExplicitMedia: true)).VideoId);
                    Assert.Equal(app.Localization.Get("Discovery.CheckSummary", 1, 2), Find<Label>(preview, "PlaylistSelectedCount").Text);
                    Apply(skip with { StopOnExisting = true });
                    Assert.Equal(3, selection.CreateQueueItems(QualityPreset.Find("best"), stopOnArchive: true).Count);
                    Apply(again);
                    Assert.Equal(3, selection.CreateQueueItems(QualityPreset.Find("best")).Count);
                }
                var preset = await app.DownloadPresets.SaveAsync(null, "Discussion", new(Media: Stage3OReplay.Plan(Top)), token);
                var effective = DownloadPresetLibrary.Resolve(app.Settings.Current, preset, MediaTimeRange.Full);
                var hit = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto, preset: effective);
                app.Queue.Add(hit);
                await Stage3OReplayTests.RunAsync(app, [hit.Id], token, DownloadStatus.Cancelled);
                Assert.Equal("Archive.Existing", app.Queue.Find(hit.Id)!.StatusMessageKey);
                Assert.Empty(replay.Calls);
                Assert.Empty(requests);
                var plan = Stage3OReplay.Plan(Top) with { Workflow = new(Archive: again) };
                DownloadQueueItem Variant() => DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"),
                    PreferredVideoContainer.Auto, media: plan, hasExplicitMedia: true);
                foreach (var fail in new[] { true, false })
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                    var intercepted = false;
                    runner.BeforeTransfer = () =>
                    {
                        intercepted = true;
                        if (fail) throw new IOException("Controlled transfer failure");
                        attempt.Cancel();
                        attempt.Token.ThrowIfCancellationRequested();
                    };
                    var job = Variant();
                    job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, app.Settings.Current.LegacyArguments);
                    var error = await Record.ExceptionAsync(() => app.VODExecutor.ExecuteAsync(job, (update, _) => update(job), attempt.Token));
                    Assert.True(intercepted, error?.ToString());
                    if (fail) Assert.IsType<IOException>(error);
                    else Assert.True(attempt.IsCancellationRequested && error is OperationCanceledException, error?.ToString());
                    await AssertOrigins(app);
                    Assert.Empty(app.History.Snapshot());
                }
                runner.BeforeTransfer = null;
                var publish = Variant();
                completed = publish.Id;
                app.Queue.Add(publish);
                await Stage3OReplayTests.RunAsync(app, [completed], token);
                Assert.True(File.Exists(app.Queue.Find(completed)!.FinalFile));
                Assert.Equal(completed, Assert.Single(app.History.Snapshot()).QueueItemId);
                await AssertOrigins(app, completed);
                Assert.Equal((0, 2), await app.Archives.ImportAsync("fixture", export, token));
                await AssertOrigins(app, completed);
            }
            finally { await app.ShutdownAsync(); }
        }
        using var reopened = Open();
        try
        {
            await AssertOrigins(reopened, completed);
            Assert.Single(replay.Calls, line => line == "media 1");
            Assert.Single(replay.Calls, line => line.StartsWith("comments 1"));
            Assert.Equal(completed, Assert.Single(reopened.History.Snapshot()).QueueItemId);
        }
        finally { await reopened.ShutdownAsync(); }
    }
}
