using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3TPolicy")]
    public void HttpClientCopyCoversEachActiveLanguage()
    {
        var catalog = new LocalizationService("en");
        Assert.Equal(16, catalog.AvailableLanguages.Count());
        foreach (var language in catalog.AvailableLanguages)
        {
            var raw = catalog.GetResources(language);
            foreach (var suffix in new[] { "Hint", "Read", "Use", "Clear", "Pending", "ListNeeded", "Invalid",
                         "Value", "Once", "File", "Scope", "Environment", "Effect" })
            {
                var value = raw["Expert.Client" + suffix];
                Assert.False(string.IsNullOrWhiteSpace(value));
                Assert.Equal(value, string.Format(catalog.Culture, value, Array.Empty<object>()));
            }
            Assert.Contains("--impersonate", raw["Expert.ClientOnce"]);
            Assert.Contains("--no-cache-dir", raw["Expert.ClientEnvironment"]);
        }
    }

    [HttpProfileTheory, Trait("Fixture", "Stage3TUI")]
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
    public async Task LocalizedClientKeyboardAndLayout(string code, bool modern, int scale)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), $"keys-{code}-{modern}-{scale}");
        var paths = await MakeProfileAsync(home, limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        var previous = AppTypography.TextScale;
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            var runner = new ClientProcesses(home);
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(code);
            var raw = app.Localization.GetResources(code);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, utilityRunner: runner));
            var cli = host.ShowDialog(form, shell, new TestViewport(980, 820));
            var root = Root(form);
            var runtime = Find<ComboBox>(root, "ExpertRuntime");
            Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList()
                .IndexOf(app.Tools.YtDlp.InstalledVersion!));
            var search = Find<TextBox>(root, "ExpertOptionSearch");
            var editor = Find<TextBox>(root, "ExpertArguments");
            var preview = Find<TextBox>(root, "ExpertPreview");
            var run = Find<Button>(root, "ExpertRun");
            var read = Find<Button>(root, "ExpertReadClients");
            var rows = Find<ComboBox>(root, "ExpertClients");
            var insert = Find<Button>(root, "ExpertUseClient");
            var clear = Find<Button>(root, "ExpertClearClient");
            Assert.Equal(scale, AppTypography.TextScale);
            Assert.Equal(code, app.Localization.Language);
            Assert.True(search.Bottom <= read.Top && read.Right <= rows.Left && rows.Right <= insert.Left &&
                insert.Right <= clear.Left && clear.Right <= root.Width && clear.Bottom <= editor.Top);
            Assert.True(editor.Bottom <= preview.Top && preview.Bottom <= run.Top && run.Bottom < root.Height);
            Assert.Equal(ScrollBars.Both, preview.ScrollBars);
            void Fits(Control control, string text, int padding)
            {
                var style = control.CurrentStyle;
                var size = TextMeasurer.MeasureText(text, style.GetFont(), style.GetFontSize(),
                    new System.Drawing.Size(int.MaxValue, int.MaxValue), AppTypography.TextStyle(control));
                Assert.True(size.Width + padding <= control.Width && size.Height <= control.Height,
                    $"{text} {size.Width}x{size.Height} + {padding} in {control.Width}x{control.Height}");
            }
            foreach (var button in new[] { read, insert, clear })
            {
                Assert.Contains(raw["Expert.ClientHint"], button.AccessibleName);
                Assert.Contains(button.Text, button.AccessibleName);
                Fits(button, button.Text, 12);
            }
            var analysis = "--simulate --print id -- http://127.0.0.1/probe.html";
            Ui(host, () => editor.Text = analysis);
            Ui(host, () => search.Text = raw["Expert.ClientHint"]);
            Assert.Contains("--impersonate", Assert.Single(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>()).ToString());
            Assert.True(cli.Input.Focus(search));
            cli.Input.PressKey(Keys.Enter);
            host.ProcessPendingWork();
            Assert.Equal(raw["Expert.ClientListNeeded"], Find<Label>(root, "ExpertFacts").Text);
            Assert.Same(read, cli.FocusedControl);
            Assert.Empty(runner.Calls);
            cli.Input.PressKey(Keys.Space);
            WaitForTool(host, () => editor.Enabled);
            Assert.Contains(ProfileListing, Assert.Single(runner.Calls));
            Assert.Equal(analysis, editor.Text);
            Assert.Equal(-1, rows.SelectedIndex);
            Assert.True(cli.Input.Focus(rows));
            cli.Input.PressKey(Keys.Down);
            Assert.True(rows.SelectedIndex >= 0);
            var longest = rows.Items.Cast<YtDlpClientProfile>().First(r => r.Value == "safari-26.0.1:macos-26");
            foreach (var row in rows.Items.Cast<YtDlpClientProfile>()) Fits(rows, row.ToString(), 40);
            Ui(host, () => rows.SelectedIndex = rows.Items.IndexOf(longest));
            Assert.Contains(longest.ToString(), rows.AccessibleName);
            Assert.False(run.Enabled);
            Assert.True(cli.Input.Focus(insert));
            cli.Input.PressKey(Keys.Space);
            Assert.Equal("--impersonate " + longest.Value + " " + analysis, editor.Text);
            Assert.Contains(raw["Expert.ClientEffect"], preview.Text.ReplaceLineEndings("\n"));
            Assert.Contains(longest.ToString(), preview.Text);
            Assert.DoesNotContain("127.0.0.1", preview.Text);
            Assert.True(run.Enabled);
            Assert.True(cli.Input.Focus(clear));
            cli.Input.PressKey(Keys.Space);
            Assert.Equal(analysis, editor.Text);
            Assert.DoesNotContain("--impersonate", preview.Text);
            Assert.Single(runner.Calls);
            Ui(host, form.Close);
        }
        finally
        {
            AppTypography.SetScale(previous);
            await app.ShutdownAsync();
        }
    }
}
