using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3QServers;
using static ModernTubeDownloader.Tests.Stage3QPolicyTests;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3QRecoveryTests
{
    internal sealed class ChildHandler(string home) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var builtIn = File.Exists(Path.Combine(home, "sponsor-default"));
            Assert.Equal(builtIn ? SponsorServer.DefaultOrigin : A, request.RequestUri!.GetLeftPart(UriPartial.Authority));
            File.AppendAllLines(Path.Combine(home, "invocations.txt"), [builtIn ? "built-in" : "server A"]);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body(4)) });
        }
    }

    private static Dictionary<int, string> Movie => new()
        { [21] = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4") };

    [SponsorReplay]
    [InlineData("retry")]
    [InlineData("missing")]
    [InlineData("fallback")]
    [InlineData("empty")]
    [InlineData("collision")]
    [InlineData("changed")]
    [Trait("Fixture", "Stage3QReal")]
    public Task IsolatedFailuresPreserveSourcesAndChoices(string scenario) => RunFailureAsync(scenario, false);

    [SponsorReplay, Trait("Fixture", "Stage3Q3Recovery")]
    [InlineData("retry")]
    [InlineData("collision")]
    [InlineData("changed")]
    [InlineData("source")]
    [InlineData("errors")]
    public Task DefaultFailuresPreserveSourcesAndChoices(string scenario) => RunFailureAsync(scenario, true);

    private static async Task RunFailureAsync(string scenario, bool builtIn)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        await using var api = new Stage3QServers { DefaultOnly = builtIn };
        await api.StartAsync(token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        var store = new SponsorServers(paths);
        var local = builtIn
            ? new SponsorSelection(await store.DefaultAsync(true, false, token), true, true, scenario is "source" or "changed", SponsorProcessor.Isolated)
            : Choice with { Server = (await store.SaveAsync("A", A, null, token))!, KeepFull = scenario == "fallback" };
        YtDlpMediaIntent intent = new(Output: new(Template: "%(id)s.%(ext)s"),
            Workflow: builtIn ? new(Archive: new("fixture", DownloadArchiveMode.SkipExisting)) : null);
        var job = builtIn ? Stage3Q3PolicyTests.Approved(local, intent) : Job(local, intent);
        var output = Path.Combine(home, "output", Id + ".mp4");
        var work = Directory.CreateDirectory(Path.Combine(home, "work")).FullName;
        if (scenario == "missing")
        {
            var settings = new SettingsService(paths, new NullAppLogger());
            await settings.LoadAsync(token);
            settings.Current.CustomFfmpegPath = Path.Combine(home, "absent.exe");
            await settings.SaveAsync(token);
        }
        using var app = replay.Open(paths);
        try
        {
            app.VODExecutor.SponsorApi = api.Api;
            await app.Tools.Initialization.WaitAsync(token);
            app.Queue.Add(job);
            Task Execute(CancellationToken ct) => app.VODExecutor.ExecuteAsync(job, (action, _) => action(job), ct);
            async Task UnpublishedAsync()
            {
                Assert.False(File.Exists(output));
                Assert.Empty(app.History.Snapshot());
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
            }
            if (builtIn && scenario == "changed")
            {
                await store.DefaultAsync(false, true, token);
                Assert.Equal("SponsorServer.Changed", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                Assert.Empty(api.Calls);
                Assert.Empty(replay.Calls);
                await UnpublishedAsync();
                return;
            }
            if (scenario == "source")
            {
                foreach (var page in Directory.EnumerateFiles(Path.Combine(home, "pages"), "*.dump"))
                    File.WriteAllText(page, File.ReadAllText(page).Replace("\"lengthSeconds\": \"24\"", "\"lengthSeconds\": \"36\""));
                Assert.Equal("SponsorServer.Source", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                Assert.Empty(api.Calls);
                await UnpublishedAsync();
                return;
            }
            if (scenario == "errors")
            {
                api.Fault = "html";
                Assert.Equal("SponsorCut.Bad404", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                api.Fault = "{";
                Assert.Equal("SponsorServer.Invalid", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                api.Fault = "delay";
                Assert.Equal("SponsorCut.Timeout", (await Assert.ThrowsAsync<IOException>(() => Execute(token))).Message);
                Assert.Equal(3, api.Calls.Count);
                Assert.Single(replay.Calls);
                await UnpublishedAsync();
                return;
            }
            if (scenario == "changed")
            {
                var swapped = await store.SaveAsync("A", B, local.Server.Revision, token);
                Assert.Equal("SponsorServer.Changed", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                await store.SaveAsync("A", null, swapped!.Revision, token);
                Assert.Equal("SponsorServer.Changed", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                Assert.Empty(api.Calls);
                Assert.Empty(replay.Calls);
                return;
            }
            if (scenario == "missing")
            {
                Assert.Equal("PostOptions.FfmpegFailed", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                Assert.Empty(api.Calls);
                Assert.Empty(replay.Calls);
                return;
            }
            if (scenario == "collision")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, "foreign");
                app.Settings.Current.ConflictBehavior = FileConflictBehavior.Fail;
                Assert.Equal("OutputOptions.OutputCollision", (await Assert.ThrowsAsync<IOException>(() => Execute(token))).Message);
                Assert.Equal("foreign", File.ReadAllText(output));
                var source = Assert.Single(Directory.GetFiles(work, "sponsor-input.mp4", SearchOption.AllDirectories));
                var original = File.ReadAllBytes(source);
                File.WriteAllBytes(source, new byte[original.Length]);
                Assert.Equal("SponsorServer.Source", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                Assert.Single(api.Calls);
                Assert.Single(replay.Calls);
                Assert.Empty(app.History.Snapshot());
                if (builtIn) Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
                return;
            }
            if (scenario == "retry")
            {
                api.Fault = "delay";
                using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    var pending = Execute(waiting.Token);
                    while (api.Calls.IsEmpty && !pending.IsCompleted) await Task.Delay(20, token);
                    waiting.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                    Assert.False(File.Exists(output));
                }
                api.Fault = "redirect";
                var missing = await Assert.ThrowsAsync<IOException>(() => Execute(token));
                Assert.Equal("SponsorServer.Unavailable", missing.Message);
                Assert.False(DownloadFailureClassifier.Classify(missing).Retryable);
                api.Fault = "malformed";
                Assert.Equal("SponsorServer.Invalid", (await Assert.ThrowsAsync<InvalidDataException>(() => Execute(token))).Message);
                api.Fault = null;
                using (var cutting = CancellationTokenSource.CreateLinkedTokenSource(token))
                using (var watcher = new FileSystemWatcher(work, "removed-*.mp4") { IncludeSubdirectories = true })
                {
                    watcher.Created += (_, _) => cutting.Cancel();
                    watcher.EnableRaisingEvents = true;
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(cutting.Token));
                    Assert.False(File.Exists(output));
                    Assert.Empty(app.History.Snapshot());
                }
                Assert.Single(Directory.GetFiles(work, "sponsor-input.mp4", SearchOption.AllDirectories));
            }
            else api.Fault = scenario == "empty" ? "404" : "bad response";
            await Execute(token);
            Assert.Equal(DownloadStatus.Completed, job.Status);
            Assert.Single(app.History.Snapshot());
            Assert.Single(replay.Calls);
            Assert.Equal(scenario == "retry" ? 5 : 1, api.Calls.Count);
            Assert.All(api.Calls, selected => Assert.Equal(builtIn ? SponsorServer.DefaultOrigin : A, selected));
            Assert.Equal(scenario switch { "retry" => "SponsorServer.Removed", "empty" => "SponsorServer.Empty",
                _ => "SponsorServer.KeptInvalid" }, job.StatusMessageKey);
            Assert.Empty(Directory.GetFiles(work, "sponsor-input.mp4", SearchOption.AllDirectories));
            if (scenario != "retry") Assert.Equal(File.ReadAllBytes(Movie[21]), File.ReadAllBytes(output));
            else File.WriteAllText(Path.Combine(home, "published.json"), JsonSerializer.Serialize(new { RemoveA = output }));
        }
        finally { await app.ShutdownAsync(); }
    }

    [SponsorReplay]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3QReal")]
    public async Task RenameRecoveryOrCommentRepairNeverRepeatsTheMediaOperation(bool crash)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), crash ? "cut" : "comments");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        var replay = new Stage3OReplay(home) { BlockJsonWrite = !crash };
        replay.Prepare(server.Urls.Single());
        File.WriteAllText(Path.Combine(home, "sponsor-test"), "");
        var store = new SponsorServers(paths);
        var local = Choice with { Server = (await store.SaveAsync("A", A, null, token))! };
        var media = Stage3OReplay.Plan(crash ? null : Top) with { Mode = YtDlpFormatMode.Mtd, Format = null };
        var job = Job(local, media);
        var id = job.Id;
        using (var app = replay.Open(paths))
        {
            try
            {
                app.Queue.Add(job);
                Assert.Equal(0, app.Queue.AddRangeSkippingDuplicates([Job(local, media)]).Added);
                await app.Queue.SaveAsync(token);
                Assert.Empty(replay.Calls);
                if (crash)
                {
                    app.Settings.Current.QueuePaused = false;
                    await app.Settings.SaveAsync(token);
                }
                else
                {
                    app.VODExecutor.SponsorApi = new(() => new ChildHandler(home));
                    await Stage3OReplayTests.RunAsync(app, [id], token);
                    Assert.Equal("Comments.ExportFailed", app.Queue.Find(id)!.StatusMessageKey);
                }
            }
            finally { await app.ShutdownAsync(); }
        }
        var trace = Path.Combine(home, "invocations.txt");
        var output = Path.Combine(home, "output");
        if (crash)
        {
            await WriteChildRequestAsync(home, id, DownloadRecoveryPoint.PrimaryMediaRenamed, token);
            await RunChildAsync(home, id, "cut", token, DownloadRecoveryPoint.PrimaryMediaRenamed);
            Assert.Equal(["analyze", "download", "server A"], File.ReadAllLines(trace));
            var primary = Assert.Single(Directory.GetFiles(output, "*.mp4"));
            var original = await File.ReadAllBytesAsync(primary, token);
            var count = requests.Count;
            await store.SaveAsync("A", null, local.Server.Revision, token);
            var first = await ChildObserveAsync(home, id, "retry", token);
            var again = await ChildObserveAsync(home, id, "again", token);
            Assert.NotEqual(first.Pid, again.Pid);
            foreach (var observation in new[] { first, again })
            {
                Assert.Equal(DownloadStatus.Completed, observation.After);
                Assert.Equal(id, Assert.Single(observation.History).QueueItemId);
                Assert.Equal(id, Assert.Single(observation.Archive).JobId);
                Assert.Equal(primary, observation.Final);
                Assert.Equal("SponsorServer.Removed", Assert.Single(observation.History).Artifacts!.Value
                    .Single(artifact => artifact.Kind == DownloadArtifactKind.PrimaryMedia).MediaProbe!.SponsorResult);
            }
            Assert.Equal(original, File.ReadAllBytes(Assert.Single(Directory.GetFiles(output, "*.mp4"))));
            Assert.Equal(count, requests.Count);
            Assert.Equal(["analyze", "download", "server A"], File.ReadAllLines(trace));
            File.WriteAllText(Path.Combine(home, "published.json"), JsonSerializer.Serialize(new { RemoveA = primary }));
        }
        else
        {
            replay.RestoreWrites();
            using var app = replay.Open(paths);
            app.VODExecutor.SponsorApi = new(() => new ChildHandler(home));
            try
            {
                var saved = app.Queue.Find(id)!;
                Assert.Equal(Top, YtDlpJobOptions.Read(saved, app.Settings.Current.LegacyArguments)!.Media!.Output!.CommentOptions);
                await app.VODExecutor.RetryCommentExportAsync(saved, token);
                Stage3OReplay.VerifyFile(Path.ChangeExtension(saved.FinalFile!, ".json"), true);
                var hit = Job(local, media);
                app.Queue.Add(hit);
                await Stage3OReplayTests.RunAsync(app, [hit.Id], token, DownloadStatus.Cancelled);
                Assert.Equal("Archive.Existing", app.Queue.Find(hit.Id)!.StatusMessageKey);
                Assert.Single(File.ReadAllLines(trace), line => line == "server A");
                Assert.Single(replay.Calls, line => line.StartsWith("media"));
                Assert.Single(app.History.Snapshot());
            }
            finally { await app.ShutdownAsync(); }
        }
    }
}
