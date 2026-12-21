using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private sealed class DelayedPage : IProcessRunner
    {
        internal readonly TaskCompletionSource<ProcessRunResult> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<CancellationToken> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Entered.SetResult(token);
            return Response.Task;
        }
    }

    [VerificationTheory, Trait("Fixture", "Stage3VIntegrity")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrivateConsentDoesNotSurviveEditOrVersionChange(bool late)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var paths = await MakeProfileAsync(CreateFixture(Stage3JQualification.RequireEvidence(), "delayed"), limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            using var host = ModernFormsTestHost.Create();
            var process = new DelayedPage();
            using var form = new ExpertPagesForm(new(paths, app.Tools, pageRunner: process), app,
                app.Tools.YtDlp.InstalledVersion!, null);
            host.Show(form, 940, 800);
            var root = Root(form);
            var source = Find<TextBox>(root, "PageSource");
            var consent = Find<CheckBox>(root, "PageApprove");
            var rows = Find<ComboBox>(root, "PageResponses");
            var data = Find<TextBox>(root, "PageData");
            Ui(host, () => source.Text = "https://example.invalid/");
            Ui(host, () => consent.Checked = true);
            Click(host, root, "PageRun");
            WaitForTool(host, () => process.Entered.Task.IsCompletedSuccessfully);
            if (late)
            {
                Ui(host, () => source.Text += "changed");
                Assert.True((await process.Entered.Task).IsCancellationRequested);
            }
            process.Response.SetResult(new(0, ["[generic] Dumping request to https://example.invalid/\nYQ==\n"], [], TimeSpan.Zero));
            WaitForTool(host, () => consent.Enabled);
            if (!late)
            {
                Assert.Single(rows.Items.Cast<object>());
                Click(host, root, "PageReveal");
                Assert.EndsWith("a", data.Text);
                Ui(host, () => Find<CheckBox>(root, "PageInclude").Checked = true);
                Ui(host, form.InvalidateVersion);
                Assert.False(consent.Enabled);
            }
            Assert.False(consent.Checked);
            Assert.Empty(rows.Items.Cast<object>());
            Assert.Empty(data.Text);
            foreach (var name in new[] { "PageRun", "PageReveal", "PageFolder", "PageSave" })
                Assert.False(Find<Button>(root, name).Enabled);
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory, Trait("Fixture", "Stage3V")]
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
    public async Task PrivatePageLayoutAndConsent(string code, bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(code);
        var previous = AppTypography.TextScale;
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            using var dialog = new ExpertPagesForm(new(app.Paths, app.Tools), app, "2026.12.06", null);
            var modal = host.ShowDialog(dialog, shell, new TestViewport(950, 815));
            var root = Root(dialog);
            Assert.Equal(scale, AppTypography.TextScale);
            Assert.Equal(code, app.Localization.Language);
            var source = Find<TextBox>(root, "PageSource");
            var approve = Find<CheckBox>(root, "PageApprove");
            var run = Find<Button>(root, "PageRun");
            var scope = Find<Label>(root, "PageScope");
            Assert.Equal(app.Localization.GetResources(code)["Pages.Scope"], scope.Text);
            Assert.False(approve.Enabled);
            Assert.False(run.Enabled);
            var url = "https://example.invalid/?test=QUERY_3V_PRIVATE" + new string('w', 3000);
            Ui(host, () => source.Text = url);
            Assert.Equal(url, source.Text);
            Assert.True(modal.Input.Focus(approve));
            modal.Input.PressKey(Keys.Space);
            Assert.True(run.Enabled);
            modal.Input.PressKey(Keys.Tab);
            Assert.Same(run, modal.FocusedControl);
            Ui(host, () => source.Text += "2");
            Assert.False(approve.Checked);
            Assert.False(run.Enabled);
            Assert.DoesNotContain("PRIVATE", Find<TextBox>(root, "PagePreview").Text);
            foreach (var width in new[] { 950, 690 })
            {
                modal.Resize(width, 690);
                host.ProcessPendingWork();
                var controls = scope.Parent!.Controls.Cast<Control>().ToArray();
                Assert.Equal(16, controls.Length);
                foreach (var control in controls)
                {
                    Assert.False(string.IsNullOrWhiteSpace(control.AccessibleName), control.AccessibleAutomationId);
                    Assert.True(control.Width > 0 && control.Height > 0);
                    Assert.DoesNotContain(controls, other => other != control && other.Bounds.IntersectsWith(control.Bounds));
                    if (control is not (Label or Button or CheckBox)) continue;
                    var style = control.CurrentStyle;
                    var size = TextMeasurer.MeasureText(control.Text, style.GetFont(), style.GetFontSize(),
                        new System.Drawing.Size(control is Label ? control.Width : int.MaxValue, int.MaxValue),
                        AppTypography.TextStyle(control));
                    var padding = control is CheckBox ? 32 : control is Button ? 10 : 0;
                    Assert.True(size.Height <= control.Height + 1 && size.Width + padding <= control.Width + 1,
                        $"{control.AccessibleAutomationId} {size.Width}x{size.Height} + {padding} in {control.Width}x{control.Height}");
                }
                Assert.Empty(Find<TextBox>(root, "PageData").Text);
            }
            Ui(host, () => approve.Checked = true);
            Ui(host, dialog.InvalidateVersion);
            Assert.False(approve.Checked);
            Assert.False(run.Enabled);
            Assert.False(Find<Button>(root, "PageReveal").Enabled);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally
        {
            AppTypography.SetScale(previous);
            await app.ShutdownAsync();
        }
    }
}
