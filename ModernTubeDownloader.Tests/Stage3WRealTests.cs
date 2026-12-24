using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [VerificationTheory, Trait("Fixture", "Stage3WReal")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PresentationInExpert(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "presentation");
        var paths = await MakeProfileAsync(home, limit.Token);
        var lab = new PageLab();
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            var service = new YtDlpExpertService(paths, app.Tools, utilityRunner: lab);
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(modern ? "pl" : "en");
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            using var form = new YtDlpExpertForm(app, service: service);
            var shell = host.Show(owner, 1250, 900);
            TestWindowHost palette = null!, cli = null!;
            owner.PresentCommandPalette = dialog => (palette = host.ShowDialog(dialog, shell)).DialogCompletion!;
            owner.PresentExpert = () => (cli = host.ShowDialog(form, shell, new TestViewport(980, 820))).DialogCompletion!;
            Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
            shell.Input.PressKey(Keys.Control | Keys.K);
            Pump(host, () => palette is not null);
            Ui(host, () => Find<TextBox>(Root(palette.FormRoot!), "CommandPaletteSearch").Text = "yt-dlp Expert CLI");
            palette.Input.PressKey(Keys.Enter);
            Pump(host, () => cli is not null);
            var root = Root(form);
            var version = Find<ComboBox>(root, "ExpertRuntime");
            WaitForTool(host, () => version.Items.Count > 0);
            var index = version.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(app.Tools.YtDlp.InstalledVersion);
            Assert.True(index >= 0);
            var editor = Find<TextBox>(root, "ExpertArguments");
            var activity = Find<CheckBox>(root, "ExpertShowActivity");
            var direction = Find<ComboBox>(root, "ExpertDirection");
            var output = Find<TextBox>(root, "ExpertStdout");
            var error = Find<TextBox>(root, "ExpertStderr");
            var preview = Find<TextBox>(root, "ExpertPreview");
            var title = form.Text;
            var ownerTitle = owner.Text;
            Ui(host, () =>
            {
                version.SelectedIndex = index;
                editor.Text = "--print title --simulate -- " + lab.Url;
            });
            var initial = preview.Text;
            Assert.DoesNotContain("PRIVATE", initial);
            string? firstOutput = null;
            string[]? firstArgs = null;
            foreach (var (enabled, reading) in new[] { (false, 0), (true, 0), (false, 1), (true, 2), (false, 0) })
            {
                Ui(host, () => { activity.Checked = enabled; direction.SelectedIndex = reading; });
                Assert.Equal(initial, preview.Text);
                var count = lab.Calls.Count;
                lab.Phase("wait-" + count);
                Click(host, root, "ExpertRun");
                WaitForTool(host, () => lab.Events().Length > count);
                Assert.Equal(enabled ? title + " · " + app.Localization["Expert.Running"] : title, form.Text);
                Assert.Equal(ownerTitle, owner.Text);
                Assert.DoesNotContain("PRIVATE", form.Text);
                var request = lab.Calls.Last();
                Assert.Equal(524288, request.CaptureCharactersPerStream);
                Assert.DoesNotContain(request.Arguments, s => s is "--console-title" or "--bidi-workaround");
                var args = request.Arguments.Select(s => s == request.WorkingDirectory ? "<session>" : s).ToArray();
                firstArgs ??= args;
                Assert.Equal(firstArgs, args);
                WaitForTool(host, () => editor.Enabled);
                Assert.Equal(title, form.Text);
                Assert.Contains("Próba 3V 日本 (1)", output.Text);
                firstOutput ??= output.Text;
                Assert.Equal(firstOutput, output.Text);
                Assert.Contains("0", Find<Label>(root, "ExpertFacts").Text);
                Assert.Equal(count + 1, lab.Calls.Count);
                Assert.Equal(count + 1, lab.Events().Length);
            }
            var log = Path.Combine(home, "console.txt");
            form.PickConsoleFile = _ => Task.FromResult<string?>(log);
            Ui(host, () => direction.SelectedIndex = 2);
            Click(host, root, "ExpertExport");
            WaitForTool(host, () => File.Exists(log) && new FileInfo(log).Length > 0);
            Assert.Equal($"yt-dlp {app.Tools.YtDlp.InstalledVersion} · exit 0\n\nstdout\n{output.Text}\n\nstderr\n{error.Text}", File.ReadAllText(log));
            Assert.Equal(5, lab.Events().Length);
            Ui(host, () => activity.Checked = true);
            lab.Phase("error-app");
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => editor.Enabled);
            Assert.Equal(title, form.Text);
            lab.Phase("wait-cancel");
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => lab.Events().Length == 7);
            Assert.NotEqual(title, form.Text);
            Ui(host, () => app.Localization.SetLanguage("de-DE"));
            Assert.Equal(title + " · " + app.Localization["Expert.Running"], form.Text);
            Click(host, root, "ExpertCancel");
            WaitForTool(host, () => editor.Enabled);
            Assert.Equal(title, form.Text);
            Assert.Empty(output.Text);
            Assert.False(Find<Button>(root, "ExpertExport").Enabled);
            Assert.Equal(7, lab.Calls.Count);
            Assert.All(lab.Events(), row => Assert.EndsWith(" B", row));
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, limit.Token));
        }
        finally { await app.ShutdownAsync(); }
    }

    [VerificationTheory, Trait("Fixture", "Stage3WStale")]
    [InlineData("version")]
    [InlineData("close")]
    [InlineData("timeout")]
    public async Task LateConsoleResultCannotRestoreActivity(string stop)
    {
        var close = stop == "close";
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var paths = await MakeProfileAsync(CreateFixture(Stage3JQualification.RequireEvidence(), "late"), limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            var runner = new DelayedPage();
            var clock = new DeadlineTestClock();
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, clock: clock, utilityRunner: runner));
            var modal = host.Show(form, 980, 820);
            var root = Root(form);
            var version = Find<ComboBox>(root, "ExpertRuntime");
            WaitForTool(host, () => version.Items.Count == 2);
            var index = version.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(app.Tools.YtDlp.InstalledVersion);
            var title = form.Text;
            Ui(host, () =>
            {
                version.SelectedIndex = index;
                Find<CheckBox>(root, "ExpertShowActivity").Checked = true;
            });
            Click(host, root, stop == "timeout" ? "ExpertRun" : "ExpertReadClients");
            WaitForTool(host, () => runner.Entered.Task.IsCompletedSuccessfully);
            Assert.NotEqual(title, form.Text);
            if (stop == "timeout")
            {
                clock.Advance(TimeSpan.FromSeconds(44));
                Assert.False((await runner.Entered.Task).IsCancellationRequested);
                Assert.NotEqual(title, form.Text);
                clock.Advance(TimeSpan.FromSeconds(1));
            }
            else if (close) Ui(host, form.Close);
            else Ui(host, () => version.SelectedIndex = 1 - index);
            Assert.True((await runner.Entered.Task).IsCancellationRequested);
            if (stop != "timeout") Assert.Equal(title, form.Text);
            runner.Response.SetResult(new(0, ["PRIVATE LATE"], [], TimeSpan.Zero));
            if (close) Pump(host, () => modal.IsClosed);
            else WaitForTool(host, () => Find<TextBox>(root, "ExpertArguments").Enabled);
            Assert.Equal(title, form.Text);
            if (stop == "timeout") Assert.Equal(app.Localization["Expert.Timeout"], Find<Label>(root, "ExpertFacts").Text);
            Assert.Empty(Find<TextBox>(root, "ExpertStdout").Text);
            Assert.Empty(Find<ComboBox>(root, "ExpertClients").Items.Cast<object>());
        }
        finally { await app.ShutdownAsync(); }
    }
}
