using System.Reflection;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "url")]
    [InlineData(true, "url")]
    [InlineData(false, "aba")]
    [InlineData(true, "aba")]
    [InlineData(false, "reanalyze")]
    [InlineData(true, "reanalyze")]
    [InlineData(false, "modal-change")]
    [InlineData(true, "modal-change")]
    [InlineData(false, "modal-cancel")]
    [InlineData(true, "modal-cancel")]
    [InlineData(false, "modal-approve")]
    [InlineData(true, "modal-approve")]
    [InlineData(false, "double-click")]
    [InlineData(true, "double-click")]
    [InlineData(false, "after-handoff")]
    [InlineData(true, "after-handoff")]
    [InlineData(false, "success")]
    [InlineData(true, "success")]
    public async Task PlaylistAdmissionIdentitySurvivesOnlyUntilSourceChanges(bool modern, string scenario)
    {
        const string first = "https://example.test/playlist/stage-3h/53";
        const string replacement = "https://example.test/different";
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Settings.Current.AllowMetadataOnlyAnalysis = false;
        services.Queue.SetPaused(true);
        var modal = scenario.StartsWith("modal-", StringComparison.Ordinal);
        if (modal)
            await services.History.AddAsync(new(Guid.NewGuid(), "Previous", "https://example.test/stage-3h/watch?id=p021",
                "p021", "Test", "best", Path.Combine(fixture.Root, "output", "missing.mp4"), DateTimeOffset.UtcNow, "Completed"));
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            services.Localization.SetLanguage(modern ? "en" : "pl");
            var form = new Form();
            var view = new DownloadsView(services) { Dock = DockStyle.Fill };
            form.Controls.Add(view);
            TestWindowHost owner = null!;
            var analysis = Task.CompletedTask;
            Ui(host, () =>
            {
                owner = host.Show(form, 1450, 960);
                AppTypography.SetDashboardPresentation(view, modern);
                view.SetDashboard(modern);
                analysis = view.AcceptDesktopUrlAsync(first, true);
            });
            Pump(host, () => analysis.IsCompletedSuccessfully);
            var preview = Assert.Single(Descendants(view).OfType<PlaylistPreviewControl>());
            var initial = Assert.IsType<PlaylistSelection>(preview.Selection);
            Click(host, view, "PlaylistClearSelectionButton");
            Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle21").Checked = true);
            var field = Find<TextBox>(view, "DownloadUrlInput");
            var add = Find<Button>(view, "PlaylistAddSelectedButton");
            Assert.True(add.Enabled && field.Enabled);
            var changes = 0;
            services.Queue.Changed += (_, _) =>
            {
                if (services.Queue.Count == 0) return;
                changes++;
                // AddRangeSkippingDuplicates raises Changed after publication, before returning.
                if (scenario == "after-handoff") field.Text = replacement;
            };
            TestWindowHost? review = null;
            view.ShowDuplicateReview = (dialog, _) =>
                (review = host.ShowDialog(dialog, owner, new TestViewport(640, 320))).DialogCompletion!;
            var historyGate = PrivateField<object>(services.History, "sync");
            bool Pending() => PrivateField<bool>(view, "playlistAdmissionPending");
            Ui(host, () =>
            {
                lock (historyGate)
                {
                    add.PerformClick();
                    Assert.True(Pending());
                    Assert.Empty(services.Queue.Snapshot());
                    if (scenario == "double-click") add.PerformClick();
                    if (scenario is "url" or "aba") field.Text = replacement;
                    if (scenario == "aba") field.Text = first;
                    if (scenario == "reanalyze") analysis = view.AcceptDesktopUrlAsync(first, true);
                }
            });
            if (modal)
            {
                Pump(host, () => review is not null);
                var dialog = Root(review!.FormRoot!);
                if (scenario == "modal-change") Ui(host, () => field.Text = replacement);
                Click(host, dialog, scenario == "modal-cancel" ? "HistoryDuplicateReviewCancel" : "HistoryDuplicateReviewConfirm");
                Pump(host, () => review.IsClosed);
            }
            Pump(host, () => !Pending() && analysis.IsCompletedSuccessfully);
            host.Dispatcher.ThrowUnhandledExceptions();
            Assert.Equal(scenario is "url" or "modal-change" or "after-handoff" ? replacement : first, field.Text);
            var accepted = scenario is "after-handoff" or "success" or "double-click" or "modal-approve";
            if (accepted)
            {
                var job = Assert.Single(services.Queue.Snapshot());
                Assert.Equal("p021", job.VideoId);
                Assert.Equal(21, job.PlaylistIndex);
                Assert.Equal(initial.ImportId, job.PlaylistImportId);
                Assert.Equal(1, changes);
            }
            else
            {
                Assert.Empty(services.Queue.Snapshot());
                Assert.Equal(0, changes);
            }
            if (scenario is "url" or "aba" or "modal-change" or "after-handoff" or "reanalyze")
            {
                var status = Find<Label>(view, "PlaylistPreviousAddResult");
                Assert.True(status.Visible);
                Assert.Equal(accepted ? services.Localization.Get("Playlist.PreviousSelectionResult", 1, 0)
                    : services.Localization["Playlist.PreviousSelectionCancelled"], status.Text);
                Assert.Equal(status.Text, status.AccessibleName);
            }
            if (scenario == "reanalyze")
            {
                Assert.NotSame(initial, preview.Selection);
                Assert.True(preview.Visible);
                Assert.True(preview.Selection!.SelectedCount > 1);
                Assert.Empty(Find<Label>(view, "PlaylistAddResult").Text);
                Click(host, view, "PlaylistClearSelectionButton");
                Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle22").Checked = true);
                Click(host, view, "PlaylistAddSelectedButton");
                Pump(host, () => !Pending());
                var job = Assert.Single(services.Queue.Snapshot());
                Assert.Equal("p022", job.VideoId);
                Assert.Equal(preview.Selection.ImportId, job.PlaylistImportId);
            }
        }
        finally { await services.ShutdownAsync(); }

        static T PrivateField<T>(object source, string name) =>
            (T)source.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(source)!;
    }
}
