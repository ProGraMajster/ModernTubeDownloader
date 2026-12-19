using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory, Trait("Fixture", "Stage3Q2")]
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
    public async Task LocalizedOptionsFitShell(string code, bool modern, int scale)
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
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current, null,
                new(), new(), PreferredVideoContainer.Mp4);
            var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = Root(form);
            Assert.Equal(scale, AppTypography.TextScale);
            Assert.Equal(code, text.Language);
            var errors = new List<string>();
            void Fits(Control control, string key)
            {
                Assert.Equal(raw[key], control.Text);
                var style = control.CurrentStyle;
                var wrap = control is Label { Multiline: true };
                var size = TextMeasurer.MeasureText(control.Text, style.GetFont(), style.GetFontSize(),
                    new System.Drawing.Size(wrap ? control.Width : int.MaxValue, int.MaxValue), AppTypography.TextStyle(control));
                var padding = control is Button ? 12 : 0;
                if (size.Height > control.Height + 1 || size.Width + padding > control.Width + 1)
                    errors.Add($"{key} {size.Width}x{size.Height} in {control.Width}x{control.Height}");
            }

            var search = Find<TextBox>(root, "AdvancedOptionSearch");
            Assert.Equal(raw["Advanced.FindOption"], search.Placeholder);
            Fits(Find<Button>(root, "AdvancedOptionFind"), "Advanced.FindNext");
            Fits(Find<Button>(root, "AdvancedOptionsApply"), "Advanced.Apply");
            Fits(Find<Button>(root, "AdvancedOptionsCancel"), "Common.Cancel");
            void Search(string query)
            {
                Ui(host, () => search.Text = query);
                Click(host, root, "AdvancedOptionFind");
            }
            void CheckLabel(string key)
            {
                var label = Assert.Single(Descendants(root).OfType<Label>(), c => c.Text == raw[key]);
                Fits(label, key);
                if (label.Parent == root)
                    Assert.True(label.Bottom <= root.Height && label.Right <= root.Width);
            }

            Search("--download-archive");
            Assert.Equal(raw["Archive.Mode"], Find<ComboBox>(root, "Archive.Mode").AccessibleName);
            CheckLabel("Archive.Mode");
            Search("--add-headers");
            var language = Find<TextBox>(root, "Network.Language");
            Assert.Equal(raw["Network.Language"], language.AccessibleName);
            CheckLabel("Network.Language");
            CheckLabel("Network.Endpoint");
            Search("--mtd-unmatched");
            CheckLabel("Advanced.NoMatchingOption");
            Ui(host, () => language.Text = "bad header!");
            Click(host, root, "AdvancedOptionsApply");
            Assert.False(modal.IsClosed);
            CheckLabel("Network.Invalid");
            Click(host, root, "AdvancedOptionsCancel");
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
            Assert.True(errors.Count == 0, string.Join(" / ", errors));
        }
        finally
        {
            AppTypography.SetScale(previous);
            await services.ShutdownAsync();
        }
    }
}
