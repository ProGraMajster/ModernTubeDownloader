using System.ComponentModel;
using System.Diagnostics;
using ModernFormsNext;
using ModernFormsNext.Accessibility;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using SkiaSharp;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData("pl", "Wesprzyj projekt", AppThemeMode.Dark)]
    [InlineData("en", "Support the project", AppThemeMode.Light)]
    public async Task DashboardSupport03BrowserOnlyOpensOnExplicitActivation(string language, string label, AppThemeMode theme)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(theme);
        try
        {
            app.Appearance.Profile.InterfaceMode = AppInterfaceMode.ModernDashboard;
            app.Localization.SetLanguage(language);
            var requests = new List<ProcessStartInfo>();
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: false, backgroundActivation: true) { StartSupportBrowser = requests.Add };
            TestWindowHost window = null!;
            Ui(host, () => window = host.Show(owner, 1440, 900));
            var root = owner.Controls.Owner;
            var support = Find<Button>(root, "NavSupport");
            var help = Find<Button>(root, "NavHelp");
            var previous = owner.CurrentPage;
            var current = Find<Button>(root, "Nav" + previous);
            Assert.Equal(label, support.AccessibleName);
            Assert.True(window.Input.Focus(Find<Button>(root, "NavSettings")));
            window.Input.PressKey(Keys.Tab);
            Assert.Same(support, window.FocusedControl);
            Assert.Empty(requests);

            void Activate(Action action, int count)
            {
                action();
                host.ProcessPendingWork();
                Assert.Equal(count, requests.Count);
                var request = requests[^1];
                Assert.Equal(ExpectedSupportUrl, request.FileName);
                Assert.True(request.UseShellExecute);
                Assert.Empty(request.Arguments);
                Assert.Empty(request.ArgumentList);
                Assert.Equal(previous, owner.CurrentPage);
                Assert.True(current.AccessibilityObject.State.HasFlag(AccessibleStates.Selected));
                Assert.False(support.AccessibilityObject.State.HasFlag(AccessibleStates.Selected));
            }
            Activate(() => window.Input.PressKey(Keys.Enter), 1);
            Activate(() => window.Input.PressKey(Keys.Space), 2);
            window.Input.PressKey(Keys.Tab);
            Assert.Same(help, window.FocusedControl);
            Activate(() => window.Input.Click(support), 3);
            Activate(() => window.Input.Click(Assert.Single(support.Controls.OfType<AppVectorIcon>())), 4);

            var copied = new List<string>();
            owner.StartSupportBrowser = request => { requests.Add(request); throw new Win32Exception(1155); };
            owner.CopySupportUrl = url => { copied.Add(url); return Task.CompletedTask; };
            TestWindowHost? modal = null;
            owner.PresentSupportDialog = dialog =>
            {
                Assert.Contains(app.Localization["Support.Failed"], dialog.Message);
                Assert.Contains(ExpectedSupportUrl, dialog.Message);
                return (modal = host.ShowDialog(dialog, window)).DialogCompletion!;
            };
            Click(host, root, "NavSupport");
            Pump(host, () => modal is not null);
            Assert.Empty(copied);
            Click(host, modal!.FormRoot!.Controls.Owner, "SupportConfirm");
            Pump(host, () => modal.IsClosed && copied.Count == 1);
            Assert.Equal(ExpectedSupportUrl, Assert.Single(copied));
            Assert.Equal(5, requests.Count);
            Assert.Equal(previous, owner.CurrentPage);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.25)]
    public void DashboardSupport03SidebarFitsAllLanguagesAtDeviceScale(double dpi)
    {
        using var fixture = new Fixture();
        using var host = ModernFormsTestHost.Create();
        var old = AppearancePresentation.Current;
        var oldScale = AppTypography.TextScale;
        try
        {
            var paths = AppPaths.Create(fixture.Root);
            paths.EnsureCreated();
            var settings = new SettingsService(paths, new NullAppLogger());
            settings.Current.ThemeMode = AppThemeMode.Dark;
            using var appearance = new AppAppearanceService(settings, new NullAppLogger());
            var profile = appearance.Profile;
            profile.InterfaceMode = AppInterfaceMode.ModernDashboard;
            profile.Global.Animations = false;
            profile.ModernDashboardShell.Sidebar = DashboardSidebarMode.Expanded;
            appearance.Initialize();
            AppTypography.SetScale(100);
            var text = new LocalizationService("pl");
            Assert.Equal(16, text.AvailableLanguages.Count);
            using var pages = new Panel();
            using var shell = new AppShellHost(pages, text, new NullAppLogger());
            shell.Apply(AppInterfaceMode.ModernDashboard);
            using var form = new Form();
            form.Controls.Add(shell);
            var window = host.Show(form, new TestViewport(980, 740, dpi));
            var sidebar = Find<Panel>(shell, "NavigationSidebar");
            var support = Find<Button>(sidebar, "NavSupport");
            var help = Find<Button>(sidebar, "NavHelp");
            var about = Find<Button>(sidebar, "NavAbout");
            foreach (var language in text.AvailableLanguages)
            {
                Ui(host, () => { text.SetLanguage(language); shell.RefreshChrome(); });
                Assert.True(support.Visible && support.Enabled && support.TabStop);
                Assert.Equal(text.GetResources(language)["Nav.Support"], support.Text);
                Assert.Equal(support.Text, support.AccessibleName);
                Assert.Equal(help.Size, support.Size);
                Assert.Equal(help.Left, support.Left);
                Assert.Equal(help.Padding, support.Padding);
                Assert.Equal(help.Top - support.Bottom, about.Top - help.Bottom);
                Assert.True(support.Top > Find<Button>(sidebar, "NavSettings").Bottom && support.Bottom < help.Top);
                Assert.InRange(sidebar.DisplayRectangle.Bottom - about.Bottom, 36, 48);
                Assert.True(support.Width >= DashboardVisual.TextWidth(support, support.Text) + support.Padding.Horizontal + 2);
                var heart = Assert.Single(support.Controls.OfType<AppVectorIcon>());
                Assert.Equal(Assert.Single(help.Controls.OfType<AppVectorIcon>()).Bounds, heart.Bounds);
                Assert.Equal(help.StyleFocused.Border.GetWidth(), support.StyleFocused.Border.GetWidth());
                Assert.Equal(help.StyleHover.GetForegroundColor(), support.StyleHover.GetForegroundColor());
                Assert.Equal(help.StylePressed.GetForegroundColor(), support.StylePressed.GetForegroundColor());
                if (language is "pl" or "en")
                {
                    using var capture = window.CaptureRenderedSnapshot();
                    heart.Visible = false;
                    using var withoutHeart = window.CaptureRenderedSnapshot();
                    Assert.False(capture.CopyPixels().SequenceEqual(withoutHeart.CopyPixels()), "The heart was not painted.");
                    heart.Visible = true;
                    support.Text = "";
                    using var withoutText = window.CaptureRenderedSnapshot();
                    Assert.False(capture.CopyPixels().SequenceEqual(withoutText.CopyPixels()), "The support label was not painted.");
                    support.Text = support.AccessibleName!;
                    if (Environment.GetEnvironmentVariable("MTD_03_SUPPORT") is not { Length: > 0 } directory) continue;
                    Directory.CreateDirectory(directory);
                    using var image = SKImage.FromEncodedData(capture.EncodePng());
                    using var crop = image.Subset(SKRectI.Create((int)Math.Round(sidebar.Width * dpi), image.Height));
                    using var data = crop.Encode(SKEncodedImageFormat.Png, 100);
                    using var output = File.Open(System.IO.Path.Combine(directory, $"sidebar-{language}-{(int)(dpi * 100)}.png"), FileMode.CreateNew);
                    data.SaveTo(output);
                }
            }
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { AppearancePresentation.Current = old; AppTypography.SetScale(oldScale); }
    }
}
