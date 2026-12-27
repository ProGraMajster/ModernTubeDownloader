using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory, Trait("Fixture", "Stage3UUI")]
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
    public async Task RouteKeyboardAndLayout(string code, bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        var text = services.Localization;
        text.SetLanguage(code);
        var raw = text.GetResources(code);
        var previous = AppTypography.TextScale;
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current,
                new() { Id = "single", WebpageUrl = "http://127.0.0.1/video" }, new(), new(), PreferredVideoContainer.Mp4,
                localRoute: true);
            var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = Root(form);
            Assert.Equal(scale, AppTypography.TextScale);
            Assert.Equal(code, text.Language);
            void Search(string query)
            {
                var search = Find<TextBox>(root, "AdvancedOptionSearch");
                Ui(host, () => search.Text = query);
                Assert.True(modal.Input.Focus(search));
                modal.Input.PressKey(Keys.Enter);
                host.ProcessPendingWork();
            }
            void Fits(Control control, string value, int padding = 0)
            {
                var style = control.CurrentStyle;
                var wrap = control is Label { Multiline: true };
                var size = TextMeasurer.MeasureText(value, style.GetFont(), style.GetFontSize(),
                    new System.Drawing.Size(wrap ? control.Width : int.MaxValue, int.MaxValue), AppTypography.TextStyle(control));
                Assert.True(size.Height <= control.Height + 1 && size.Width + padding <= control.Width + 1,
                    $"{value} {size.Width}x{size.Height} + {padding} in {control.Width}x{control.Height}");
            }

            Search("--xff");
            var auto = Find<ComboBox>(root, "Network.AutoXff");
            var field = Find<TextBox>(root, "Network.Verification");
            var notice = Find<Label>(root, "NetworkRouteNotice");
            var consent = Find<CheckBox>(root, "NetworkRouteConsent");
            Assert.Same(auto, modal.FocusedControl);
            Assert.Equal(raw["Network.AutoXff"], auto.AccessibleName);
            Assert.Equal(raw["Network.Verification"], field.AccessibleName);
            Assert.Equal(0, auto.SelectedIndex);
            Assert.Empty(field.Text);
            modal.Input.PressKey(Keys.Down);
            Assert.Equal(1, auto.SelectedIndex);
            modal.Input.PressKey(Keys.Tab);
            Assert.Same(field, modal.FocusedControl);
            Assert.False(consent.Enabled);
            Assert.Contains(raw["Network.RouteScope"], notice.Text);
            Fits(notice, notice.Text);
            Assert.True(notice.Bottom <= consent.Top);
            Search("--geo-verification-proxy");
            Assert.Same(field, modal.FocusedControl);
            const string m = "http://192.168.123.123:65535", g = "http://192.168.123.124:65535";
            Ui(host, () => Find<ComboBox>(root, "Network.Proxy").SelectedIndex = 2);
            Ui(host, () => Find<TextBox>(root, "Network.Endpoint").Text = m);
            Ui(host, () => Find<CheckBox>(root, "NetworkNoCredentials").Checked = true);
            Ui(host, () => field.Text = g);
            Assert.True(consent.Enabled);
            Assert.Contains(m, notice.Text);
            Assert.Contains(g, notice.Text);
            Assert.Contains(raw["Network.XffNever"], notice.Text);
            Assert.Contains(raw["Network.RouteNotice"], notice.Text);
            Assert.True(auto.Bottom <= field.Top && field.Bottom <= notice.Top && notice.Bottom <= consent.Top);
            Fits(notice, notice.Text);
            Fits(consent, consent.Text, 32);
            Fits(Find<CheckBox>(root, "NetworkNoCredentials"), raw["Network.NoImportedCookies"], 32);
            Fits(field, g, 30);
            foreach (var row in auto.Items.Cast<object>()) Fits(auto, row.ToString()!, 40);
            modal.Input.PressKey(Keys.Tab);
            Assert.Same(consent, modal.FocusedControl);
            modal.Input.PressKey(Keys.Space);
            Assert.True(consent.Checked);
            Ui(host, () => field.Text = "");
            Assert.False(consent.Checked);
            Assert.DoesNotContain(g, notice.Text);
            Assert.Equal(1, auto.SelectedIndex);
            Ui(host, () => field.Text = g);
            Assert.True(modal.Input.Focus(auto));
            modal.Input.PressKey(Keys.Up);
            Assert.Equal(0, auto.SelectedIndex);
            Assert.Equal(g, field.Text);
            Assert.Contains(raw["Network.XffDefault"], notice.Text);
            Click(host, root, "AdvancedOptionsApply");
            Assert.False(modal.IsClosed);
            Click(host, root, "AdvancedOptionsCancel");
            Assert.True(modal.IsClosed);
            var view = Assert.Single(Descendants(owner.Controls.Owner).OfType<DownloadsView>());
            var route = Find<Button>(view, "AddressNetwork");
            Ui(host, () => Find<TextBox>(view, "DownloadUrlInput").Text = "http://127.0.0.1/first");
            Assert.True(route.Enabled);
            Fits(route, raw["Network.ForAddress"], 8);
            using var analysis = new AdvancedDownloadOptionsForm(text, services.Settings.Current,
                null, new(), new(), PreferredVideoContainer.Mp4, analysisOnly: true, ordinaryAttempt: true);
            var first = host.ShowDialog(analysis, shell, new TestViewport(690, 690));
            root = Root(analysis);
            var endpoint = Find<TextBox>(root, "Network.Endpoint");
            auto = Find<ComboBox>(root, "Network.AutoXff");
            field = Find<TextBox>(root, "Network.Verification");
            notice = Find<Label>(root, "NetworkRouteNotice");
            consent = Find<CheckBox>(root, "NetworkRouteConsent");
            Ui(host, () => endpoint.Text = m);
            Assert.True(consent.Enabled);
            Assert.True(first.Input.Focus(auto));
            first.Input.PressKey(Keys.Down);
            first.Input.PressKey(Keys.Tab);
            Assert.Same(field, first.FocusedControl);
            Ui(host, () => field.Text = g);
            Assert.Contains(raw["Network.Earlier"], notice.Text);
            Assert.Contains(raw["Network.Session"], notice.Text);
            Fits(notice, notice.Text);
            Fits(consent, consent.Text, 32);
            Assert.True(notice.Bottom <= consent.Top);
            first.Input.PressKey(Keys.Tab);
            first.Input.PressKey(Keys.Tab);
            Assert.Same(consent, first.FocusedControl);
            first.Input.PressKey(Keys.Space);
            Assert.True(consent.Checked);
            Ui(host, () => field.Text = m);
            Assert.False(consent.Checked);
            Assert.False(consent.Enabled);
            Click(host, root, "AdvancedOptionsCancel");
            Assert.True(first.IsClosed);
            view.ShowAdvancedOptions = (dialog, _) =>
                host.ShowDialog(dialog, shell, new TestViewport(690, 690)).DialogCompletion!;
            Assert.True(shell.Input.Focus(route));
            // The async event handler must resume on the window dispatcher.
            Ui(host, () => shell.Input.PressKey(Keys.Enter));
            Pump(host, () => host.Windows.Any(window => !window.IsClosed && window.FormRoot is AdvancedDownloadOptionsForm));
            var actual = host.Windows.Single(window => !window.IsClosed && window.FormRoot is AdvancedDownloadOptionsForm);
            Click(host, Root(Assert.IsType<AdvancedDownloadOptionsForm>(actual.FormRoot)), "AdvancedOptionsCancel");
            Pump(host, () => actual.IsClosed && route.Enabled);
            var ordinary = Find<Button>(view, "OrdinaryNetwork");
            Assert.True(ordinary.Visible);
            Fits(ordinary, ordinary.Text, 8);
            Assert.False(ordinary.Bounds.IntersectsWith(route.Bounds));
            Click(host, view, "OrdinaryNetwork");
            Assert.False(ordinary.Visible);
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
