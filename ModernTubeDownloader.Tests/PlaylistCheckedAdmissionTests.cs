using System.Collections.Concurrent;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [Trait("Fixture", "Stage3H")]
    [InlineData(false, "metadata")]
    [InlineData(true, "metadata")]
    [InlineData(false, "ready")]
    [InlineData(true, "ready")]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    public async Task PlaylistCheckedAdmissionThroughDetailsRetryAndReview(bool modern, string scenario)
    {
        const string source = "https://example.test/playlist/stage-3h/53";
        const string replacement = "https://example.test/another";
        using var fixture = new Fixture();
        using (var setup = await fixture.Services(AppThemeMode.Dark)) await setup.ShutdownAsync();
        var paths = AppPaths.Create(fixture.Root);
        var calls = new PlaylistAnalysisCalls(scenario == "ready");
        string[] expected = scenario switch
        {
            "replace" => [],
            "ready" => ["p021", "p047", "p053"],
            _ => ["p021", "p053"]
        };
        using (var services = AppServices.CreateCore(paths, new HttpClient(new UnavailableGitHub()), null, null, null,
            true, NotesVersion, ytDlpInvocations: calls))
        {
            await services.Tools.Initialization;
            services.Settings.Current.AllowMetadataOnlyAnalysis = true;
            services.Queue.SetPaused(true);
            try
            {
                using var host = ModernFormsTestHost.Create();
                services.Appearance.Initialize();
                services.Localization.SetLanguage(modern ? "en" : "pl");
                var owner = new Form();
                var view = new DownloadsView(services) { Dock = DockStyle.Fill };
                owner.Controls.Add(view);
                TestWindowHost window = null!;
                var analysis = Task.CompletedTask;
                Ui(host, () =>
                {
                    window = host.Show(owner, 1450, 960);
                    AppTypography.SetDashboardPresentation(view, modern);
                    view.SetDashboard(modern);
                    analysis = view.AcceptDesktopUrlAsync(source, true);
                });
                Pump(host, () => analysis.IsCompletedSuccessfully);
                var preview = Assert.Single(Descendants(view).OfType<PlaylistPreviewControl>());
                var selection = Assert.IsType<PlaylistSelection>(preview.Selection);
                Assert.Equal(53, selection.Playlist.EntryCount);
                Assert.Equal(new[] { source }, calls.Flat);
                Assert.Empty(calls.Entries);
                TestWindowHost? dialog = null;
                preview.ShowPlaylistDialog = (form, _) => (dialog = host.ShowDialog(form, window,
                    form is VideoDetailsForm ? new TestViewport(980, 740) : new TestViewport(660, 360))).DialogCompletion!;
                Click(host, view, "PlaylistClearSelectionButton");
                Select(21);
                Click(host, view, "PlaylistNextPageButton");
                Select(47);
                Select(53);
                Click(host, view, "PlaylistCheckSelected");
                var add = Find<Button>(view, "PlaylistAddSelectedButton");
                Pump(host, () => add.Enabled && Find<Button>(view, "PlaylistEntryInfo47").Visible);
                Assert.Equal(new[] { "p021", "p047", "p053" }, calls.Entries.Order());
                Assert.Equal(PlaylistCheckState.MetadataOnly, selection.CheckAt(46).State);
                Click(host, view, "PlaylistEntryInfo47");
                Pump(host, () => dialog?.FormRoot is VideoDetailsForm);
                var details = Assert.IsType<VideoDetailsForm>(dialog!.FormRoot);
                Assert.Contains("p047", details.Text);
                Click(host, details.Controls.Owner, "DetailsRetryAnalysis");
                Pump(host, () => dialog.IsClosed && calls.Entries.Count == 4 && add.Enabled);
                Assert.Equal("p047", calls.Entries.Last());
                Assert.Equal(scenario == "ready" ? PlaylistCheckState.Ready : PlaylistCheckState.MetadataOnly, selection.CheckAt(46).State);
                Assert.Equal(new[] { 20, 46, 52 }, selection.SelectedOrdinals);
                Click(host, view, "PlaylistAddSelectedButton");
                Pump(host, () => dialog?.FormRoot is MessageBoxForm);
                var review = Assert.IsType<MessageBoxForm>(dialog.FormRoot);
                Assert.Equal("PlaylistCheckedReviewWindow", review.AccessibilityObject.AutomationId);
                var count = scenario == "ready" ? 3 : 2;
                Assert.Contains(services.Localization.Get("Discovery.CheckSummary", count, 3 - count), review.Message);
                var missing = "47. " + services.Localization["Discovery.Check.MetadataOnly"];
                if (scenario == "ready") Assert.DoesNotContain(missing, review.Message);
                else Assert.Contains(missing, review.Message);
                Assert.Empty(services.Queue.Snapshot());
                var field = Find<TextBox>(view, "DownloadUrlInput");
                if (scenario == "replace") Ui(host, () => field.Text = replacement);
                Click(host, Root(review), "PlaylistCheckedReviewConfirm");
                Pump(host, () => dialog.IsClosed && (scenario == "replace"
                    ? Find<Label>(view, "PlaylistPreviousAddResult").Visible : services.Queue.Count == expected.Length));
                Assert.Equal(scenario == "replace" ? replacement : source, field.Text);
                Assert.Equal(expected, services.Queue.Snapshot().Select(item => item.VideoId));
                Assert.Single(calls.Flat);
                Assert.Equal(new[] { "p021", "p047", "p047", "p053" }, calls.Entries.Order());
                host.Dispatcher.ThrowUnhandledExceptions();

                void Select(int position) => Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle" + position).Checked = true);
            }
            finally { await services.ShutdownAsync(); }
        }
        var reopened = await new QueuePersistenceService(paths, new NullAppLogger()).LoadAsync();
        Assert.Equal(expected, reopened.Select(item => item.VideoId));
    }

    // The test runner delegates all normal calls to the project's synthetic tool. A successful
    // second check for p047 follows the same fixture as the original ThreeH audit probe.
    private sealed class PlaylistAnalysisCalls(bool ready) : IProcessRunner
    {
        private readonly AsyncProcessRunner fake = new(new NullAppLogger());
        private int attempts;
        public ConcurrentQueue<string> Flat { get; } = new();
        public ConcurrentQueue<string> Entries { get; } = new();

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
        {
            if (request.Arguments.Contains("--dump-single-json"))
            {
                var url = request.Arguments[^1];
                if (request.Arguments.Contains("--flat-playlist")) Flat.Enqueue(url);
                else
                {
                    var id = url.Split('=').Last();
                    Entries.Enqueue(id);
                    if (id == "p047" && Interlocked.Increment(ref attempts) == 2 && ready)
                    {
                        var json = JsonSerializer.Serialize(new
                        {
                            id, title = id, webpage_url = url,
                            formats = new[] { new { format_id = "22", vcodec = "avc1", acodec = "mp4a", ext = "mp4", height = 720, protocol = "https" } }
                        });
                        return Task.FromResult(new ProcessRunResult(0, [json], [], TimeSpan.Zero));
                    }
                }
            }
            return fake.RunAsync(request, cancellationToken);
        }
    }
}
