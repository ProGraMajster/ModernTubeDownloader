using System.Collections.Concurrent;
using System.Net;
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
using static ModernTubeDownloader.Tests.Stage3QPolicyTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3Q1Tests
{
    internal const string Target = "ifI_fwg55k8", Peer = "rPA_nqPHjXo";
    internal static object Row(string id, int count = 1, int start = 4) => new
    {
        videoID = id,
        segments = Enumerable.Repeat(new { category = "sponsor", actionType = "skip",
            videoDuration = start + 20, segment = new[] { start, start + 4 } }, count)
    };
    internal sealed class Reply(HttpStatusCode code, string content, ConcurrentQueue<string> calls) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            calls.Enqueue(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(content) });
        }
    }

    [Fact, Trait("Fixture", "Stage3Q1")]
    public void NativeProcessorCannotReceiveSourceHeaders()
    {
        foreach (var legacy in new[] { "--add-header X-Fixture:test", "--add-headers=X-Fixture:test",
            "--referer https://example.invalid/", "--user-agent synthetic", "--xff default" })
        {
            var settings = new Settings.AppSettings { CustomYtDlpArguments = legacy };
            var job = new DownloadQueueItem { VideoId = Id, SourceUrl = Url, SponsorBlockOptions = new() { Mode = SponsorBlockMode.Remove } };
            var mark = new SponsorBlockOptions { Mode = SponsorBlockMode.Mark };
            Assert.Equal("Network.SponsorHeaders", Assert.Throws<ArgumentException>(() =>
                DownloadOptionCompatibilityValidator.CheckNativeSponsor(mark, null, legacy)).Message);
            var error = Assert.Throws<ArgumentException>(() => YtDlpJobOptions.Capture(job, settings.LegacyArguments));
            Assert.Equal("Network.SponsorHeaders", error.Message);
            Assert.False(DownloadFailureClassifier.Classify(error).Retryable);
        }
        var locale = new Localization.LocalizationService("en");
        foreach (var code in locale.AvailableLanguages)
            Assert.False(string.IsNullOrWhiteSpace(locale.GetResources(code)["Network.SponsorHeaders"]));
    }

    [Fact, Trait("Fixture", "Stage3Q1")]
    public async Task PrefixAndErrorPageAreDistinct()
    {
        Assert.All(new[] { Target, Peer }, id => Assert.Equal("5f6b", SponsorGrant.Hash(id)[..4].ToLowerInvariant()));
        var calls = new ConcurrentQueue<string>();
        Task<SponsorInterval[]> Read(HttpStatusCode code, string content) =>
            new SponsorApi(() => new Reply(code, content, calls)).ReadAsync(Server, Job().LocalSponsor!, Target, 24, null, default);
        Assert.Empty(await Read(HttpStatusCode.OK, JsonSerializer.Serialize(new[] { Row(Peer) })));
        Assert.Empty(await Read(HttpStatusCode.OK, "[]"));
        Assert.Empty(await Read(HttpStatusCode.NotFound, " [] "));
        foreach (var bad in new[] { "<html>gateway</html>", "", "{", JsonSerializer.Serialize(new[] { Row(Peer) }), new string(' ', SponsorApi.MaximumBytes) + "[]" })
            await Assert.ThrowsAsync<InvalidDataException>(() => Read(HttpStatusCode.NotFound, bad));
        await Assert.ThrowsAsync<IOException>(() => Read(HttpStatusCode.BadGateway, "[]"));
        Assert.Equal(Enumerable.Repeat("/api/skipSegments/5f6b", 9), calls);
    }

    [Fact, Trait("Fixture", "Stage3Q1")]
    public void WholeBucketIsBoundedButOnlyTheMatchUsesSourceTiming()
    {
        SponsorInterval[] Parse(params object[] records) =>
            SponsorApi.Parse(JsonSerializer.SerializeToUtf8Bytes(records), Target, ["sponsor"], 24);
        var other = Row(Peer, 1, 900);
        var own = Row(Target);
        Assert.Empty(Parse(other));
        Assert.Empty(Parse(Row(Peer, 128)));
        Assert.Throws<InvalidDataException>(() => Parse(Row(Peer, 129)));
        Assert.Equal(new SponsorInterval(4, 8, "sponsor"), Assert.Single(Parse(own, other)));
        Assert.Equal(Parse(own), Parse(other, own));
        Assert.Single(Parse(Row(Target, 8), Row(Peer, 120)));
        Assert.Throws<InvalidDataException>(() => Parse(Row(Target, 9)));
        object[] Bucket(int count) => [own, .. Enumerable.Range(1, count - 1).Select(i => Row($"x{i:D10}", 0))];
        Assert.Single(Parse(Bucket(64)));
        Assert.Throws<InvalidDataException>(() => Parse(Bucket(65)));
        Assert.Throws<InvalidDataException>(() => Parse(own, other, own));
        Assert.Throws<InvalidDataException>(() => Parse(Row(Target.ToUpperInvariant())));
        Assert.Throws<InvalidDataException>(() => Parse(own, Row("bad!0000000")));
        Assert.Throws<InvalidDataException>(() => Parse(own, new { videoID = Peer, segments = new[] { new { segment = 1 } } }));
        Assert.Throws<InvalidDataException>(() => Parse(own, Row(Peer, 128)));
        Assert.Throws<InvalidDataException>(() => Parse(other, Row(Id)));
        Assert.Throws<InvalidDataException>(() => Parse(Row(Target, 1, 900)));
    }
}

