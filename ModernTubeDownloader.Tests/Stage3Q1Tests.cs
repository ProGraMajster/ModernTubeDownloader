using System.Collections.Concurrent;
using System.Net;
using System.Text;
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
    public async Task CharacterizePrefixAndErrorPage()
    {
        Assert.All(new[] { Target, Peer }, id => Assert.Equal("5f6b", SponsorGrant.Hash(id)[..4].ToLowerInvariant()));
        var calls = new ConcurrentQueue<string>();
        Task<SponsorInterval[]> Read(HttpStatusCode code, string content) =>
            new SponsorApi(() => new Reply(code, content, calls)).ReadAsync(Server, Job().LocalSponsor!, Target, 24, null, default);
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(HttpStatusCode.OK, JsonSerializer.Serialize(new[] { Row(Peer) })));
        Assert.Empty(await Read(HttpStatusCode.NotFound, "<html>gateway</html>"));
        Assert.Equal(Enumerable.Repeat("/api/skipSegments/5f6b", 2), calls);
    }
}

public sealed partial class ExperiencePresentationTests
{
    private sealed class NativeReplay(string home, string origin) : IProcessRunner
    {
        internal readonly ConcurrentQueue<(bool Download, bool Language)> Calls = new();
        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments.ToList();
            Assert.Equal(Url, args[^1]);
            Assert.DoesNotContain("--sponsorblock-api", args);
            Assert.DoesNotContain("--proxy", args);
            Calls.Enqueue((args.Contains("--no-simulate"), args.Contains("Accept-Language:pl-PL,fr-CA")));
            if (args.Contains("--sponsorblock-mark") || args.Contains("--sponsorblock-remove"))
                args.InsertRange(0, ["--sponsorblock-api", origin]);
            args.InsertRange(0, ["--load-pages", "--proxy", origin]);
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
                request with { Arguments = args, WorkingDirectory = Path.Combine(home, "pages") }, token);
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
    public async Task DefaultServiceThroughEditor(SponsorBlockMode mode, int start)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), mode.ToString() + start);
        var paths = await MakeProfileAsync(home, token);
        var events = new ConcurrentQueue<(bool Service, bool Language, bool Browser, bool Source)>();
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var server = builder.Build();
        server.Run(async context =>
        {
            var req = context.Request;
            var service = req.Path == "/api/skipSegments/627c";
            if (!service && req.Path != "/p021.mp4") { context.Response.StatusCode = 403; return; }
            events.Enqueue((service, req.Headers.AcceptLanguage == "pl-PL,fr-CA", req.Headers.UserAgent.Count > 0,
                req.Headers.ContainsKey("X-Fixture") || req.Headers.ContainsKey("Cookie") || req.Headers.ContainsKey("Authorization")));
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
        var replay = new NativeReplay(home, origin);
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, ytDlpInvocations: replay);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            app.Settings.Current.PreferredVideoContainer = mode == SponsorBlockMode.Mark ? PreferredVideoContainer.Mkv : PreferredVideoContainer.Mp4;
            if (start == 0) app.Settings.Current.CustomYtDlpArguments = "--add-headers X-Fixture:synthetic";
            Submit(app, start == 14, mode, Url, start != 0);
            var job = Assert.Single(app.Queue.Snapshot());
            Assert.Null(job.LocalSponsor);
            Assert.Equal(mode, job.SponsorBlockOptions.Mode);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            var result = app.Queue.Find(job.Id)!;
            File.WriteAllText(Path.Combine(home, "observed.json"), JsonSerializer.Serialize(new
            {
                result.FinalFile, result.StatusMessageKey, result.HasPostProcessingWarnings,
                Calls = replay.Calls.Select(c => new { c.Download, c.Language }),
                Requests = events.Select(e => new { e.Service, e.Language, e.Browser, e.Source })
            }));
            Assert.NotEmpty(events);
            Assert.Equal(mode == SponsorBlockMode.Off ? 0 : 1, events.Count(e => e.Service));
            Assert.All(events, e => Assert.True(e.Language == (start != 0) && e.Browser && e.Source == (start == 0)));
            Assert.Single(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }

    private static void Submit(AppServices app, bool modern, SponsorBlockMode mode, string url, bool language)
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
        Show("--sponsorblock-api");
        Ui(host, () => Find<ComboBox>(root, "AdvancedSponsorBlockMode").SelectedIndex = 1 + (int)mode);
        Ui(host, () => Find<TextBox>(root, "AdvancedSponsorBlockCategories").Text = "sponsor");
        if (language && mode == SponsorBlockMode.Mark)
            Ui(host, () => Find<TextBox>(root, "PostOptions.SponsorChapterName").Text = "Test %(category)s");
        Click(host, root, "AdvancedOptionsApply");
        Pump(host, () => modal.IsClosed);
        Click(host, view, "AddToQueueButton");
        Pump(host, () => app.Queue.Snapshot().Count == 1);
    }
}
