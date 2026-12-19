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
    [Theory, Trait("Fixture", "Stage3Q3UI")]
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
    public async Task BuiltInCutReviewAndCancel(string code, bool modern, int scale)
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
            void Warning(string key)
            {
                Click(host, root, "AdvancedOptionsApply");
                Assert.False(dialog.IsClosed);
                var message = Assert.Single(root.Controls.OfType<Label>(), l => l.Text == text[key]);
                Fits(message);
                Assert.True(message.Top >= Find<Panel>(root, "AdvancedOptionsScroll").Bottom &&
                    message.Bottom <= Find<Button>(root, "AdvancedOptionsApply").Top);
            }
            Show("--add-headers");
            var language = Find<TextBox>(root, "Network.Language");
            Ui(host, () => language.Text = "pl-PL,fr-CA");
            Show("--sponsorblock-remove");
            var method = Find<ComboBox>(root, "SponsorCut.Method");
            var mode = Find<ComboBox>(root, "AdvancedSponsorBlockMode");
            Ui(host, () => mode.SelectedIndex = 3);
            Assert.Equal(0, method.SelectedIndex);
            Warning("Network.SponsorHeaders");
            Ui(host, () => method.SelectedIndex = 1);
            Assert.Equal(text["SponsorCut.Exact"], method.SelectedItem?.ToString());
            var notice = Find<Label>(root, "SponsorCut.Notice");
            Fits(notice);
            Assert.Contains(SponsorServer.DefaultOrigin, notice.Text);
            Assert.Contains(text.Get("SponsorCut.Heights", 360, 1080), notice.Text);
            Assert.Contains(text["SponsorCut.Cost"], notice.Text);
            var consent = Find<CheckBox>(root, "SponsorServer.Consent");
            var encode = Find<CheckBox>(root, "SponsorServer.Reencode");
            var keep = Find<CheckBox>(root, "SponsorServer.Keep");
            Assert.True(notice.Bottom <= consent.Top);
            foreach (var check in new[] { consent, encode, keep })
            {
                Assert.True(check.Enabled && !check.Checked);
                Fits(check, 30);
            }
            Fits(Find<Button>(root, "SponsorServer.Revoke"), 24);
            Warning("SponsorServer.ConsentRequired");
            Ui(host, () => consent.Checked = true);
            Warning("SponsorServer.ConsentRequired");
            Ui(host, () => encode.Checked = true);
            Ui(host, () => mode.SelectedIndex = 2);
            Assert.False(encode.Enabled || consent.Checked || encode.Checked);
            Assert.Equal(text["SponsorCut.Mark"], method.SelectedItem?.ToString());
            Show("--add-headers");
            Assert.Equal("pl-PL,fr-CA", language.Text);
            Show("--sponsorblock-api");
            Assert.Equal(1, method.SelectedIndex);
            Click(host, root, "AdvancedOptionsCancel");
            Pump(host, () => dialog.IsClosed);
            Assert.Null(form.LocalSponsor);
            Assert.Null(form.Media);
            Assert.Empty(services.Queue.Snapshot());
            Assert.False(File.Exists(System.IO.Path.Combine(services.Paths.RootDirectory, "sponsor-consent.json")));
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally
        {
            AppTypography.SetScale(previous);
            await services.ShutdownAsync();
        }
    }
}