public sealed partial class ExperiencePresentationTests
{
    private sealed class NativeReplay(string home, string origin, bool isolated = false, bool? force = null) : IProcessRunner
    {
        internal readonly ConcurrentQueue<(bool Download, bool Language)> Calls = new();
        internal int NativeEncodes;
        internal string? Selector;
        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToList();
            if (request.StandardInputBytes.IsEmpty) Assert.Equal(Url, args[^1]);
            else
            {
                Assert.Equal("-", args[^1]);
                using var input = JsonDocument.Parse(request.StandardInputBytes);
                Assert.Equal(Url, input.RootElement.GetProperty("webpage_url").GetString());
            }
            Assert.DoesNotContain("--sponsorblock-api", args);
            Assert.DoesNotContain("--proxy", args);
            if (isolated)
            {
                Assert.DoesNotContain(args, a => a.StartsWith("--sponsorblock-", StringComparison.Ordinal));
                if (args.Contains("--no-simulate"))
                {
                    Assert.Contains("--no-sponsorblock", args);
                    Assert.Contains(SponsorSelection.Format, args);
                }
            }
            if (args.Contains("--no-simulate"))
            {
                var index = args.FindIndex(arg => arg is "-f" or "--format");
                if (index >= 0) Selector = args[index + 1];
                if (force is not null) args.Insert(0, "--verbose");
                Assert.Equal(force == true, args.Contains("--force-keyframes-at-cuts"));
                Assert.Equal(force == false, args.Contains("--no-force-keyframes-at-cuts"));
            }
            var language = args.Contains("Accept-Language:pl-PL,fr-CA");
            Calls.Enqueue((args.Contains("--no-simulate"), language));
            if (args.Contains("--skip-download"))
            {
                // YouTube extraction is replayed from disk. Mirror the actual analyzer arguments
                // to a separate local HTTP file to observe source headers on the wire.
                var mirror = args.ToList();
                mirror[^1] = origin + (language ? "/profile.mp4" : "/analysis.mp4");
                mirror.InsertRange(0, ["--proxy", origin]);
                var probe = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
                    request with { Arguments = mirror, WorkingDirectory = home }, token);
                Assert.True(probe.IsSuccess, probe.StandardErrorText);
            }
            if (args.Contains("--sponsorblock-mark") || args.Contains("--sponsorblock-remove"))
                args.InsertRange(0, ["--sponsorblock-api", origin]);
            args.InsertRange(0, ["--load-pages", "--proxy", origin]);
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
                request with { Arguments = args, WorkingDirectory = Path.Combine(home, "pages") }, token);
            File.AppendAllText(Path.Combine(home, "phases.jsonl"), JsonSerializer.Serialize(new
            {
                resolution = args.Contains("--simulate"), transfer = args.Contains("--no-simulate"),
                sponsor = args.Contains("--sponsorblock-api"), seconds = result.Duration.TotalSeconds,
                input = request.StandardInputBytes.Length, output = result.StandardOutputText.Length
            }) + Environment.NewLine);
            if (force is not null && args.Contains("--no-simulate"))
            {
                NativeEncodes = result.StandardError.Count(line => line.Contains("ffmpeg command line:") && line.Contains("-force_key_frames"));
                Assert.Equal(force.Value ? 1 : 0, NativeEncodes);
            }
            Assert.DoesNotContain("Unable to load request", result.StandardErrorText);
            Assert.True(result.IsSuccess, result.StandardErrorText);
            return result;
        }
    }

    [SponsorReplay, Trait("Fixture", "Stage3Q1Real")]
    [InlineData(SponsorBlockMode.Off, 4)]
    [InlineData(SponsorBlockMode.Mark, 4)]
    [InlineData(SponsorBlockMode.Mark, 14)]
    [InlineData(SponsorBlockMode.Remove, 4)]
    [InlineData(SponsorBlockMode.Remove, 14)]
    [InlineData(SponsorBlockMode.Off, 0)]
    [InlineData(SponsorBlockMode.Mark, 0)]
    [InlineData(SponsorBlockMode.Remove, 0)]
    public Task DefaultServiceThroughEditor(SponsorBlockMode mode, int start) =>
        RunSponsorEditorAsync(mode, start, start == 14, null, null);

    private static async Task RunSponsorEditorAsync(SponsorBlockMode mode, int start, bool modern, string? scenario, bool? force)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario is null ? mode.ToString() + start : scenario + modern);
        var isolated = scenario is not null && mode != SponsorBlockMode.Off && force is null;
        var paths = await MakeProfileAsync(home, token);
        var analyzer = new ConcurrentQueue<(bool Profile, bool Language, bool Source)>();
        var events = new ConcurrentQueue<(bool Service, bool Language, bool Browser, bool Source)>();
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var server = builder.Build();
        server.Run(async context =>
        {
            var req = context.Request;
            var service = req.Path == "/api/skipSegments/627c";
            var language = req.Headers.AcceptLanguage == "pl-PL,fr-CA";
            var marker = req.Headers.ContainsKey("X-Fixture");
            if (req.Path == "/profile.mp4" || req.Path == "/analysis.mp4")
                analyzer.Enqueue((req.Path == "/profile.mp4", language, marker));
            else if (service || req.Path == "/p021.mp4")
                events.Enqueue((service, language, req.Headers.UserAgent.Count > 0,
                    marker || req.Headers.ContainsKey("Cookie") || req.Headers.ContainsKey("Authorization")));
            else { context.Response.StatusCode = 403; return; }
            if (service) await context.Response.WriteAsync(Stage3QServers.Body(start == 0 ? 4 : start));
            else
            {
                var file = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4");
                context.Response.ContentType = "video/mp4";
                context.Response.ContentLength = new FileInfo(file).Length;
                await context.Response.SendFileAsync(file, token);
            }
        });
        await server.StartAsync(token);
        var origin = server.Urls.Single();
        new Stage3OReplay(home).Prepare(origin);
        var replay = new NativeReplay(home, origin, isolated, force);
        if (scenario is not null)
        {
            await RunBuiltInAsync(paths, home, replay, analyzer, events, modern, scenario, mode, force, token);
            return;
        }
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: replay);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            app.Settings.Current.PreferredVideoContainer = mode == SponsorBlockMode.Mark ? PreferredVideoContainer.Mkv : PreferredVideoContainer.Mp4;
            if (start == 0 && mode == SponsorBlockMode.Off) app.Settings.Current.CustomYtDlpArguments = "--add-headers X-Fixture:synthetic";
            Submit(app, start == 14, mode, Url, start != 0);
            var job = Assert.Single(app.Queue.Snapshot());
            Assert.Null(job.LocalSponsor);
            Assert.Equal(mode, job.SponsorBlockOptions.Mode);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            var result = app.Queue.Find(job.Id)!;
            File.WriteAllText(Path.Combine(home, "observed.json"), JsonSerializer.Serialize(new
            {
                result.FinalFile, result.StatusMessageKey, result.HasPostProcessingWarnings,
                Analyzer = analyzer.Select(a => new { a.Profile, a.Language, a.Source }),
                Calls = replay.Calls.Select(c => new { c.Download, c.Language }),
                Requests = events.Select(e => new { e.Service, e.Language, e.Browser, e.Source })
            }));
            Assert.NotEmpty(analyzer);
            Assert.All(analyzer, a => Assert.Equal(a.Profile, a.Language));
            Assert.Equal(mode == SponsorBlockMode.Off && start != 0, analyzer.Any(a => a.Language));
            Assert.Equal(mode == SponsorBlockMode.Off && start == 0, analyzer.Any(a => a.Source));
            Assert.Contains(events, e => !e.Service);
            Assert.Equal(mode == SponsorBlockMode.Off ? 0 : 1, events.Count(e => e.Service));
            Assert.All(events, e =>
            {
                Assert.True(e.Browser);
                Assert.Equal(start != 0 && mode == SponsorBlockMode.Off, e.Language);
                Assert.Equal(start == 0 && mode == SponsorBlockMode.Off, e.Source);
            });
            Assert.Equal(mode == SponsorBlockMode.Remove, result.HasPostProcessingWarnings);
            if (mode == SponsorBlockMode.Remove) Assert.Equal("SponsorBlock.RemoveExperimentalWarning", result.StatusMessageKey);
            Assert.Equal(mode == SponsorBlockMode.Mark ? ".mkv" : ".mp4", Path.GetExtension(result.FinalFile));
            Assert.Single(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }

    [SponsorReplay, Trait("Fixture", "Stage3Q1Real")]
    [InlineData(false, SponsorBlockMode.Mark)]
    [InlineData(true, SponsorBlockMode.Mark)]
    [InlineData(false, SponsorBlockMode.Remove)]
    [InlineData(true, SponsorBlockMode.Remove)]
    public Task ForeignBucketPublishesOnceAndJsonRetryRetainsOutcome(bool modern, SponsorBlockMode mode) =>
        VerifyPrefixAsync(modern, mode, false);

    [SponsorReplay, Trait("Fixture", "Stage3Q3Recovery")]
    [InlineData(true, SponsorBlockMode.Remove)]
    [InlineData(false, SponsorBlockMode.Mark)]
    public Task BuiltInPrefixMissIsStillEmptyAfterJsonRepair(bool modern, SponsorBlockMode mode) =>
        VerifyPrefixAsync(modern, mode, true);

    private static async Task VerifyPrefixAsync(bool modern, SponsorBlockMode mode, bool builtIn)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "prefix-" + mode + modern);
        var paths = await MakeProfileAsync(home, token);
        var source = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4");
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(new() { [21] = source }, requests, token);
        var replay = new Stage3OReplay(home, prefixFixture: true) { BlockJsonWrite = true };
        replay.Prepare(server.Urls.Single());
        if (!builtIn) await new SponsorServers(paths).SaveAsync("A", Stage3QServers.A, null, token);
        var calls = new ConcurrentQueue<string>();
        var body = JsonSerializer.Serialize(new[] { Stage3Q1Tests.Row(Stage3Q1Tests.Peer, 1, 900) });
        var api = new SponsorApi(() => new Stage3Q1Tests.Reply(HttpStatusCode.OK, body, calls));
        Guid id;
        using (var app = replay.Open(paths))
        {
            app.VODExecutor.SponsorApi = api;
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                app.Settings.Current.PreferredVideoContainer = PreferredVideoContainer.Mp4;
                Submit(app, modern, mode, Url.Replace(Id, Stage3Q1Tests.Target), true, local: true, builtIn: builtIn);
                var job = Assert.Single(app.Queue.Snapshot());
                id = job.Id;
                Assert.Equal(mode, job.LocalSponsor!.Mode);
                Assert.False(job.LocalSponsor.KeepFull);
                Assert.Equal(builtIn, job.LocalSponsor.Processor == SponsorProcessor.Isolated);
                await Stage3OReplayTests.RunAsync(app, [id], token);
                Assert.Equal("Comments.ExportFailed", app.Queue.Find(id)!.StatusMessageKey);
            }
            finally { await app.ShutdownAsync(); }
        }
        replay.RestoreWrites();
        var transfers = requests.Count;
        Assert.True(transfers > 0);
        for (var pass = 0; pass < 3; pass++)
        {
            using var app = replay.Open(paths);
            app.VODExecutor.SponsorApi = api;
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                if (pass == 0)
                {
                    using var host = ModernFormsTestHost.Create();
                    var view = OpenLocalDownloads(app, modern, host);
                    Task? retry = null;
                    Ui(host, () => retry = view.RetryCommentExportAsync(id));
                    WaitForTool(host, () => retry!.IsCompleted);
                    await retry!;
                }
                if (pass == 0) await app.Queue.SaveAsync(token);
                var item = app.Queue.Find(id)!;
                Assert.Equal("SponsorServer.Empty", item.StatusMessageKey);
                Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(item.FinalFile!));
                Stage3OReplay.VerifyFile(Assert.Single(item.Artifacts!.Value, x => x.Kind == DownloadArtifactKind.Metadata).Path!, true);
                Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                Assert.Equal(id, Assert.Single(await app.Archives.SearchAsync("default", "", 20, token)).JobId);
                Assert.Equal(["/api/skipSegments/5f6b"], calls);
                Assert.Equal(transfers, requests.Count);
                Assert.Single(replay.Calls, c => c.StartsWith("media "));
                Assert.Equal(2, replay.Calls.Count(c => c.StartsWith("comments ")));
            }
            finally { await app.ShutdownAsync(); }
        }
    }

    private static void Submit(AppServices app, bool modern, SponsorBlockMode mode, string url, bool language, bool local = false, bool builtIn = false, bool? force = null, bool keep = false, bool disable = false)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        StartLocalAnalysis(host, view, modern, url);
        WaitForTool(host, () => Find<Button>(view, "AddToQueueButton").Enabled);
        Click(host, view, "AdvancedOptionsButton");
        TestWindowHost? Dialog() => host.Windows.FirstOrDefault(w => !w.IsClosed && w.FormRoot is AdvancedDownloadOptionsForm);
        Pump(host, () => Dialog() is not null);
        var modal = Dialog()!;
        var root = Root(Assert.IsType<AdvancedDownloadOptionsForm>(modal.FormRoot));
        void Show(string option)
        {
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = option);
            Click(host, root, "AdvancedOptionFind");
        }
        Show("--add-headers");
        if (language) Ui(host, () => Find<TextBox>(root, "Network.Language").Text = "pl-PL,fr-CA");
        if (disable)
        {
            Show("--force-keyframes-at-cuts");
            Ui(host, () => Find<CheckBox>(root, "PostOptionsNoSponsor").Checked = true);
        }
        if (force is not null)
        {
            Show("--force-keyframes-at-cuts");
            Ui(host, () => Find<ComboBox>(root, "PostOptions.Keyframes").SelectedIndex = force.Value ? 1 : 2);
        }
        Show("--sponsorblock-api");
        Ui(host, () => Find<ComboBox>(root, "AdvancedSponsorBlockMode").SelectedIndex = 1 + (int)(disable ? SponsorBlockMode.Remove : mode));
        Ui(host, () => Find<TextBox>(root, "AdvancedSponsorBlockCategories").Text = "sponsor");
        if (language && mode == SponsorBlockMode.Mark)
            Ui(host, () => Find<TextBox>(root, "PostOptions.SponsorChapterName").Text = "Test %(category)s");
        if (builtIn && mode != SponsorBlockMode.Off && force != false)
        {
            Assert.Equal(0, Find<ComboBox>(root, "SponsorServer.Title").SelectedIndex);
            if (force is null) Ui(host, () => Find<ComboBox>(root, "SponsorCut.Method").SelectedIndex = 1);
            Assert.Contains(SponsorServer.DefaultOrigin, Find<Label>(root, "SponsorCut.Notice").Text);
            Ui(host, () => Find<CheckBox>(root, "SponsorServer.Consent").Checked = true);
            if (mode == SponsorBlockMode.Remove)
                Ui(host, () => Find<CheckBox>(root, "SponsorServer.Reencode").Checked = true);
            if (keep) Ui(host, () => Find<CheckBox>(root, "SponsorServer.Keep").Checked = true);
        }
        if (local)
        {
            if (!builtIn) Ui(host, () => Find<ComboBox>(root, "SponsorServer.Title").SelectedIndex = 1);
            Ui(host, () => Find<CheckBox>(root, "SponsorServer.Consent").Checked = true);
            if (mode == SponsorBlockMode.Remove)
                Ui(host, () => Find<CheckBox>(root, "SponsorServer.Reencode").Checked = true);
            Show("--download-archive");
            Ui(host, () => Find<ComboBox>(root, "Archive.Mode").SelectedIndex = (int)DownloadArchiveMode.SkipExisting);
            Show("--extractor-args");
            Ui(host, () => Find<ComboBox>(root, "Comments.Write").SelectedIndex = 1);
            Click(host, root, "CommentsEnableJson");
            Ui(host, () => Find<TextBox>(root, "CommentOptions.Total").Text = "25");
            Ui(host, () => Find<ComboBox>(root, "CommentOptions.Order").SelectedIndex = (int)Top.Order);
            Ui(host, () => Find<ComboBox>(root, "CommentOptions.Replies").SelectedIndex = Top.RepliesPerThread);
        }
        Click(host, root, "AdvancedOptionsApply");
        if (language && !local && !builtIn && mode != SponsorBlockMode.Off)
        {
            Assert.False(modal.IsClosed);
            Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text == app.Localization["Network.SponsorHeaders"]);
            Assert.Empty(app.Queue.Snapshot());
            Show("--add-headers");
            Ui(host, () => Find<TextBox>(root, "Network.Language").Text = "");
            Click(host, root, "AdvancedOptionsApply");
        }
        if (builtIn && !modal.IsClosed) Assert.Fail(string.Join(" / ", root.Controls.OfType<Label>().Select(l => l.Text)));
        Pump(host, () => modal.IsClosed);
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
    }
}
