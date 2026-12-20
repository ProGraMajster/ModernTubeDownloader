using ModernTubeDownloader.Core.YtDlp;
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
    [Theory, Trait("Fixture", "Stage3RUI")]
    [InlineData("en", false, 100)]
    [InlineData("en", false, 150)]
    [InlineData("en", true, 100)]
    [InlineData("en", true, 150)]
    [InlineData("pl", false, 100)]
    [InlineData("pl", false, 150)]
    [InlineData("pl", true, 100)]
    [InlineData("pl", true, 150)]
    [InlineData("de-DE", false, 100)]
    [InlineData("de-DE", false, 150)]
    [InlineData("de-DE", true, 100)]
    [InlineData("de-DE", true, 150)]
    [InlineData("ja-JP", false, 100)]
    [InlineData("ja-JP", false, 150)]
    [InlineData("ja-JP", true, 100)]
    [InlineData("ja-JP", true, 150)]
    public async Task RefreshSearchAndReviewFit(string code, bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var previous = AppTypography.TextScale;
        try
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            var text = services.Localization;
            text.SetLanguage(code);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            var store = new SponsorServers(services.Paths);
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current, Stage3Q3PolicyTests.Source(),
                new(), new(), PreferredVideoContainer.Mp4, sponsorServers: store);
            var dialog = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = Root(form);
            void Show(string query)
            {
                Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = query);
                Click(host, root, "AdvancedOptionFind");
            }
            void Fits(Control control, int padding = 0)
            {
                var style = control.CurrentStyle;
                var wrap = control is Label { Multiline: true };
                var size = TextMeasurer.MeasureText(control.Text, style.GetFont(), style.GetFontSize(),
                    new System.Drawing.Size(wrap ? control.Width : int.MaxValue, int.MaxValue), AppTypography.TextStyle(control));
                Assert.True(size.Width + padding <= control.Width + 1 && size.Height <= control.Height + 1,
                    $"{control.Text} {size} in {control.Width}x{control.Height}");
            }
            foreach (var query in new[] { "--no-force-overwrites", text["Refresh.Action"] })
            {
                Show(query);
                var hint = Assert.Single(root.Controls.OfType<Label>(), l => l.Text == text["Refresh.Search"]);
                Fits(hint);
                Assert.Contains("--no-overwrites", hint.Text);
                Assert.True(hint.Top >= Find<Panel>(root, "AdvancedOptionsScroll").Bottom &&
                    hint.Bottom <= Find<Button>(root, "AdvancedOptionsApply").Top);
            }
            Click(host, root, "AdvancedOptionsCancel");
            Pump(host, () => dialog.IsClosed);
            Assert.Null(form.Media);

            var id = Guid.NewGuid();
            var name = new string('W', 185) + " 討論 żółć.json";
            using var refresh = new JsonRefreshForm(services, new DownloadQueueItem
            {
                Id = id, Title = "Discussion", Status = DownloadStatus.Completed,
                Artifacts = [new DownloadArtifact(Guid.NewGuid(), id, DownloadArtifactKind.Metadata, "json",
                    false, DownloadArtifactState.Published, name)]
            });
            var popup = host.ShowDialog(refresh, shell, new TestViewport(740, 600));
            root = Root(refresh);
            var file = Find<TextBox>(root, "RefreshFile");
            Assert.True(file.ReadOnly);
            Assert.Equal(name, file.Text);
            var scope = Find<Label>(root, "RefreshScope");
            Assert.Contains(text["Refresh.Warning"], scope.Text);
            var action = Find<Button>(root, "RefreshAction");
            Fits(action, 24);
            Ui(host, () => refresh.Present(new DownloadArtifactPublisher.JsonRefresh.Review
            {
                Job = id, Name = name, OldCount = 25, NewCount = 0, Changes = ["title", "comments"],
                Removed = ["uploader", "channel", "upload_date"], RemovedComments = 25,
                Json = "", Proof = "", Location = 0, CompletedAt = DateTimeOffset.UtcNow, Unchanged = false
            }));
            var result = Find<Label>(root, "RefreshResult");
            var close = Find<Button>(root, "RefreshCancel");
            Assert.Contains("25", result.Text);
            Assert.Contains("upload_date", result.Text);
            Fits(scope);
            Fits(result);
            Fits(action, 24);
            Fits(close, 24);
            Assert.True(result.Top >= scope.Bottom && result.Parent!.Bottom <= action.Top);
            Assert.True(action.Enabled && close.Enabled && action.Right <= close.Left && close.Right <= root.Width);
            Click(host, root, "RefreshCancel");
            Pump(host, () => popup.IsClosed);
            Assert.Empty(services.Queue.Snapshot());
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally
        {
            AppTypography.SetScale(previous);
            await services.ShutdownAsync();
        }
    }
}
