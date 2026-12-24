using System.ComponentModel;
using System.Diagnostics;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private const string ExpectedSupportUrl = "https://ko-fi.com/programajsterofficial";

    [Theory]
    [InlineData(false, "en", "Support development")]
    [InlineData(true, "pl", "Wesprzyj rozwój")]
    public async Task SupportDevelopmentOpensExactlyOncePerExplicitCommand(bool modern, string language, string action)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        var requests = new List<ProcessStartInfo>();
        try
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(language);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true) { StartSupportBrowser = requests.Add };
            TestWindowHost window = null!;
            Ui(host, () => window = host.Show(owner, 1440, 900));
            Assert.Equal(app.Appearance.Profile.InterfaceMode, owner.InterfaceMode);
            owner.PresentCommandPalette = dialog => host.ShowDialog(dialog, window).DialogCompletion!;
            Assert.True(window.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
            Assert.Empty(requests);

            void Palette(string query, string expected, Keys key)
            {
                window.Input.PressKey(Keys.Control | Keys.K);
                TestWindowHost? OpenPalette() => host.Windows.SingleOrDefault(w => !w.IsClosed && w.FormRoot is CommandPaletteForm);
                Pump(host, () => OpenPalette() is not null);
                var palette = OpenPalette()!;
                var panel = palette.FormRoot!.Controls.OfType<Panel>().Single();
                Ui(host, () => Find<TextBox>(panel, "CommandPaletteSearch").Text = query);
                Assert.Equal(expected, Find<ListBox>(panel, "CommandPaletteResults").Items[0].ToString());
                palette.Input.PressKey(key);
                Pump(host, () => palette.IsClosed);
            }

            Palette("Ko-fi", action, Keys.Escape);
            Assert.Empty(requests);
            Palette(action, action, Keys.Enter);
            Pump(host, () => requests.Count == 1);
            Palette(app.Localization["Nav.Help"], app.Localization["Nav.Help"], Keys.Enter);
            Pump(host, () => owner.CurrentPage == AppPageId.Help);
            var help = Find<Button>(owner.Controls.Owner, modern ? "HelpSupport" : "InformationSupport");
            Assert.Equal(action, help.Text);
            Assert.True(window.Input.Focus(help));
            Assert.Single(requests);
            window.Input.PressKey(Keys.Space);
            Pump(host, () => requests.Count == 2);
            Palette(app.Localization["Nav.About"], app.Localization["Nav.About"], Keys.Enter);
            Pump(host, () => owner.CurrentPage == AppPageId.About);
            var about = Find<Button>(owner.Controls.Owner, "AboutSupport");
            Assert.Equal(action, about.Text);
            Assert.Equal(2, requests.Count);
            window.Input.Click(about);
            Pump(host, () => requests.Count == 3);
            Assert.All(requests, request =>
            {
                Assert.True(request.UseShellExecute);
                Assert.Equal(ExpectedSupportUrl, request.FileName);
                Assert.Empty(request.Arguments);
                Assert.Empty(request.ArgumentList);
            });
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupportDevelopmentBrowserFailureOffersCopyWithoutRetryOrImplicitClipboardAccess(bool modern)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Light);
        try
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var attempts = 0;
            var copied = new List<string>();
            owner.StartSupportBrowser = _ =>
            {
                if (++attempts == 1) throw new Win32Exception(1223);
                throw new Win32Exception(1155);
            };
            owner.CopySupportUrl = url => { copied.Add(url); return Task.CompletedTask; };
            TestWindowHost window = null!;
            Ui(host, () => window = host.Show(owner, 1440, 900));
            TestWindowHost? modal = null;
            owner.PresentSupportDialog = dialog => (modal = host.ShowDialog(dialog, window)).DialogCompletion!;
            Ui(host, () => owner.Navigate(AppPageId.Help));
            var id = modern ? "HelpSupport" : "InformationSupport";
            Click(host, owner.Controls.Owner, id);
            Assert.Null(modal);
            Assert.Empty(copied);

            Click(host, owner.Controls.Owner, id);
            Pump(host, () => modal is not null);
            var failure = Assert.IsType<MessageBoxForm>(modal!.FormRoot);
            Assert.Contains(app.Localization["Support.Failed"], failure.Message);
            Assert.Contains(ExpectedSupportUrl, failure.Message);
            Assert.Equal(app.Localization["Support.Copy"], Find<Button>(failure.Controls.Owner, "SupportConfirm").Text);
            Assert.Equal(app.Localization["Common.Close"], Find<Button>(failure.Controls.Owner, "SupportCancel").Text);
            modal.Input.PressKey(Keys.Escape);
            Pump(host, () => modal.IsClosed);
            Assert.Equal(2, attempts);
            Assert.Empty(copied);

            Click(host, owner.Controls.Owner, id);
            Pump(host, () => !modal.IsClosed);
            Click(host, modal.FormRoot!.Controls.Owner, "SupportConfirm");
            Pump(host, () => modal.IsClosed && copied.Count == 1);
            Assert.Equal(ExpectedSupportUrl, Assert.Single(copied));
            Assert.Equal(3, attempts);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory]
    [InlineData(false, AppThemeMode.Light)]
    [InlineData(false, AppThemeMode.Dark)]
    [InlineData(true, AppThemeMode.Light)]
    [InlineData(true, AppThemeMode.Dark)]
    public async Task SupportDevelopmentFitsEveryLanguageWithThemeAndTextScaling(bool modern, AppThemeMode theme)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(theme);
        try
        {
            using var host = ModernFormsTestHost.Create();
            app.Appearance.Initialize();
            using var view = new InformationView(app, about: false);
            view.SetDashboard(modern);
            AppTypography.SetDashboardPresentation(view, modern);
            host.Show(view, 940, 900);
            var button = Find<Button>(view, modern ? "HelpSupport" : "InformationSupport");
            var requests = 0;
            view.SupportRequested += (_, _) => requests++;
            foreach (var scale in new[] { 100, 150, 200 })
            {
                Ui(host, () => AppTypography.SetScale(scale));
                foreach (var code in app.Localization.AvailableLanguages)
                {
                    Ui(host, () => app.Localization.SetLanguage(code));
                    var values = app.Localization.GetResources(code);
                    foreach (var key in new[] { "Support.Action", "Support.Failed", "Support.Copy" })
                        Assert.False(string.IsNullOrWhiteSpace(values[key]));
                    Assert.True(button.Visible && button.Enabled && button.CanSelect);
                    Assert.Equal(values["Support.Action"], button.Text);
                    Assert.True(button.Width >= DashboardVisual.ActionWidth(button, true), $"{code} at {scale}% clips {button.Text}");
                    Assert.True(button.Left >= 0 && button.Right <= button.Parent!.Width);
                    Assert.Single(button.Controls.OfType<AppVectorIcon>());
                }
            }
            static System.Drawing.Color Color(SkiaSharp.SKColor color) => System.Drawing.Color.FromArgb(color.Red, color.Green, color.Blue);
            foreach (var style in new[] { button.Style, button.StyleFocused, button.StyleHover, button.StylePressed })
            {
                var foreground = Color(style.GetForegroundColor());
                Assert.True(AppAppearanceService.ColorContrast(foreground, Color(style.GetBackgroundColor())) >= 4.5);
                if (style.BackgroundBrush is ModernFormsNext.Drawing.LinearGradientBrush gradient)
                    foreach (var stop in gradient.GradientStops)
                        Assert.True(AppAppearanceService.ColorContrast(foreground, Color(stop.Color)) >= 4.5);
            }
            Assert.Equal(0, requests);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }
}
