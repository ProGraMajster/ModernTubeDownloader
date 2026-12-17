using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "en")]
    [InlineData(true, "pl")]
    [Trait("Fixture", "Stage3J")]
    public async Task BothShellsApproveAndPersistTheReviewedOrder(bool dashboard, string language)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Queue.SetPaused(true);
        services.Localization.SetLanguage(language);
        services.Appearance.Profile.InterfaceMode = dashboard ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        try
        {
            using var host = ModernFormsTestHost.Create();
            var owner = new Form();
            var view = new DownloadsView(services) { Dock = DockStyle.Fill };
            owner.Controls.Add(view);
            var shell = host.Show(owner, 1450, 960);
            view.ShowPlaylistJoin = (form, _) => host.ShowDialog(form, shell, new TestViewport(1040, 790)).DialogCompletion!;
            Assert.Same(owner, view.FindForm());
            var preview = Descendants(view).OfType<PlaylistPreviewControl>().Single();
            Ui(host, () =>
            {
                AppTypography.SetDashboardPresentation(view, dashboard);
                view.SetDashboard(dashboard);
            });
            OpenPlaylist();
            var checkedParts = preview.Selection!.CheckEntriesAsync([46], (_, _) => Task.FromResult(new PlaylistFormatCheck(
                PlaylistCheckState.MetadataOnly, KnownNoFormats: true)), null, default);
            Pump(host, () => checkedParts.IsCompletedSuccessfully);
            var refusal = OpenModal();
            var refusalRoot = Root(Assert.IsType<PlaylistJoinForm>(refusal.FormRoot));
            Assert.Contains(Find<ListBox>(refusalRoot, "JoinParts").Items.Cast<object>(), row =>
                row.ToString() is { } caption && caption.Contains("#47") && caption.Contains(services.Localization["Join.NoFormats"]));
            Assert.False(Find<Button>(refusalRoot, "JoinReview").Enabled);
            Ui(host, () => Assert.IsType<PlaylistJoinForm>(refusal.FormRoot).Close());
            Pump(host, () => refusal.IsClosed);
            OpenPlaylist();
            Assert.Empty(services.Queue.Snapshot());
            Assert.True(Find<Button>(preview, "PlaylistJoin").Visible);
            var dialog = OpenModal();
            var form = Assert.IsType<PlaylistJoinForm>(dialog.FormRoot);
            var root = Root(form);
            var parts = Find<ListBox>(root, "JoinParts");
            Assert.Equal(3, parts.Items.Count);
            Assert.False(Find<Button>(root, "JoinApprove").Enabled);
            Ui(host, () => parts.SelectedIndex = 2);
            Click(host, root, "JoinUp");
            Click(host, root, "JoinUp");
            Assert.StartsWith("1. #53", parts.Items[0]?.ToString());
            Assert.StartsWith("2. #21", parts.Items[1]?.ToString());
            Assert.StartsWith("3. #47", parts.Items[2]?.ToString());
            var space = Find<Label>(root, "JoinSpaceEstimate");
            Assert.Contains(services.Localization.Get("Join.PendingBytes", ""), space.Text);
            Assert.Contains(services.Localization["Common.NotAvailable"], space.Text);
            Ui(host, () => Find<TextBox>(root, "JoinFileName").Text = "Wybrany wynik.mp4");
            Click(host, root, "JoinReview");
            Pump(host, () => Find<Button>(root, "JoinApprove").Enabled);
            Assert.Empty(services.Queue.Snapshot());
            host.Dispatcher.Post(() => Find<Button>(root, "JoinApprove").PerformClick());
            Assert.True(SpinWait.SpinUntil(() =>
            {
                host.Dispatcher.Drain();
                host.Dispatcher.ThrowUnhandledExceptions();
                return dialog.IsClosed;
            }, TimeSpan.FromSeconds(5)));
            Assert.Equal(4, services.Queue.Snapshot().Count);
            var join = Assert.Single(services.Queue.Snapshot(), row => row.PlaylistJoin is not null).PlaylistJoin!;
            Assert.Equal(new[] { 53, 21, 47 }, join.Parts.Select(row => row.Position));
            Assert.Equal("Wybrany wynik.mp4", join.FileName);
            Assert.Empty(services.History.Snapshot());

            TestWindowHost OpenModal()
            {
                var clicked = false;
                void ObserveClick(object? sender, EventArgs args) => clicked = true;
                preview.JoinRequested += ObserveClick;
                Click(host, preview, "PlaylistJoin");
                preview.JoinRequested -= ObserveClick;
                Assert.True(clicked, "The playlist action did not raise its request.");
                TestWindowHost? Dialog() => host.Windows.FirstOrDefault(window => !window.IsClosed && window.FormRoot is PlaylistJoinForm);
                var appeared = SpinWait.SpinUntil(() =>
                {
                    host.ProcessPendingWork();
                    host.Dispatcher.ThrowUnhandledExceptions();
                    return Dialog() is not null;
                }, TimeSpan.FromSeconds(5));
                Assert.True(appeared, $"Feedback: {Find<Label>(preview, "PlaylistAddResult").Text}. Windows: " +
                    string.Join(", ", host.Windows.Select(window => $"{window.FormRoot?.GetType().Name}/{window.IsClosed}")));
                return Dialog()!;
            }

            void OpenPlaylist()
            {
                var previous = preview.Selection;
                Task? analysis = null;
                Ui(host, () => analysis = view.AcceptDesktopUrlAsync("https://example.test/playlist/stage-3h/53", detectedPlaylist: true));
                Pump(host, () => analysis?.IsCompletedSuccessfully == true && preview.Selection is { } current &&
                    !ReferenceEquals(current, previous) && Find<Button>(preview, "PlaylistJoin").Visible);
                Assert.Equal(53, preview.Selection!.Playlist.EntryCount);
                Ui(host, () =>
                {
                    Find<Button>(preview, "PlaylistClearSelectionButton").PerformClick();
                    Find<CheckBox>(preview, "PlaylistEntryToggle21").Checked = true;
                    Find<Button>(preview, "PlaylistNextPageButton").PerformClick();
                    Find<CheckBox>(preview, "PlaylistEntryToggle47").Checked = true;
                    Find<CheckBox>(preview, "PlaylistEntryToggle53").Checked = true;
                });
                Assert.True(Find<Button>(preview, "PlaylistJoin").Enabled);
            }
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    [Trait("Fixture", "Stage3J1")]
    public async Task CompletedPickerCanSelectPosition201AndKeepTheSelectionAcrossPages()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            var shell = host.Show(new Form(), 1100, 800);
            var import = Guid.NewGuid();
            var rows = Enumerable.Range(1, 201).Select(position =>
            {
                var part = new PlaylistJoinPart(position, $"Position {position}", $"p{position}",
                    $"https://example.test/p{position}", Guid.NewGuid(), null, null, null);
                return new PlaylistJoinRow(position, part.Title, [new(part, "Test file", Bytes: 4096, Seconds: 1)])
                    { Included = position == 1 };
            }).ToArray();
            var form = new PlaylistJoinForm(services, import, "fixture", "Picker", rows,
                services.Settings.Current.FinalOutputDirectory, "selected.mp4", chooseRows: true);
            host.ShowDialog(form, shell, new TestViewport(1040, 790));
            var root = Root(form);
            for (var index = 0; index < 4; index++) Click(host, root, "JoinNextPage");
            var parts = Find<ListBox>(root, "JoinParts");
            Assert.StartsWith("– #201", Assert.Single(parts.Items.Cast<object>()).ToString());
            Click(host, root, "JoinTogglePart");
            Assert.StartsWith("2. #201", parts.Items[0]?.ToString());
            Click(host, root, "JoinUp");
            Assert.StartsWith("2. #201", parts.Items[^1]?.ToString());
            Click(host, root, "JoinReview");
            Pump(host, () => Find<Button>(root, "JoinApprove").Enabled);
            Assert.StartsWith("2. #201", parts.Items[^1]?.ToString());
            Assert.Empty(services.Queue.Snapshot());
            var destination = services.Settings.Current.FinalOutputDirectory;
            var (baseVolumes, _) = services.PlaylistJoin.PreviewSpace(destination, 8192, []);
            var (withDownloads, _) = services.PlaylistJoin.PreviewSpace(destination, 8192, [new StorageAllocation(destination, 8192)]);
            Assert.Equal(Assert.Single(baseVolumes).Required + 8192, Assert.Single(withDownloads).Required);
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    [Trait("Fixture", "Stage3J")]
    public void JoinResourcesExistInEveryActiveLanguage()
    {
        var catalog = new ModernTubeDownloader.Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("Join.", StringComparison.Ordinal))
            .Append("Status.Concatenated").ToArray();
        Assert.Equal(45, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"{language}: {key}"));
            Assert.Contains("{1}", resources["Join.Destination"]);
            Assert.Contains("{1}", resources["Join.ReviewResult"]);
        }
    }
}
