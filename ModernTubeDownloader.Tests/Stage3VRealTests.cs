using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private sealed class PageLab : IProcessRunner
    {
        internal readonly string Lane = Path.Combine(RouteLab.Env("MTD_3U_ROOT"), "local-lab", "scratch", RouteLab.Env("MTD_3U_LANE"));
        internal readonly ConcurrentQueue<ProcessRunRequest> Calls = new();
        internal string Url => "http://127.0.0.1:" + int.Parse(File.ReadAllText(Path.Combine(Lane, "ready"))) +
            "/probe.html?test=QUERY_3V_PRIVATE";

        internal string[] Events()
        {
            using var stream = new FileStream(Path.Combine(Lane, "events"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        internal void Phase(string name) => File.WriteAllText(Path.Combine(Lane, "phase"), name);
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Calls.Enqueue(request);
            if (request.Arguments[^1] != Url || Path.GetFullPath(request.FileName) != Path.GetFullPath(RouteLab.Env("MTD_STAGE3A_YTDLP")))
                throw new InvalidOperationException();
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request with
            {
                FileName = RouteLab.Env("MTD_3U_PY"),
                Arguments = ["-I", "-B", RouteLab.Env("MTD_3U_RUNNER"), "run", RouteLab.Env("MTD_3U_ROOT"),
                    request.FileName, .. request.Arguments]
            }, token);
        }
    }

    private sealed class ReturnToQueue : IProcessRunner
    {
        internal int Transfers;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.DoesNotContain(request.Arguments, a => a is "--write-pages" or "--dump-pages" or "--print-traffic" ||
                a.Contains("QUERY_3V_PRIVATE"));
            if (request.Arguments.Contains("--no-simulate")) Transfers++;
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
        }
    }

    [VerificationTheory, Trait("Fixture", "Stage3VReal")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrivatePagesAndOrdinaryQueue(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "pages");
        var paths = await MakeProfileAsync(home, token);
        var lab = new PageLab();
        var transfer = new ReturnToQueue();
        var a = File.ReadAllBytes(Path.Combine(lab.Lane, "A"));
        var b = File.ReadAllBytes(Path.Combine(lab.Lane, "B"));
        Assert.Equal(1089, a.Length);
        Assert.Equal(743, b.Length);
        var one = Directory.CreateDirectory(Path.Combine(home, "selected")).FullName;
        var both = Directory.CreateDirectory(Path.Combine(home, "both")).FullName;
        var collision = Directory.CreateDirectory(Path.Combine(home, "partial")).FullName;
        var target = one;
        var console = Path.Combine(home, "ordinary.txt");
        using (var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: transfer))
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var settings = File.ReadAllBytes(paths.SettingsFile);
            var service = new YtDlpExpertService(paths, app.Tools, utilityRunner: lab, pageRunner: lab);
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(modern ? "pl" : "en");
            using (var host = ModernFormsTestHost.Create())
            using (var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true))
            using (var form = new YtDlpExpertForm(app, service: service))
            {
                var shell = host.Show(owner, 1250, 900);
                TestWindowHost palette = null!, cli = null!, modal = null!;
                owner.PresentCommandPalette = dialog => (palette = host.ShowDialog(dialog, shell)).DialogCompletion!;
                owner.PresentExpert = () => (cli = host.ShowDialog(form, shell, new TestViewport(980, 820))).DialogCompletion!;
                Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
                shell.Input.PressKey(Keys.Control | Keys.K);
                Pump(host, () => palette is not null);
                Ui(host, () => Find<TextBox>(palette.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch").Text = "yt-dlp Expert CLI");
                palette.Input.PressKey(Keys.Enter);
                Pump(host, () => cli is not null);
                var root = Root(form);
                var runtime = Find<ComboBox>(root, "ExpertRuntime");
                WaitForTool(host, () => runtime.Items.Count > 0);
                var index = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(app.Tools.YtDlp.InstalledVersion);
                Assert.True(index >= 0);
                Ui(host, () => runtime.SelectedIndex = index);
                form.ShowPages = dialog => (modal = host.ShowDialog(dialog, cli, new TestViewport(950, 815))).DialogCompletion!;
                form.PickPageFolder = _ => Task.FromResult<string?>(target);
                form.PickConsoleFile = _ => Task.FromResult<string?>(console);
                var editor = Find<TextBox>(root, "ExpertArguments");
                var original = "--print id --simulate -- " + lab.Url;
                Ui(host, () => editor.Text = original);
                var stdout = Find<TextBox>(root, "ExpertStdout");
                var stderr = Find<TextBox>(root, "ExpertStderr");
                void Ordinary(string phase)
                {
                    lab.Phase(phase);
                    Click(host, root, "ExpertRun");
                    WaitForTool(host, () => editor.Enabled);
                    Assert.Equal("probe-1", stdout.Text.Trim());
                    Assert.DoesNotContain("QUERY_3V_PRIVATE", stderr.Text);
                }
                Ordinary("normal-before");
                var existingWarning = stderr.Text;
                void Open(string query)
                {
                    Ui(host, () => Find<TextBox>(root, "ExpertOptionSearch").Text = query);
                    Click(host, root, "ExpertInsert");
                    Pump(host, () => modal is not null && !modal.IsClosed);
                }
                Open("--dump-pages");
                var panel = Root(Assert.IsType<ExpertPagesForm>(modal.FormRoot));
                var source = Find<TextBox>(panel, "PageSource");
                var preview = Find<TextBox>(panel, "PagePreview");
                var data = Find<TextBox>(panel, "PageData");
                var status = Find<TextBox>(panel, "PageStatus");
                var rows = Find<ComboBox>(panel, "PageResponses");
                var include = Find<CheckBox>(panel, "PageInclude");
                var approve = Find<CheckBox>(panel, "PageApprove");
                var run = Find<Button>(panel, "PageRun");
                var pick = Find<Button>(panel, "PageFolder");
                var save = Find<Button>(panel, "PageSave");
                void Press(string name) => Click(host, panel, "Page" + name);
                void Start(string phase)
                {
                    lab.Phase(phase);
                    Ui(host, () => source.Text = lab.Url);
                    Assert.DoesNotContain("QUERY_3V_PRIVATE", preview.Text);
                    Assert.Contains("--dump-pages", preview.Text);
                    Assert.Contains("--no-quiet", preview.Text);
                    Assert.False(run.Enabled);
                    Assert.False(approve.Checked);
                    Ui(host, () => approve.Checked = true);
                    Assert.True(run.Enabled);
                    Press("Run");
                    Assert.Empty(data.Text);
                }
                void End(int expected)
                {
                    WaitForTool(host, () => approve.Enabled);
                    Assert.True(rows.Items.Count == expected, status.Text);
                    Assert.False(approve.Checked);
                    Assert.Empty(data.Text);
                    Assert.DoesNotContain("PRIVATE", status.Text);
                    Assert.DoesNotContain("Próba", status.Text);
                }
                Start("single-app");
                End(1);
                Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(b)), status.Text);
                Ui(host, () => source.Text += "2");
                Assert.Empty(rows.Items.Cast<object>());
                Assert.False(run.Enabled);
                Start("repeat-app");
                End(2);
                Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(a)), status.Text);
                Assert.Equal(["normal-before B", "single-app B", "repeat-app A", "repeat-app B"], lab.Events());
                Press("Reveal");
                Assert.Contains("DPG Media Privacy Gate", data.Text);
                modal.Resize(810, 700);
                host.ProcessPendingWork();
                Assert.Empty(data.Text);
                Press("Reveal");
                Press("Next");
                Assert.Contains("513", data.Text);
                Ui(host, () => rows.SelectedIndex = 1);
                Assert.Empty(data.Text);
                Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(b)), status.Text);
                Assert.False(save.Enabled);
                Ui(host, () => include.Checked = true);
                void Review()
                {
                    Assert.True(pick.Enabled);
                    Press("Folder");
                    WaitForTool(host, () => pick.Enabled);
                    Assert.True(save.Enabled, status.Text);
                }
                void Save()
                {
                    Press("Save");
                    WaitForTool(host, () => pick.Enabled);
                    Assert.False(save.Enabled);
                }
                Review();
                Save();
                Assert.Single(Directory.GetFiles(one));
                Assert.Equal(b, File.ReadAllBytes(Path.Combine(one, "page-0002.dump")));
                Ui(host, () => rows.SelectedIndex = 0);
                Ui(host, () => include.Checked = true);
                target = both;
                Review();
                Save();
                Assert.Equal(a, File.ReadAllBytes(Path.Combine(both, "page-0001.dump")));
                Assert.Equal(b, File.ReadAllBytes(Path.Combine(both, "page-0002.dump")));
                target = collision;
                Review();
                var existing = Path.Combine(collision, "page-0001.dump");
                File.WriteAllText(existing, "original");
                Save();
                Assert.Equal("original", File.ReadAllText(existing));
                Assert.Equal(b, File.ReadAllBytes(Path.Combine(collision, "page-0002.dump")));
                Assert.Contains("page-0001.dump   ·   " + app.Localization["Expert.ExportFailed"], status.Text);
                Assert.Contains("page-0002.dump   ·   " + app.Localization["Pages.Saved"], status.Text);
                Assert.Equal(4, lab.Events().Length);
                Assert.Equal(3, lab.Calls.Count);
                Press("Clear");
                Assert.Empty(data.Text);
                Assert.Empty(status.Text);
                Assert.Empty(rows.Items.Cast<object>());
                Assert.False(Find<Button>(panel, "PageReveal").Enabled);
                Assert.False(include.Enabled);
                Assert.False(save.Enabled);
                Assert.True(modal.Input.Focus(source));
                modal.Input.PressKey(Keys.Control | Keys.Z);
                Assert.Empty(source.Text);
                Start("error-app");
                End(0);
                Assert.Contains("exit 1", status.Text);
                Start("wait-app");
                WaitForTool(host, () => lab.Events().Length == 6);
                Press("Cancel");
                WaitForTool(host, () => approve.Enabled);
                Assert.Empty(status.Text);
                Assert.Empty(rows.Items.Cast<object>());
                Press("Cancel");
                Pump(host, () => modal.IsClosed);
                Assert.Equal(original, editor.Text);
                Assert.Equal("probe-1", stdout.Text.Trim());
                Assert.Equal(existingWarning, stderr.Text);
                Click(host, root, "ExpertExport");
                WaitForTool(host, () => File.Exists(console) && new FileInfo(console).Length > 0);
                Open("--write-pages");
                panel = Root(Assert.IsType<ExpertPagesForm>(modal.FormRoot));
                Assert.Empty(Find<TextBox>(panel, "PageSource").Text);
                Assert.Empty(Find<ComboBox>(panel, "PageResponses").Items.Cast<object>());
                Assert.False(Find<Button>(panel, "PageSave").Enabled);
                Ui(host, () => Find<TextBox>(panel, "PageSource").Text = lab.Url);
                Ui(host, () => Find<CheckBox>(panel, "PageApprove").Checked = true);
                Assert.True(Find<Button>(panel, "PageRun").Enabled);
                Ui(host, () => runtime.SelectedIndex = 1 - index);
                Assert.Equal(1 - index, runtime.SelectedIndex);
                Assert.False(Find<Button>(panel, "PageRun").Enabled);
                Assert.False(Find<CheckBox>(panel, "PageApprove").Checked);
                Press("Cancel");
                Pump(host, () => modal.IsClosed);
                Ui(host, () => runtime.SelectedIndex = index);
                Ordinary("normal-after");
                Assert.Equal(["normal-before B", "single-app B", "repeat-app A", "repeat-app B",
                    "error-app B", "wait-app B", "normal-after B"], lab.Events());
                Assert.Equal(6, lab.Calls.Count);
                var calls = lab.Calls.ToArray();
                Assert.All(new[] { calls[0], calls[^1] }, request => Assert.DoesNotContain("--dump-pages", request.Arguments));
                foreach (var request in calls[1..^1])
                {
                    Assert.Equal(524288, request.CaptureCharactersPerStream);
                    Assert.True(request.StopOnCaptureLimit);
                    Assert.Null(request.StandardOutputLine);
                    Assert.Null(request.StandardErrorLine);
                    Assert.Equal("--", request.Arguments[^2]);
                    Assert.Equal(lab.Url, request.Arguments[^1]);
                    Assert.Equal(1, request.Arguments.Count(arg => arg == "--dump-pages"));
                    foreach (var arg in new[] { "--no-quiet", "--simulate", "--ignore-config", "--no-cache-dir",
                        "--no-cookies", "--no-cookies-from-browser", "--no-js-runtimes", "--no-plugin-dirs", "--no-check-formats" })
                        Assert.Contains(arg, request.Arguments);
                    Assert.DoesNotContain(request.Arguments, arg => arg is "--print" or "--quiet" or "--write-pages" or
                        "--print-traffic" or "--proxy" or "--geo-verification-proxy" or "--xff" or "--impersonate" or "--no-check-certificates");
                    Assert.False(Directory.Exists(request.WorkingDirectory));
                }
                Ui(host, form.Close);
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
            Assert.Equal(settings, File.ReadAllBytes(paths.SettingsFile));
            var ordinary = new ConcurrentQueue<(string, string, string)>();
            await using var media = await StartServer(await GenerateAsync(home, token), ordinary, token);
            var job = DownloadPreparation.PrepareVideo(new() { Id = "p021", Title = "direct", WebpageUrl = media.Urls.Single() + "/p021.mp4" },
                QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                media: new(YtDlpFormatMode.Native, "b"), hasExplicitMedia: true);
            app.Queue.Add(job);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            Assert.Equal(1, transfer.Transfers);
            Assert.Equal(job.Id, Assert.Single(app.History.Snapshot()).QueueItemId);
            Assert.True(File.Exists(app.Queue.Find(job.Id)!.FinalFile));
        }
        finally { await app.ShutdownAsync(); }
        var markers = new[] { "QUERY_3V_PRIVATE", "ERROR_3V_PRIVATE", "NAME_3V_PRIVATE", "DPG Media Privacy Gate", "Próba 3V 日本" };
        Assert.Contains("probe-1", File.ReadAllText(console));
        foreach (var file in Directory.EnumerateFiles(paths.RootDirectory, "*", SearchOption.AllDirectories).Append(console))
        {
            var bytes = File.ReadAllBytes(file);
            foreach (var value in markers.Concat(markers.Select(s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))))
                .Concat([Convert.ToBase64String(a), Convert.ToBase64String(b)]))
            {
                Assert.False(file.Contains(value) || bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) >= 0 ||
                    bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)) >= 0, "Private marker in profile.");
            }
        }
    }
}
