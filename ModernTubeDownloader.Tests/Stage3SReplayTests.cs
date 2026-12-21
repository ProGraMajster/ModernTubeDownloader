using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private const string Analysis = "--simulate --print id --print format_id -- " + Url;
    private const string Both = "--no-exec --no-mark-watched";
    private const string Rules = "--alias --mtd-no-command --no-exec\n--mtd-no-command\n--no-mark-watched";

    // Probe and analysis use distinct runners. Only the test runner can supply local player pages.
    private sealed class ExpertReplay(string home, string origin, string version) : IProcessRunner, IAppLogger
    {
        internal int Probes, Starts;
        internal string[] Last = [];
        internal bool LargeTitle;
        public void Info(string message, string file = "", string member = "") { }
        public void Warning(string message, string file = "", string member = "") { }
        public void Error(string message, Exception? exception = null, string file = "", string member = "") { }
        public void Event(DiagnosticEvent entry)
        {
            if (entry.Stage == DiagnosticStage.Run && entry.Outcome == DiagnosticOutcome.Started)
                Interlocked.Increment(ref Probes);
        }

        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Equal("127.0.0.1", new Uri(origin).Host);
            Assert.True(request.StandardInputBytes.IsEmpty);
            Assert.Equal(512 * 1024, request.CaptureCharactersPerStream);
            Assert.Empty(Directory.GetFileSystemEntries(request.WorkingDirectory!));
            var args = request.Arguments.ToList();
            Assert.Equal(new[] { "--", Url }, args.TakeLast(2));
            Assert.Contains("--simulate", args);
            Assert.Contains("--no-js-runtimes", args);
            Assert.DoesNotContain(args, arg => arg.Contains("archive") || arg.Contains("sponsorblock") ||
                arg is "--no-simulate" or "--exec" or "--mark-watched" or "--load-info-json" or "--use-extractors" or
                    "--js-runtimes" or "--cookies" or "--config-locations" or "--alias" or "--mtd-no-command");
            args[1] = "<session>";
            Last = args.ToArray();
            args[1] = request.WorkingDirectory!;
            var folder = CreateFixture(home, "replay");
            var tracking = JsonSerializer.Serialize(new
            {
                videostatsPlaybackUrl = new { baseUrl = origin + "/playback?len=2" },
                videostatsWatchtimeUrl = new { baseUrl = origin + "/watchtime?len=2" }
            });
            foreach (var file in Directory.GetFiles(Environment.GetEnvironmentVariable("MTD_STAGE3O_PAGES")!, Id + "_*.dump"))
            {
                var page = File.ReadAllText(file).Replace("https://example.invalid/video.mp4", origin + "/p021.mp4")
                    .Replace("\"playabilityStatus\":", $"\"playbackTracking\":{tracking},\"playabilityStatus\":");
                if (LargeTitle) page = page.Replace("Controlled discussion", new string('A', 540000));
                File.WriteAllText(Path.Combine(folder, Path.GetFileName(file)), page);
            }
            var before = Directory.GetFileSystemEntries(folder);
            args.InsertRange(args.Count - 2, ["--load-pages", "--proxy", origin, "--no-quiet"]);
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(request with
            {
                WorkingDirectory = folder, Arguments = args, Started = () => Interlocked.Increment(ref Starts)
            }, token);
            Assert.Equal(before, Directory.GetFileSystemEntries(folder));
            var lines = result.StandardOutputText.ReplaceLineEndings("\n").Split('\n');
            var trace = lines.Concat(result.StandardErrorText.ReplaceLineEndings("\n").Split('\n')).ToArray();
            var reads = trace.Where(line => line.Contains("Loading request from")).ToArray();
            File.AppendAllText(Path.Combine(home, "observed.jsonl"), JsonSerializer.Serialize(new
            {
                version, Probes, Starts, Last, result.ExitCode, reads, result.OutputTruncated,
                output = lines.Where(l => l.Length < 100), errors = result.StandardErrorText[..Math.Min(result.StandardErrorText.Length, 800)]
            }) + "\n");
            Assert.True(result.IsSuccess, result.StandardErrorText);
            if (LargeTitle) return result;
            Assert.Equal(2, reads.Length);
            Assert.Contains(reads, line => line.Contains("_watchv="));
            Assert.Contains(reads, line => line.Contains("_player"));
            Assert.DoesNotContain(trace, line => line.Contains("Unable to load") || line.Contains("arking ") ||
                line.Contains("Executing command") || line.Contains("playback?") || line.Contains("watchtime?"));
            return result with { StandardOutput = [string.Join("\n", lines.Where(line =>
                !line.StartsWith("[youtube]") && !line.StartsWith("[info]")))] };
        }
    }

    [SkipReplayTheory, Trait("Fixture", "Stage3SStop")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestrictionAnalysisClosesItsConnectionOnCancelOrDeadline(bool timeout)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var paths = await MakeProfileAsync(CreateFixture(Stage3JQualification.RequireEvidence(), "stop"), token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            var clock = new DeadlineTestClock();
            var expert = new YtDlpExpertService(paths, app.Tools, clock: clock,
                utilityRunner: new WaitingProxy(((IPEndPoint)server.LocalEndpoint).Port));
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app, service: expert);
            host.Show(form, 940, 780);
            var body = Root(form);
            var runtime = Find<ComboBox>(body, "ExpertRuntime");
            Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList()
                .IndexOf(app.Tools.YtDlp.InstalledVersion!));
            Ui(host, () => Find<TextBox>(body, "ExpertArguments").Text = Both + " " + Analysis);
            Click(host, body, "ExpertRun");
            WaitForTool(host, server.Pending);
            using var peer = server.AcceptTcpClient();
            peer.ReceiveTimeout = 5000;
            using var headers = new StreamReader(peer.GetStream());
            Assert.StartsWith("CONNECT www.youtube.com:443", headers.ReadLine());
            while (headers.ReadLine() is { Length: > 0 }) { }
            clock.Advance(TimeSpan.FromSeconds(44));
            Assert.True(Find<Button>(body, "ExpertCancel").Enabled);
            Assert.False(Find<Button>(body, "ExpertRun").Enabled);
            if (timeout) clock.Advance(TimeSpan.FromSeconds(1));
            else Click(host, body, "ExpertCancel");
            WaitForTool(host, () => Find<Button>(body, "ExpertRun").Enabled);
            Assert.Equal(app.Localization[timeout ? "Expert.Timeout" : "Expert.Cancelled"], Find<Label>(body, "ExpertFacts").Text);
            try { Assert.Equal(-1, headers.Read()); }
            catch (IOException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { }
            Assert.False(server.Pending());
            Assert.Empty(ProcessActivity.Sample());
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-cli")));
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }

    [SkipReplayTheory, Trait("Fixture", "Stage3SStop")]
    [InlineData(524288)]
    public async Task LargeOutputIsDrainedAndReportedAsTruncated(int cap)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "cap");
        var paths = await MakeProfileAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var version = app.Tools.YtDlp.InstalledVersion!;
            var adapter = new ExpertReplay(home, "http://127.0.0.1:1", version) { LargeTitle = true };
            var expert = new YtDlpExpertService(paths, app.Tools, utilityRunner: adapter, probeLogger: adapter);
            var result = await expert.RunAsync(Both + " --simulate --print title -- " + Url, version, null, token);
            Assert.True(result.Process.OutputTruncated);
            Assert.Equal(cap, result.Process.StandardOutputText.Length);
            Assert.Empty(result.Files);
            Assert.Equal((1, 1), (adapter.Probes, adapter.Starts));
            Assert.Empty(ProcessActivity.Sample());
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-cli")));
        }
        finally { await app.ShutdownAsync(); }
    }

    private sealed class QueueAfterExpert(Stage3OReplay replay) : IProcessRunner
    {
        internal int Transfers;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToList();
            Assert.DoesNotContain("--no-exec", args);
            Assert.DoesNotContain("--no-mark-watched", args);
            if (args.Contains("--no-simulate"))
            {
                Transfers++;
                Assert.Equal("b", args[args.FindIndex(x => x is "--format" or "-f") + 1]);
            }
            return replay.RunAsync(request, token);
        }
    }

    [SkipReplayTheory, Trait("Fixture", "Stage3SReplay")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PaletteReviewsOneOperationThenRunsAnIndependentQueueJob(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(155));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), modern ? "modern" : "classic");
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.Use(async (http, next) => { requests.Enqueue(http.Request.Path); await next(); });
        server.MapGet("/playback", () => Results.Text("ok"));
        server.MapGet("/watchtime", () => Results.Text("ok"));
        server.MapMethods("/p021.mp4", ["GET", "HEAD"], () => Results.File(media[21], "video/mp4", enableRangeProcessing: true));
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        var replay = new Stage3OReplay(home);
        replay.Prepare(origin);
        var queue = new QueueAfterExpert(replay);
        var config = Path.Combine(home, "rules.conf");
        var sub = Directory.CreateDirectory(Path.Combine(home, "nested")).FullName;
        var child = Path.Combine(sub, "żółć.conf");
        await File.WriteAllTextAsync(config, Rules, token);
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: queue);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var version = app.Tools.YtDlp.InstalledVersion!;
            var adapter = new ExpertReplay(home, origin, version);
            var expert = new YtDlpExpertService(paths, app.Tools, utilityRunner: adapter, probeLogger: adapter);
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(modern ? "pl" : "en");
            var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b");
            await app.DownloadPresets.SaveAsync(null, "Ordinary", new(Media: intent), token);
            var settings = File.ReadAllBytes(paths.SettingsFile);
            var legacy = app.Settings.Current.LegacyArguments;
            using (var host = ModernFormsTestHost.Create())
            using (var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true))
            {
                TestWindowHost shell = null!;
                Ui(host, () => shell = host.Show(owner, 1200, 850));
                for (var pass = 0; pass < 2; pass++)
                {
                    using var form = new YtDlpExpertForm(app, chooseConfig: _ => Task.FromResult<string?>(config), service: expert);
                    TestWindowHost palette = null!, cli = null!;
                    owner.PresentCommandPalette = dialog => (palette = host.ShowDialog(dialog, shell)).DialogCompletion!;
                    owner.PresentExpert = () => (cli = host.ShowDialog(form, shell, new TestViewport(980, 810))).DialogCompletion!;
                    Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
                    shell.Input.PressKey(Keys.Control | Keys.K);
                    Pump(host, () => palette is not null);
                    Ui(host, () => Find<TextBox>(palette.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch").Text = "yt-dlp Expert CLI");
                    palette.Input.PressKey(Keys.Enter);
                    Pump(host, () => cli is not null);
                    var controls = Root(form);
                    var editor = Find<TextBox>(controls, "ExpertArguments");
                    var preview = Find<TextBox>(controls, "ExpertPreview");
                    var run = Find<Button>(controls, "ExpertRun");
                    var facts = Find<Label>(controls, "ExpertFacts");
                    var stdout = Find<TextBox>(controls, "ExpertStdout");
                    Assert.Equal("--help", editor.Text);
                    Assert.Empty(stdout.Text);
                    Assert.False(Find<Button>(controls, "ExpertReviewConfig").Enabled);
                    if (pass == 1) { Ui(host, form.Close); break; }
                    var runtime = Find<ComboBox>(controls, "ExpertRuntime");
                    Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(version));
                    var completed = 0;
                    void Idle()
                    {
                        Assert.Equal(completed, adapter.Probes);
                        Assert.Equal(completed, adapter.Starts);
                        Assert.Empty(requests);
                        Assert.Empty(replay.Calls);
                        Assert.Empty(app.Queue.Snapshot());
                        Assert.Empty(app.History.Snapshot());
                    }
                    void Analyze(params string[] flags)
                    {
                        Idle();
                        Assert.True(run.Enabled, preview.Text + " " + facts.Text);
                        Assert.DoesNotContain(Url, preview.Text);
                        var reviewed = preview.Text.Split('\n').Single(line => line.StartsWith("--ffmpeg-location")).Trim();
                        Click(host, controls, "ExpertRun");
                        WaitForTool(host, () => run.Enabled || !Find<Button>(controls, "ExpertCancel").Enabled);
                        Assert.Equal(Id + "\n18", stdout.Text.ReplaceLineEndings("\n").Trim());
                        Assert.Contains(version, facts.Text);
                        Assert.Equal(reviewed, string.Join(' ', adapter.Last[..^1]) + " <media URL>");
                        Assert.Equal(flags, adapter.Last.Where(a => a is "--no-exec" or "--no-mark-watched"));
                        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-cli")));
                        completed++;
                        Idle();
                    }
                    void Review(string button)
                    {
                        Click(host, controls, button);
                        WaitForTool(host, () => editor.Enabled);
                        Idle();
                    }
                    var search = Find<TextBox>(controls, "ExpertOptionSearch");
                    foreach (var flag in Both.Split(' '))
                    {
                        Ui(host, () => search.Text = flag);
                        Assert.Single(Find<ComboBox>(controls, "ExpertCatalog").Items.Cast<object>());
                        Click(host, controls, "ExpertInsert");
                        Assert.False(run.Enabled);
                    }
                    Assert.Equal(Both, editor.Text);
                    Ui(host, () => editor.Text += " " + Analysis);
                    Assert.Contains("--no-exec · CLI", preview.Text);
                    Idle();
                    Ui(host, () => editor.Text = Analysis);
                    Analyze();
                    foreach (var flags in new[] { "--no-mark-watched", "--no-exec", Both, Both + " " + Both })
                    {
                        Ui(host, () => editor.Text = flags + " " + Analysis);
                        Analyze(flags.Split(' '));
                    }
                    foreach (var flags in new[] { "", Both })
                    {
                        Ui(host, () => editor.Text = flags + " -t mp4 " + Analysis);
                        Assert.Contains(YtDlpBuiltInPresets.Mp4Sort, preview.Text);
                        Analyze(flags.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                    }
                    Ui(host, () => editor.Text = Analysis);
                    Review("ExpertImportConfig");
                    Assert.Contains("rules.conf --mtd-no-command", preview.Text);
                    Assert.Contains("--no-mark-watched · rules.conf", preview.Text);
                    Analyze(Both.Split(' '));
                    Ui(host, () => editor.Text = "--no-exec " + Analysis);
                    Assert.False(run.Enabled);
                    Assert.Equal(app.Localization["Expert.ConfigReviewNeeded"], preview.Text);
                    File.WriteAllText(config, "--config-locations nested/żółć.conf");
                    File.WriteAllText(child, Rules);
                    Review("ExpertReviewConfig");
                    Assert.Contains("żółć.conf --mtd-no-command", preview.Text);
                    Assert.Contains("--no-exec · CLI", preview.Text);
                    File.AppendAllText(child, "\n# different bytes");
                    Click(host, controls, "ExpertRun");
                    WaitForTool(host, () => editor.Enabled);
                    Assert.Equal(app.Localization["Expert.ConfigChanged"], facts.Text);
                    Assert.False(run.Enabled);
                    Idle();
                    Review("ExpertReviewConfig");
                    Analyze("--no-exec", "--no-mark-watched", "--no-exec");
                    File.WriteAllText(child, "--alias --mtd-unused '--exec CANARY'\n" + Rules);
                    Review("ExpertReviewConfig");
                    Assert.False(run.Enabled);
                    Assert.DoesNotContain("CANARY", facts.Text);
                    Click(host, controls, "ExpertClearConfig");
                    foreach (var illegal in new[] { "--exec CANARY --no-exec", "--no-exec --exec=CANARY",
                        "--mark-watched --no-mark-watched", "--no-mark-watched --mark-watched", "--no-exe", "--no-exec=CANARY" })
                    {
                        Ui(host, () => editor.Text = illegal + " " + Analysis);
                        Assert.False(run.Enabled);
                        Assert.NotEmpty(preview.Text);
                        Assert.DoesNotContain("CANARY", preview.Text);
                        Idle();
                    }
                    Ui(host, form.Close);
                }
            }
            Assert.Empty(requests);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
            Assert.Equal(settings, File.ReadAllBytes(paths.SettingsFile));
            Assert.Equal(legacy, app.Settings.Current.LegacyArguments);
            var preset = Assert.Single(await app.DownloadPresets.ReadAsync(token));
            Assert.Equal(intent, preset.Options.Media);
            var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                preset: DownloadPresetLibrary.Resolve(app.Settings.Current, preset, MediaTimeRange.Full));
            app.Queue.Add(job);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            Assert.Equal(1, queue.Transfers);
            Assert.Equal(["media 1"], replay.Calls);
            Assert.Contains("/p021.mp4", requests);
            Assert.All(requests, path => Assert.Equal("/p021.mp4", path));
            Assert.True(File.Exists(app.Queue.Find(job.Id)!.FinalFile));
            Assert.Equal(job.Id, Assert.Single(app.History.Snapshot()).QueueItemId);
        }
        finally { await app.ShutdownAsync(); }
    }
}
