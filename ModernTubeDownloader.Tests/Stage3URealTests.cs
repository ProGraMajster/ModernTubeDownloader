using System.Text.Json;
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

internal sealed class VerificationTheoryAttribute : TheoryAttribute
{
    public VerificationTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_3U_LANE") is null) Skip = "Start the isolated Windows verification lab first.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    private sealed class NoNetwork : HttpMessageHandler
    {
        public int Thumbnails, Unexpected;
        public byte[]? Cover;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.AbsoluteUri == "http://127.0.0.1:1/cover.jpg")
            {
                Interlocked.Increment(ref Thumbnails);
                if (Cover is not null) return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Cover) });
            }
            else Interlocked.Increment(ref Unexpected);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
        }
    }

    private sealed class RouteLab : IProcessRunner
    {
        internal static string Env(string key) => Assert.IsType<string>(Environment.GetEnvironmentVariable(key));
        internal readonly string Lane = Path.Combine(Env("MTD_3U_ROOT"), "local-lab", "scratch", Env("MTD_3U_LANE"));
        internal readonly Dictionary<string, string> Endpoints;
        internal bool Worker;
        internal readonly NoNetwork Net = new();
        internal List<string[]> Calls = [];
        internal RouteLab()
        {
            Endpoints = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Lane, "ready.json")))!;
            Assert.All(Endpoints.Values, address => Assert.StartsWith("http://127.0.0.1:", address));
        }

        internal JsonElement[] Events()
        {
            using var stream = new FileStream(Path.Combine(Lane, "events.jsonl"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var data = reader.ReadToEnd();
            return data[..(data.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        }
        internal void Phase(string name) => File.WriteAllText(Path.Combine(Lane, "phase"), name);
        internal AppServices Open(AppPaths paths)
        {
            var http = new HttpClient(Net, false);
            return AppServices.CreateCore(paths, http, null, null, null, true, AppBranding.Version,
                ytDlpInvocations: this, thumbnailClient: http);
        }

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Equal(Path.GetFullPath(Env("MTD_STAGE3A_YTDLP")), Path.GetFullPath(request.FileName), ignoreCase: true);
            Assert.True(request.StandardInputBytes.IsEmpty);
            Calls.Add(request.Arguments.ToArray());
            var proxy = Worker ? "http://127.0.0.1:1" : Endpoints["D"];
            var overrides = request.EnvironmentOverrides?.ToDictionary() ?? new Dictionary<string, string>();
            overrides["HTTP_PROXY"] = overrides["HTTPS_PROXY"] = overrides["ALL_PROXY"] = proxy;
            overrides["NO_PROXY"] = Worker ? "*" : "";
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request with
            {
                FileName = Env("MTD_3U_PY"), EnvironmentOverrides = overrides,
                Arguments = ["-I", "-B", Env("MTD_3U_RUNNER"), "run", Env("MTD_3U_ROOT"), request.FileName, ..request.Arguments]
            }, token);
        }
    }

    private static void ApproveAnalysis(ModernFormsTestHost host, DownloadsView view, RouteLab lab, bool never,
        string secondary, bool timeout = false, bool earlier = false)
    {
        var calls = lab.Calls.Count;
        var before = lab.Events().Length;
        Click(host, view, "AddressNetwork");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
        Ui(host, () => Find<TextBox>(root, "Network.Endpoint").Text = lab.Endpoints["M"]);
        Ui(host, () => Find<ComboBox>(root, "Network.AutoXff").SelectedIndex = never ? 1 : 0);
        Ui(host, () => Find<TextBox>(root, "Network.Verification").Text = secondary);
        if (timeout) Ui(host, () => Find<TextBox>(root, "Network.Timeout").Text = "1");
        var consent = Find<CheckBox>(root, "NetworkRouteConsent");
        Assert.False(consent.Checked);
        Assert.True(consent.Enabled);
        if (earlier) Assert.True(Find<Label>(root, "NetworkRouteNotice").Text.Split('\n').Length >= 5);
        Ui(host, () => consent.Checked = true);
        Assert.Equal(calls, lab.Calls.Count);
        Assert.Equal(before, lab.Events().Length);
        Click(host, root, "AdvancedOptionsApply");
        if (!modal.IsClosed) Assert.Fail(string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
    }

    private static void AdmitRoute(AppServices app, bool modern, RouteLab lab, string variant, bool never, string secondary, bool first)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        var input = Find<TextBox>(view, "DownloadUrlInput");
        Ui(host, () => input.Text = "http://www.le.com/ptv/vplay/99003175.html");
        var shell = host.Windows.First(w => w.FormRoot is MainForm);
        Assert.True(shell.Input.Focus(input));
        shell.Input.PressKey(Keys.Enter);
        host.ProcessPendingWork();
        Assert.Empty(lab.Calls);
        Assert.True(Find<Button>(view, "AnalyzeButton").Enabled);
        if (first) ApproveAnalysis(host, view, lab, never, secondary, variant == "timeout");
        else Click(host, view, modern ? "DashboardChipVideo" : "AnalyzeButton");
        WaitForTool(host, () => ObservedMetadata(view) is not null && Find<Button>(view, "AdvancedOptionsButton").Enabled);
        if (!first) WaitForTool(host, () => lab.Net.Thumbnails > 0);
        Assert.Equal(first ? 0 : 1, lab.Net.Thumbnails);
        var before = lab.Events().Length;
        if (first)
        {
            Assert.Null(ObservedMetadata(view)!.ThumbnailUrl);
            var summary = Find<Label>(view, "AnalysisRoutes").Text;
            Assert.Contains(lab.Endpoints["M"], summary);
            if (secondary.Length != 0) Assert.Contains(secondary, summary);
            Assert.False(Find<Button>(view, "AddToQueueButton").Enabled);
        }
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
        void Show(string query)
        {
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = query);
            Click(host, root, "AdvancedOptionFind");
        }
        Show("--format");
        Ui(host, () => Find<ComboBox>(root, "MediaOptions.Mode").SelectedIndex = (int)YtDlpFormatMode.Native);
        Ui(host, () => Find<TextBox>(root, "MediaOptions.Format").Text = "b");
        Show("--download-archive");
        Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = (int)DownloadArchiveMode.SkipExisting);
        Show("--proxy");
        if (first)
        {
            Assert.Equal(lab.Endpoints["M"], Find<TextBox>(root, "Network.Endpoint").Text);
            Assert.Equal(secondary, Find<TextBox>(root, "Network.Verification").Text);
            Assert.Equal(never ? 1 : 0, Find<ComboBox>(root, "Network.AutoXff").SelectedIndex);
            Assert.False(Find<CheckBox>(root, "NetworkRouteConsent").Checked);
        }
        Ui(host, () => Find<ComboBox>(root, "Network.Proxy").SelectedIndex = (int)YtDlpProxyMode.Explicit);
        Ui(host, () => Find<TextBox>(root, "Network.Endpoint").Text = lab.Endpoints["M"]);
        Ui(host, () => Find<CheckBox>(root, "NetworkNoCredentials").Checked = true);
        if (variant == "timeout") Ui(host, () => Find<TextBox>(root, "Network.Timeout").Text = "1");
        Show("--xff");
        var xff = Find<ComboBox>(root, "Network.AutoXff");
        if (variant == "clear") Ui(host, () => xff.SelectedIndex = 1);
        Ui(host, () => xff.SelectedIndex = never ? 1 : 0);
        Show("--geo-verification-proxy");
        var field = Find<TextBox>(root, "Network.Verification");
        if (variant == "clear") Ui(host, () => field.Text = lab.Endpoints["G"]);
        Ui(host, () => field.Text = secondary);
        var consent = Find<CheckBox>(root, "NetworkRouteConsent");
        Assert.Equal(never || secondary != "", consent.Enabled);
        if (consent.Enabled) Ui(host, () => consent.Checked = true);
        Click(host, root, "AdvancedOptionsApply");
        if (!modal.IsClosed) Assert.Fail(string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
        Assert.Equal(before, lab.Events().Length);
        Assert.True(Find<Button>(view, "AddToQueueButton").Enabled, JsonSerializer.Serialize(ObservedMetadata(view)!.Formats));
        Click(host, view, "AddToQueueButton");
        WaitForTool(host, () => app.Queue.Snapshot().Count == 1);
        host.Dispatcher.ThrowUnhandledExceptions();
    }

    [VerificationTheory, Trait("Fixture", "Stage3UReal")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task VerificationRouting(bool modern, bool errors)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var token = limit.Token;
        var lab = new RouteLab();
        string[] variants = errors ? ["refuse", "unavailable", "timeout", "cancel", "main-fail", "changed", "missing"] :
            ["baseline", "never", "second", "both", "clear"];
        foreach (var variant in variants)
        {
            var never = variant is "never" or "both" || errors;
            var secondary = variant == "unavailable" ? "http://127.0.0.1:1" :
                variant is "both" or "second" || errors ? lab.Endpoints["G"] : "";
            var home = CreateFixture(Stage3JQualification.RequireEvidence(), variant);
            var paths = await MakeProfileAsync(home, token);
            lab.Worker = false;
            lab.Net.Thumbnails = 0;
            var first = variant is not ("baseline" or "clear" or "unavailable");
            lab.Calls.Clear();
            lab.Phase("baseline");
            var start = lab.Events().Length;
            Guid id;
            using (var app = lab.Open(paths))
            {
                try
                {
                    await app.Tools.Initialization.WaitAsync(token);
                    app.Settings.Current.DownloadThumbnail = true;
                    AdmitRoute(app, modern, lab, variant, never, secondary, first);
                    id = Assert.Single(app.Queue.Snapshot()).Id;
                    if (variant == "both")
                    {
                        var plan = app.Queue.PreviewBatch(QueueBatchAction.Schedule, DownloadPriority.Normal, new HashSet<Guid> { id },
                            scheduledStart: new(DateTimeOffset.UtcNow.AddSeconds(1), "UTC", 0));
                        Assert.Equal(QueueBatchResult.Committed, await app.Queue.CommitBatchAsync(plan));
                        app.Settings.Current.DefaultQualityPresetId = "audio";
                    }
                    if (variant == "changed") app.Settings.Current.CustomYtDlpArguments = "--xff default";
                    if (variant == "missing") app.Settings.Current.CustomYtDlpPath = Path.Combine(home, "missing.exe");
                    await app.Settings.SaveAsync(token);
                    await app.Queue.SaveAsync(token);
                }
                finally { await app.ShutdownAsync(); }
            }
            var boundary = lab.Events().Length;
            Assert.Equal(4, boundary - start);
            Assert.All(lab.Events()[start..], e =>
            {
                Assert.Equal(!first ? "D" : secondary != "" && e.GetProperty("step").GetString() == "api" ? "G" : "M",
                    e.GetProperty("route").GetString());
                Assert.Equal(first && never ? 0 : 1, e.GetProperty("xff").GetInt32());
            });
            var discovery = Assert.Single(lab.Calls);
            Assert.Equal(first && never, discovery.Contains("--xff"));
            Assert.Equal(first && secondary != "", discovery.Contains("--geo-verification-proxy"));
            if (first)
            {
                Assert.Contains("--no-cookies", discovery);
                Assert.Contains("--no-cookies-from-browser", discovery);
                Assert.Equal(lab.Endpoints["M"], discovery[Array.IndexOf(discovery, "--proxy") + 1]);
            }
            if (first) Assert.Equal(0, lab.Net.Thumbnails);
            Assert.Equal(0, lab.Net.Unexpected);
            lab.Calls.Clear();
            lab.Worker = true;
            lab.Phase(variant);
            var status = !errors ? DownloadStatus.Completed : variant == "cancel" ? DownloadStatus.Cancelled : DownloadStatus.Failed;
            using (var app = lab.Open(paths))
            {
                try
                {
                    var run = Stage3OReplayTests.RunAsync(app, [id], token, status);
                    if (variant == "cancel")
                    {
                        while (lab.Events().Length < boundary + 2 && !run.IsCompleted) await Task.Delay(50, token);
                        Assert.True(app.Processor.CancelActive(id));
                    }
                    await run;
                }
                finally { await app.ShutdownAsync(); }
            }

            var events = lab.Events()[boundary..];
            File.WriteAllText(Path.Combine(home, "routes.json"), JsonSerializer.Serialize(new
            {
                variant, discovery = lab.Events()[start..boundary], events, calls = lab.Calls.Count, thumbnails = lab.Net.Thumbnails
            }));
            var blocked = variant is "changed" or "missing";
            var expectedCalls = blocked ? 0 : (errors || variant is "baseline" or "clear" ? 1 : 2);
            Assert.Equal(expectedCalls, lab.Calls.Count);
            foreach (var call in lab.Calls)
            {
                Assert.Equal(never ? 1 : 0, call.Count(arg => arg == "--xff"));
                if (never) Assert.Equal("never", call[Array.IndexOf(call, "--xff") + 1]);
                Assert.Equal(secondary == "" ? 0 : 1, call.Count(arg => arg == "--geo-verification-proxy"));
                if (secondary != "") Assert.Equal(secondary, call[Array.IndexOf(call, "--geo-verification-proxy") + 1]);
                Assert.Equal(lab.Endpoints["M"], call[Array.IndexOf(call, "--proxy") + 1]);
                Assert.Contains("--no-cookies", call);
                Assert.Contains("--no-cookies-from-browser", call);
                Assert.DoesNotContain("--load-info-json", call);
            }
            Assert.Equal(variant switch
            {
                "changed" or "missing" => "",
                "unavailable" or "main-fail" => "M",
                "refuse" or "timeout" or "cancel" => "MG",
                "baseline" or "clear" => "MMMMMM",
                "never" => "MMMMMMMMMM",
                _ => "MGMMMGMMMM"
            }, string.Concat(events.Select(e => e.GetProperty("route").GetString())));
            if (variant is "main-fail" or "refuse") Assert.Equal(403, events[^1].GetProperty("status").GetInt32());
            Assert.All(events, e =>
            {
                var step = e.GetProperty("step").GetString();
                Assert.Equal(step == "api" && secondary != "" ? "G" : "M", e.GetProperty("route").GetString());
                Assert.Equal(never ? 0 : 1, e.GetProperty("xff").GetInt32());
                Assert.False(e.GetProperty("secret").GetBoolean());
                Assert.False(e.GetProperty("cookie").GetBoolean());
                if (errors) Assert.True(step is "page" or "api");
            });
            Assert.Equal(errors ? 0 : 2, events.Count(e => e.GetProperty("step").GetString() == "segment"));
            if (!errors)
            {
                string[] cycle = ["page", "api", "node", "manifest"];
                var steps = Enumerable.Range(0, lab.Calls.Count).SelectMany(_ => cycle).Concat(["segment", "segment"]);
                Assert.Equal(steps, events.Select(e => e.GetProperty("step").GetString()));
                Assert.Equal(Directory.GetFiles(lab.Lane, "*.ts").Sum(path => new FileInfo(path).Length),
                    events.Where(e => e.GetProperty("step").GetString() == "segment").Sum(e => e.GetProperty("size").GetInt64()));
            }
            for (int i = 0; i < 2; i++)
            {
                using var app = lab.Open(paths);
                try
                {
                    await app.Tools.Initialization.WaitAsync(token);
                    var item = app.Queue.Find(id)!;
                    Assert.Equal(status, item.Status);
                    if (variant == "both") Assert.NotNull(item.ScheduledStart);
                    Assert.Equal(errors ? 0 : 1, (await app.Archives.SearchAsync("default", "", 20, token)).Count);
                    if (errors)
                    {
                        Assert.Empty(app.History.Snapshot());
                        Assert.Null(item.FinalFile);
                        var output = Path.Combine(home, "output");
                        if (Directory.Exists(output)) Assert.Empty(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
                    }
                    else
                    {
                        Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                        Assert.True(File.Exists(item.FinalFile));
                        if (never || secondary != "")
                        {
                            var raw = await new QueuePersistenceService(paths, new NullAppLogger()).ReadRawMetadataAsync(item, token);
                            Assert.DoesNotContain("http_headers", raw);
                            Assert.DoesNotContain("__x_forwarded_for_ip", raw);
                        }
                        if (i == 0) await CompareRouteMedia(lab, item.FinalFile!, token);
                    }
                }
                finally { await app.ShutdownAsync(); }
            }
            if (variant == "refuse")
            {
                var previous = lab.Events().Length;
                lab.Phase("retry");
                using var retry = lab.Open(paths);
                try
                {
                    await retry.Tools.Initialization.WaitAsync(token);
                    Assert.True(retry.Queue.Retry(id));
                    await Stage3OReplayTests.RunAsync(retry, [id], token);
                    var repeated = lab.Events()[previous..];
                    Assert.Equal("MGMMMGMMMM", string.Concat(repeated.Select(e => e.GetProperty("route").GetString())));
                    Assert.All(repeated, e => Assert.Equal(0, e.GetProperty("xff").GetInt32()));
                    Assert.Equal(id, Assert.Single(retry.History.Snapshot()).QueueItemId);
                    Assert.Single(await retry.Archives.SearchAsync("default", "", 20, token));
                    await CompareRouteMedia(lab, retry.Queue.Find(id)!.FinalFile!, token);
                }
                finally { await retry.ShutdownAsync(); }
            }
            foreach (var path in Directory.EnumerateFiles(home, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetExtension(path) is ".log" or ".json" &&
                    !Path.GetFullPath(path).Equals(Path.GetFullPath(paths.QueueFile), StringComparison.OrdinalIgnoreCase)))
            {
                var data = File.ReadAllText(path);
                foreach (var address in lab.Endpoints.Values) Assert.DoesNotContain(new Uri(address).Authority, data);
            }
            if (first) Assert.Equal(0, lab.Net.Thumbnails);
            Assert.Equal(0, lab.Net.Unexpected);
        }
    }

    private static async Task CompareRouteMedia(RouteLab lab, string file, CancellationToken token)
    {
        foreach (var track in new[] { "0:v:0", "0:a:0" })
        {
            async Task<string> Hash(string path)
            {
                var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(new(RouteLab.Env("MTD_STAGE3A_FFMPEG"),
                    ["-v", "error", "-xerror", "-nostdin", "-i", path, "-map", track, "-f", "hash", "-hash", "sha256", "-"]), token);
                Assert.Equal(0, result.ExitCode);
                Assert.StartsWith("SHA256=", result.StandardOutputText);
                return result.StandardOutputText;
            }
            Assert.Equal(await Hash(Path.Combine(lab.Lane, "reference.mp4")), await Hash(file));
        }
    }

    [VerificationTheory, Trait("Fixture", "Stage3U1Fault")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoveryFailuresAndExplicitReturn(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = limit.Token;
        var lab = new RouteLab();
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "discovery");
        var paths = await MakeProfileAsync(home, token);
        using var app = lab.Open(paths);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            app.Settings.Current.DownloadThumbnail = true;
            using var host = ModernFormsTestHost.Create();
            var view = OpenLocalDownloads(app, modern, host);
            var input = Find<TextBox>(view, "DownloadUrlInput");
            const string page = "http://www.le.com/ptv/vplay/99003175.html";
            Ui(host, () => input.Text = page);
            bool Idle() => typeof(DownloadsView).GetField("analyzeCancellation",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view) is null;
            string Sequence(int start) => string.Concat(lab.Events()[start..].Select(e => e.GetProperty("route").GetString()));
            foreach (var mode in new[] { "refuse", "main-fail", "timeout", "cancel", "url", "edit" })
            {
                var start = lab.Events().Length;
                lab.Phase(mode is "url" or "edit" ? "cancel" : mode);
                lab.Calls.Clear();
                ApproveAnalysis(host, view, lab, true, lab.Endpoints["G"], mode == "timeout");
                if (mode is "cancel" or "url" or "edit")
                {
                    WaitForTool(host, () => lab.Events().Length >= start + 2);
                    if (mode == "url")
                    {
                        Ui(host, () => input.Text = page + "?different=1");
                        Assert.True(Find<Button>(view, "OrdinaryNetwork").Visible);
                        Ui(host, () => input.Text = page);
                    }
                    else if (mode == "edit")
                    {
                        lab.Phase("baseline");
                        ApproveAnalysis(host, view, lab, false, "");
                        WaitForTool(host, () => ObservedMetadata(view) is not null);
                        Assert.Equal("MGMMMM", Sequence(start));
                        Assert.Equal(2, lab.Calls.Count);
                        Assert.DoesNotContain(lab.Endpoints["G"], Find<Label>(view, "AnalysisRoutes").Text);
                        Assert.False(Find<Button>(view, "AddToQueueButton").Enabled);
                        Assert.All(lab.Events()[(start + 2)..], e => Assert.Equal(1, e.GetProperty("xff").GetInt32()));
                        break;
                    }
                    else Click(host, view, modern ? "DashboardQuickQueue" : "AnalyzeButton");
                }
                WaitForTool(host, Idle);
                Assert.Null(ObservedMetadata(view));
                Assert.Single(lab.Calls);
                Assert.Equal(mode == "main-fail" ? "M" : "MG", Sequence(start));
                Assert.All(lab.Events()[start..], e => Assert.Equal(0, e.GetProperty("xff").GetInt32()));
                Assert.Empty(app.Queue.Snapshot());
            }
            Assert.Equal(0, lab.Net.Thumbnails);
            var before = lab.Events().Length;
            Ui(host, () => input.Text = "https://youtu.be/00000000000");
            Click(host, view, "AddressNetwork");
            Assert.Null(ObservedMetadata(view));
            Assert.Equal(before, lab.Events().Length);
            Assert.True(Find<Button>(view, "OrdinaryNetwork").Visible);
            Click(host, view, "OrdinaryNetwork");
            using var bitmap = new SkiaSharp.SKBitmap(64, 36);
            bitmap.Erase(SkiaSharp.SKColors.Blue);
            using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            lab.Net.Cover = png.ToArray();
            var picture = (PictureBox)typeof(DownloadsView).GetField("previewImage",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
            StartLocalAnalysis(host, view, modern, page);
            WaitForTool(host, () => ObservedMetadata(view) is not null && lab.Net.Thumbnails == 1 && picture.Visible && picture.Image is not null);
            Assert.Equal("DDDD", Sequence(before));
            ApproveAnalysis(host, view, lab, true, lab.Endpoints["G"], earlier: true);
            WaitForTool(host, () => ObservedMetadata(view) is not null);
            Assert.Null(picture.Image);
            Assert.False(picture.Visible);
            Assert.Equal("DDDDMGMM", Sequence(before));
            Click(host, view, "AdvancedOptionsButton");
            TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
            Pump(host, () => Dialog() is not null);
            var modal = Dialog()!;
            var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
            Ui(host, () => Find<TextBox>(root, "Network.Verification").Text = "");
            Ui(host, () => Find<CheckBox>(root, "NetworkRouteConsent").Checked = true);
            Click(host, root, "AdvancedOptionsApply");
            Assert.True(modal.IsClosed);
            Pump(host, () => ObservedMetadata(view) is null);
            Assert.Equal("DDDDMGMM", Sequence(before));
            Assert.Equal(1, lab.Net.Thumbnails);
            Assert.Equal(0, lab.Net.Unexpected);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
            var destination = Path.Combine(home, "output");
            if (Directory.Exists(destination)) Assert.Empty(Directory.GetFiles(destination, "*", SearchOption.AllDirectories));
        }
        finally { await app.ShutdownAsync(); }
    }
}
