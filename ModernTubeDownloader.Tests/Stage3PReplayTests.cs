using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class SkipReplayTheoryAttribute : TheoryAttribute
{
    public SkipReplayTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3O_PAGES") is not { } root ||
            !Directory.EnumerateFiles(root, "mtd3o000004*.dump").Any())
            Skip = "Prepare the extended Stage 3P replay pages.";
    }
}

// The release selection, private working directory, projection and archive stay in the application.
// Only this assembly supplies cached HTTP responses and classifies the extra --no-quiet diagnostics.
internal sealed class Stage3PReplay(string home, string origin) : IProcessRunner
{
    internal int Calls;
    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref Calls);
        var args = request.Arguments.ToList();
        Assert.Equal("127.0.0.1", new Uri(origin).Host);
        Assert.Equal(ExpertSkipList.Report, args[args.IndexOf("--download-archive") + 1]);
        Assert.Contains("--force-write-archive", args);
        Assert.Contains("--simulate", args);
        Assert.DoesNotContain(args, x => x.StartsWith("--sponsorblock-", StringComparison.Ordinal));
        Assert.Contains("--no-write-comments", args);
        Assert.DoesNotContain(args, x => x is "--write-comments" or "--extractor-args" or "--js-runtimes" or "--cookies");
        Assert.True(request.StopOnCaptureLimit);
        var folder = request.WorkingDirectory!;
        var pages = Directory.GetFiles(Environment.GetEnvironmentVariable("MTD_STAGE3O_PAGES")!, "*.dump");
        foreach (var page in pages)
        {
            var path = Path.Combine(folder, Path.GetFileName(page));
            using var file = new StreamWriter(new FileStream(path, FileMode.CreateNew));
            file.Write(File.ReadAllText(page).Replace("https://example.invalid/video.mp4", origin + "/p021.mp4"));
        }
        args.InsertRange(args.Count - 2, ["--load-pages", "--proxy", origin, "--no-quiet"]);
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(request with { Arguments = args }, cancellationToken);
        using var input = new FileStream(Path.Combine(folder, ExpertSkipList.Report), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var report = new byte[checked((int)input.Length)];
        input.ReadExactly(report);
        var lines = result.StandardOutputText.ReplaceLineEndings("\n").Split('\n');
        var trace = lines.Concat(result.StandardErrorText.ReplaceLineEndings("\n").Split('\n')).ToArray();
        var reads = trace.Count(line => line.Contains("Loading request from"));
        File.AppendAllLines(Path.Combine(home, "simulations.txt"),
            [$"{number} {args[^1][^11..]} exit={result.ExitCode} reads={reads} bytes={report.Length}",
             .. trace.Where(line => line.StartsWith("ERROR") || line.Contains("Unable to load"))]);
        Assert.Equal(2, reads);
        Assert.DoesNotContain(trace, line => line.Contains("Unable to load") || line.Contains("v1_next"));
        if (result.IsSuccess) Assert.Equal("youtube " + args[^1][^11..] + "\r\n", System.Text.Encoding.UTF8.GetString(report));
        else Assert.Empty(report);
        foreach (var page in pages) File.Delete(Path.Combine(folder, Path.GetFileName(page)));
        return result with { StandardOutput = [string.Join("\n", lines.Where(line =>
            !line.StartsWith("[youtube]") && !line.StartsWith("[info]")))] };
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Fact]
    [Trait("Fixture", "Stage3P")]
    public void SkipListLanguagesCoverEveryActionAndOutcome()
    {
        var catalog = new LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(k => k.StartsWith("SkipList.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(10, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
            Assert.All(keys, key => Assert.True(catalog.GetResources(language).TryGetValue(key, out var value) &&
                !string.IsNullOrWhiteSpace(value), $"{language} {key}"));
    }

    private sealed class WaitingProxy(int port) : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToList();
            args.InsertRange(args.Count - 2, ["--proxy", $"http://127.0.0.1:{port}"]);
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request with { Arguments = args }, token);
        }
    }

    [SkipReplayTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3PReplay")]
    public async Task RealExpertTreeStopsAtCancellationOrDeadline(bool timeout)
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
                skipListRunner: new WaitingProxy(((IPEndPoint)server.LocalEndpoint).Port));
            var list = expert.CreateSkipList(app.Tools.YtDlp.InstalledVersion!);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var operation = list.AddAsync(Url, stop.Token);
            using var peer = await server.AcceptTcpClientAsync(token);
            var bytes = new byte[4096];
            var stream = peer.GetStream();
            using var headers = new StreamReader(stream);
            Assert.StartsWith("CONNECT www.youtube.com:443", await headers.ReadLineAsync(token));
            while (await headers.ReadLineAsync(token) is { Length: > 0 }) { }
            clock.Advance(TimeSpan.FromSeconds(44));
            Assert.False(operation.IsCompleted);
            if (timeout)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await Assert.ThrowsAsync<TimeoutException>(() => operation.WaitAsync(token));
            }
            else
            {
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(token));
            }
            try { Assert.Equal(0, await stream.ReadAsync(bytes, token)); }
            catch (IOException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { }
            Assert.Empty(list.Entries);
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-results")));
        }
        finally { await app.ShutdownAsync(); }
    }

    [SkipReplayTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3PReplay")]
    public async Task PaletteBuildsAndExportsOnlyReviewedRows(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), modern ? "modern" : "classic");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var adapter = new Stage3PReplay(home, server.Urls.Single());
        var target = Path.Combine(home, "Moja lista – zażółć.txt");
        var selected = Path.Combine(home, "selected.txt");
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var version = app.Tools.YtDlp.InstalledVersion!;
                await app.DownloadPresets.SaveAsync(null, "Discussion", new(Media: Stage3OReplay.Plan(Top)), token);
                app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
                app.Localization.SetLanguage(modern ? "pl" : "en");
                using var host = ModernFormsTestHost.Create();
                using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
                TestWindowHost shell = null!, palette = null!, cli = null!;
                Ui(host, () => shell = host.Show(owner, 1200, 850));
                ExpertSkipListForm? child = null;
                var picks = 0;
                using var form = new YtDlpExpertForm(app, showSkipList: dialog =>
                {
                    child = dialog;
                    return host.ShowDialog(dialog, cli, new TestViewport(700, 610)).DialogCompletion!;
                }, chooseSkipFile: _ => Task.FromResult<string?>(++picks == 1 ? selected : target), skipListRunner: adapter);
                owner.PresentCommandPalette = dialog => (palette = host.ShowDialog(dialog, shell)).DialogCompletion!;
                owner.PresentExpert = () => (cli = host.ShowDialog(form, shell, new TestViewport(930, 795))).DialogCompletion!;
                Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
                shell.Input.PressKey(Keys.Control | Keys.K);
                Pump(host, () => palette is not null);
                Ui(host, () => Find<TextBox>(palette.FormRoot!.Controls.OfType<Panel>().Single(), "CommandPaletteSearch").Text = "yt-dlp Expert CLI");
                palette.Input.PressKey(Keys.Enter);
                Pump(host, () => cli is not null);
                var controls = Root(form);
                var runtime = Find<ComboBox>(controls, "ExpertRuntime");
                Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(version));
                foreach (var name in new[] { "--force-write-archive", "--force-write-download-archive", "--force-download-archive" })
                {
                    Ui(host, () => Find<TextBox>(controls, "ExpertOptionSearch").Text = name);
                    Assert.Single(Find<ComboBox>(controls, "ExpertCatalog").Items.Cast<object>());
                }
                Click(host, controls, modern ? "ExpertInsert" : "ExpertSkipList");
                Pump(host, () => child is not null);
                Assert.Contains(version, child!.Text);
                var body = Root(child);
                var source = Find<TextBox>(body, "SkipSource");
                var preview = Find<TextBox>(body, "SkipPreview");
                var simulate = Find<Button>(body, "SkipSimulate");
                var status = Find<TextBox>(body, "SkipStatus");
                Assert.Contains("--force-write-archive", preview.Text);
                Assert.False(Find<Button>(body, "SkipExport").Enabled);
                foreach (var (suffix, message) in new[] { ("1", "Added"), ("2", "Added"), ("1", "Duplicate"), ("4", "Failed") })
                {
                    var previous = adapter.Calls;
                    Ui(host, () => source.Text = Url[..^1] + suffix);
                    Assert.DoesNotContain(Id[..^1], preview.Text);
                    Assert.Equal(previous, adapter.Calls);
                    Assert.True(simulate.Enabled);
                    Click(host, body, "SkipSimulate");
                    Click(host, body, "SkipSimulate");
                    WaitForTool(host, () => simulate.Enabled);
                    Assert.Equal(previous + 1, adapter.Calls);
                    Assert.True(status.Text.StartsWith(app.Localization["SkipList." + message]), status.Text);
                }
                Assert.Contains(app.Localization["SkipList.Duplicate"], status.Text);
                var a = Find<CheckBox>(body, "SkipRow0");
                var b = Find<CheckBox>(body, "SkipRow1");
                Assert.StartsWith("youtube mtd3o000001   Controlled discussion", a.Text);
                Assert.StartsWith("youtube mtd3o000002   Controlled discussion", b.Text);
                Assert.Equal(2, Descendants(body).OfType<CheckBox>().Count());
                Ui(host, () => { a.Checked = false; b.Checked = false; });
                Assert.False(Find<Button>(body, "SkipExport").Enabled);
                Ui(host, () => b.Checked = true);
                Click(host, body, "SkipExport");
                Pump(host, () => simulate.Enabled);
                Assert.Equal("youtube mtd3o000002\r\n", File.ReadAllText(selected));
                Ui(host, () => a.Checked = true);
                Click(host, body, "SkipExport");
                Pump(host, () => simulate.Enabled);
                Assert.Equal("youtube mtd3o000001\r\nyoutube mtd3o000002\r\n"u8.ToArray(), File.ReadAllBytes(target));
                Assert.Equal(4, adapter.Calls);
                Assert.Empty(requests);
                Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(paths.RootDirectory, "expert-results")));
                Ui(host, () => child.Close());
                Ui(host, () => form.Close());
                Assert.Empty(app.Queue.Snapshot());
                Assert.Empty(app.History.Snapshot());
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
            }
            finally { await app.ShutdownAsync(); }
        }
        using var reopened = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            Assert.Empty(reopened.Queue.Snapshot());
            Assert.Empty(reopened.History.Snapshot());
            Assert.Empty(await reopened.Archives.SearchAsync("fixture", "", 20, token));
            Assert.Empty(await reopened.Archives.SearchAsync("default", "", 20, token));
            Assert.Empty(requests);
        }
        finally { await reopened.ShutdownAsync(); }
    }
}
