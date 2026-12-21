using System.Collections.Concurrent;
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
using ModernTubeDownloader.Utilities;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class HttpProfileTheoryAttribute : TheoryAttribute
{
    public HttpProfileTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is null ||
            Environment.GetEnvironmentVariable("MTD_STAGE3A_YTDLP") is null) Skip = "Supply a reviewed executable and a fresh evidence root.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    private const string ChromeProfile = "chrome-152:windows-10";
    private const string FirefoxProfile = "firefox-155:windows-10";
    private const string ProfileCommand = "--impersonate " + ChromeProfile;
    private const string ProfileListing = "--list-impersonate-targets";
    private sealed record ClientObservation(string Path, string Method, string Family, bool Hint, bool Language, bool Credentials);

    private static async Task<WebApplication> StartClientOrigin(ConcurrentQueue<ClientObservation> requests, CancellationToken token)
    {
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var server = builder.Build();
        server.Use(async (http, next) =>
        {
            var headers = http.Request.Headers;
            var agent = headers.UserAgent.ToString();
            requests.Enqueue(new(http.Request.Path, http.Request.Method,
                agent.Contains("Firefox/") ? "firefox" : agent.Contains("Chrome/") ? "chrome" : "other",
                headers.ContainsKey("Sec-CH-UA"), headers.ContainsKey("Accept-Language"),
                headers.ContainsKey("Authorization") || headers.ContainsKey("Cookie") || headers.ContainsKey("Proxy-Authorization")));
            await next();
        });
        server.MapGet("/probe.html", () => Results.Text("""
            <!doctype html><html><head><title>MTD local fixture</title></head><body><video controls width="160" height="96"><source src="/media.mp4" type="video/mp4"></video></body></html>
            """, "text/html"));
        await server.StartAsync(token);
        return server;
    }

    private sealed class ClientProcesses(string home) : IProcessRunner, IAppLogger
    {
        internal readonly ConcurrentQueue<string[]> Calls = new();
        internal int Probes;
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
            Assert.True(request.StandardInputBytes.IsEmpty);
            Assert.Equal(524288, request.CaptureCharactersPerStream);
            Assert.DoesNotContain(request.Arguments, a => a is "--user-agent" or "--add-headers" or "--print-traffic" or
                "--load-pages" or "--proxy" or "--cookies" or "--js-runtimes" or "--no-check-certificates" or "--load-info-json");
            var args = request.Arguments.ToArray();
            Assert.Equal("--ffmpeg-location", args[0]);
            args[1] = "<session>";
            Calls.Enqueue(args);
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
            File.AppendAllText(Path.Combine(home, "launches.jsonl"), JsonSerializer.Serialize(new
            {
                args, result.ExitCode, seconds = result.Duration.TotalSeconds, result.OutputTruncated
            }) + "\n");
            return result;
        }
    }

    private sealed class TransferAfterClient : IProcessRunner
    {
        internal int Transfers;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.DoesNotContain(request.Arguments, a => a.Contains("impersonate") || a is "--no-exec" or "--no-mark-watched");
            if (request.Arguments.Contains("--no-simulate")) Transfers++;
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
        }
    }

    [HttpProfileTheory, Trait("Fixture", "Stage3TReplay")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HttpClientSelectionInPaletteAndIndependentTransfer(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(135));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), modern ? "modern" : "classic");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<ClientObservation>();
        await using var server = await StartClientOrigin(requests, token);
        var url = server.Urls.Single() + "/probe.html";
        var analysis = "--simulate --print id --print format_id -- " + url;
        var config = Path.Combine(home, "rules.conf");
        var child = Path.Combine(home, "żółć.conf");
        await File.WriteAllTextAsync(config, "--config-locations żółć.conf", token);
        await File.WriteAllTextAsync(child, Rules, token);
        var transfer = new TransferAfterClient();
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: transfer);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var version = app.Tools.YtDlp.InstalledVersion!;
            var runner = new ClientProcesses(home);
            var expert = new YtDlpExpertService(paths, app.Tools, utilityRunner: runner, probeLogger: runner);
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
                Ui(host, () => shell = host.Show(owner, 1200, 900));
                for (var pass = 0; pass < 2; pass++)
                {
                    using var form = new YtDlpExpertForm(app, chooseConfig: _ => Task.FromResult<string?>(config), service: expert);
                    TestWindowHost palette = null!, cli = null!;
                    owner.PresentCommandPalette = dialog => (palette = host.ShowDialog(dialog, shell)).DialogCompletion!;
                    owner.PresentExpert = () => (cli = host.ShowDialog(form, shell, new TestViewport(980, 820))).DialogCompletion!;
                    Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
                    shell.Input.PressKey(Keys.Control | Keys.K);
                    Pump(host, () => palette is not null);
                    Ui(host, () => Find<TextBox>(palette.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch").Text = "yt-dlp Expert CLI");
                    palette.Input.PressKey(Keys.Enter);
                    Pump(host, () => cli is not null);
                    var root = Root(form);
                    var editor = Find<TextBox>(root, "ExpertArguments");
                    var run = Find<Button>(root, "ExpertRun");
                    var preview = Find<TextBox>(root, "ExpertPreview");
                    var facts = Find<Label>(root, "ExpertFacts");
                    var stdout = Find<TextBox>(root, "ExpertStdout");
                    var choices = Find<ComboBox>(root, "ExpertClients");
                    Assert.Empty(choices.Items.Cast<object>());
                    Assert.Equal("--help", editor.Text);
                    Assert.Empty(stdout.Text);
                    if (pass == 1)
                    {
                        Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
                        Assert.False(run.Enabled);
                        Ui(host, form.Close);
                        break;
                    }
                    var runtime = Find<ComboBox>(root, "ExpertRuntime");
                    Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(version));
                    var original = Both + " " + analysis;
                    Ui(host, () => editor.Text = original);
                    var search = Find<TextBox>(root, "ExpertOptionSearch");
                    foreach (var query in new[] { modern ? "profil klienta" : "client profile", "--impersonate" })
                    {
                        Ui(host, () => search.Text = query);
                        Assert.Contains("--impersonate", Assert.Single(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>()).ToString());
                    }
                    Click(host, root, "ExpertInsert");
                    Assert.Empty(runner.Calls);
                    Assert.Equal(0, runner.Probes);
                    var readTime = System.Diagnostics.Stopwatch.StartNew();
                    Click(host, root, "ExpertReadClients");
                    WaitForTool(host, () => editor.Enabled);
                    File.WriteAllText(Path.Combine(home, "list-wall.json"), JsonSerializer.Serialize(readTime.Elapsed.TotalSeconds));
                    Assert.Equal(original, editor.Text);
                    Assert.Contains(version, facts.Text);
                    Assert.Contains("curl_cffi", stdout.Text);
                    Assert.Contains(ProfileListing, Assert.Single(runner.Calls));
                    Assert.Empty(requests);
                    Assert.Equal(-1, choices.SelectedIndex);
                    var rows = choices.Items.Cast<YtDlpClientProfile>().ToList();
                    Assert.NotEmpty(rows);
                    Assert.All(rows, row => Assert.Equal(version, row.Release.Version));
                    Assert.Contains(rows, row => row.Value == "safari-26.0.1:macos-26");
                    var count = 0;
                    void Idle()
                    {
                        Assert.Equal(count + 1, runner.Calls.Count);
                        Assert.Equal(count + 1, runner.Probes);
                        Assert.Equal(count, requests.Count);
                        Assert.Empty(app.Queue.Snapshot());
                        Assert.Empty(app.History.Snapshot());
                    }
                    void Pick(string target)
                    {
                        Ui(host, () => choices.SelectedIndex = rows.FindIndex(row => row.Value == target));
                        Assert.False(run.Enabled);
                        Assert.Contains(target, preview.Text);
                        Click(host, root, "ExpertUseClient");
                        Assert.Contains("--impersonate " + target, editor.Text);
                        Idle();
                    }
                    void Analyze(string? target, bool formats = false)
                    {
                        Idle();
                        Assert.True(run.Enabled, preview.Text + facts.Text);
                        Assert.DoesNotContain(url, preview.Text);
                        var reviewed = preview.Text.Split('\n').Single(line => line.StartsWith("--ffmpeg-location")).Trim();
                        if (target is not null)
                        {
                            Assert.Contains(target + " · curl_cffi", preview.Text);
                            Assert.Contains(app.Localization["Expert.ClientEffect"], preview.Text.ReplaceLineEndings("\n"));
                        }
                        Click(host, root, "ExpertRun");
                        WaitForTool(host, () => editor.Enabled);
                        Assert.Contains(version, facts.Text);
                        if (formats)
                        {
                            Assert.Contains("probe-1", stdout.Text);
                            Assert.Contains("mp4", stdout.Text);
                        }
                        else Assert.Equal("probe-1\n0", stdout.Text.ReplaceLineEndings("\n").Trim());
                        var args = runner.Calls.Last();
                        Assert.Equal(reviewed, string.Join(' ', args[..^1]) + " <media URL>");
                        Assert.Equal(new[] { "--", url }, args.TakeLast(2));
                        Assert.All(Both.Split(' '), flag => Assert.Contains(flag, args));
                        if (target is null) Assert.DoesNotContain("--impersonate", args);
                        else
                        {
                            Assert.Single(args, arg => arg == "--impersonate");
                            Assert.Equal(target, args[Array.IndexOf(args, "--impersonate") + 1]);
                        }
                        count++;
                        Idle();
                        var observed = requests.Last();
                        Assert.Equal(new("/probe.html", "GET", target == FirefoxProfile ? "firefox" : "chrome",
                            target?.StartsWith("chrome-") == true, true, false), observed);
                        File.AppendAllText(Path.Combine(home, "observed.jsonl"), JsonSerializer.Serialize(new
                            { version, target, formats, observed, stdout = stdout.Text.Trim() }) + "\n");
                        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-cli")));
                    }

                    Analyze(null);
                    Pick(ChromeProfile);
                    Analyze(ChromeProfile);
                    Pick(FirefoxProfile);
                    Analyze(FirefoxProfile);
                    Click(host, root, "ExpertClearClient");
                    Assert.Equal(original, editor.Text);
                    Analyze(null);
                    Assert.Equal(requests.First(), requests.Last());
                    Pick("chrome-152:macos-26");
                    Analyze("chrome-152:macos-26");
                    Ui(host, () => editor.Text = "--impersonate " + FirefoxProfile + " " + Both + " -F -- " + url);
                    Analyze(FirefoxProfile, formats: true);
                    Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
                    Click(host, root, "ExpertImportConfig");
                    WaitForTool(host, () => editor.Enabled);
                    Assert.Contains("żółć.conf --mtd-no-command", preview.Text);
                    File.WriteAllText(child, Rules.Replace("--no-exec", "--no-mark-watched"));
                    Click(host, root, "ExpertRun");
                    WaitForTool(host, () => editor.Enabled);
                    Assert.Equal(app.Localization["Expert.ConfigChanged"], facts.Text);
                    Assert.False(run.Enabled);
                    Idle();
                    File.WriteAllText(child, Rules);
                    Click(host, root, "ExpertReviewConfig");
                    WaitForTool(host, () => editor.Enabled);
                    Ui(host, () => editor.Text += "?changed");
                    Assert.False(run.Enabled);
                    Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
                    Assert.False(run.Enabled);
                    Click(host, root, "ExpertReviewConfig");
                    WaitForTool(host, () => editor.Enabled);
                    Analyze(ChromeProfile);
                    Click(host, root, "ExpertClearConfig");
                    foreach (var bad in new[] { "--impersonate=", "--impersonate chrome", "--impersonate CANARY", ProfileCommand + " " + ProfileCommand })
                    {
                        Ui(host, () => editor.Text = bad + " " + analysis);
                        Assert.False(run.Enabled);
                        Assert.DoesNotContain("CANARY", preview.Text);
                        Idle();
                    }
                    Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
                    Assert.True(run.Enabled);
                    var index = runtime.SelectedIndex;
                    Ui(host, () => runtime.SelectedIndex = 1 - index);
                    Ui(host, () => runtime.SelectedIndex = index);
                    Assert.Empty(choices.Items.Cast<object>());
                    Assert.False(run.Enabled);
                    Idle();
                    Ui(host, form.Close);
                }
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
            Assert.Equal(settings, File.ReadAllBytes(paths.SettingsFile));
            Assert.Equal(legacy, app.Settings.Current.LegacyArguments);
            var preset = Assert.Single(await app.DownloadPresets.ReadAsync(token));
            Assert.Equal(intent, preset.Options.Media);
            var ordinary = new ConcurrentQueue<(string, string, string)>();
            await using var media = await StartServer(await GenerateAsync(home, token), ordinary, token);
            var job = DownloadPreparation.PrepareVideo(new() { Id = "p021", Title = "direct", WebpageUrl = media.Urls.Single() + "/p021.mp4" },
                QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                preset: DownloadPresetLibrary.Resolve(app.Settings.Current, preset, MediaTimeRange.Full));
            app.Queue.Add(job);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            Assert.Equal(1, transfer.Transfers);
            Assert.NotEmpty(ordinary);
            Assert.True(File.Exists(app.Queue.Find(job.Id)!.FinalFile));
            Assert.Equal(job.Id, Assert.Single(app.History.Snapshot()).QueueItemId);
            Assert.Equal(7, requests.Count);
            File.WriteAllText(Path.Combine(home, "ordinary.json"), JsonSerializer.Serialize(ordinary.Select(r => new { path = r.Item1, method = r.Item2 })));
        }
        finally { await app.ShutdownAsync(); }
    }

    [HttpProfileTheory, Trait("Fixture", "Stage3TEntry")]
    [InlineData("--impersonate")]
    public async Task NativeListUnlocksOnlyEditorSelectionAndPreservesLegacyArguments(string option)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "entry");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<ClientObservation>();
        await using var server = await StartClientOrigin(requests, token);
        var url = server.Urls.Single() + "/probe.html";
        var analysis = "--simulate --print id --print format_id -- " + url;
        Assert.Equal(1, YtDlpOptionCatalog.ReviewedLegacy.FindExact(option)!.Arity);
        Assert.Equal([option, ChromeProfile], CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(ProfileCommand));
        Assert.Equal([option, ChromeProfile, "--", url], YtDlpInvocationComposer.Compose([], ProfileCommand, [], url));
        Assert.True(YtDlpNetworkPolicy.OwnsOption(option));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(ProfileCommand + " " + analysis));
        var file = Path.Combine(home, "direct.conf");
        foreach (var content in new[] { ProfileCommand, "--alias --mtd-http '" + ProfileCommand + "'\n--mtd-http" })
        {
            await File.WriteAllTextAsync(file, content, token);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, analysis, token));
        }
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var runner = new ClientProcesses(home);
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, utilityRunner: runner));
            host.Show(form, 940, 780);
            var root = Root(form);
            var runtime = Find<ComboBox>(root, "ExpertRuntime");
            Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList()
                .IndexOf(app.Tools.YtDlp.InstalledVersion!));
            var search = Find<TextBox>(root, "ExpertOptionSearch");
            Ui(host, () => search.Text = option);
            Assert.Single(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>());
            var editor = Find<TextBox>(root, "ExpertArguments");
            var run = Find<Button>(root, "ExpertRun");
            Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
            Assert.False(run.Enabled);
            Ui(host, () => search.Text = ProfileListing);
            Ui(host, () => editor.Text = "--help");
            Click(host, root, "ExpertInsert");
            Assert.Equal(ProfileListing, editor.Text);
            Assert.Empty(runner.Calls);
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            var stdout = Find<TextBox>(root, "ExpertStdout");
            Assert.Contains("curl_cffi", stdout.Text);
            File.WriteAllText(Path.Combine(home, "listing.txt"), stdout.Text);
            Assert.Empty(requests);
            Assert.Contains(ProfileListing, Assert.Single(runner.Calls));
            Assert.NotEmpty(Find<ComboBox>(root, "ExpertClients").Items.Cast<object>());
            Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
            Assert.True(run.Enabled, Find<TextBox>(root, "ExpertPreview").Text);
            Ui(host, () => editor.Text = analysis);
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            File.WriteAllText(Path.Combine(home, "selection.txt"), stdout.Text);
            Assert.Equal("probe-1\n0", stdout.Text.ReplaceLineEndings("\n").Trim());
            Assert.DoesNotContain(option, runner.Calls.Last());
            Assert.Equal("/probe.html", Assert.Single(requests).Path);
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }
}
