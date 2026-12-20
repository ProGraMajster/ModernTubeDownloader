using System.Collections.Concurrent;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3RTests
{
    internal static void ChangePages(string home, string version)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(home, "pages"), "*.dump"))
        {
            var data = File.ReadAllText(file);
            foreach (var old in new[] { "Controlled discussion", "Discussion B", "Discussion C" })
                data = data.Replace(old, "Discussion " + version);
            foreach (var old in new[] { "TOP", "Top B", "Top C" })
                data = data.Replace("\"simpleText\": \"" + old + "\"", "\"simpleText\": \"Top " + version + "\"");
            File.WriteAllText(file, data);
        }
        Assert.Contains(Directory.GetFiles(Path.Combine(home, "pages")), f => File.ReadAllText(f).Contains("Top " + version));
    }

    [CommentReplayTheory, Trait("Fixture", "Stage3RRecovery")]
    [InlineData(true)]
    public async Task OnlyAnApprovedRefreshSurvivesProcessDeath(bool enabled)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(220));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "refreshCrash");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        File.WriteAllText(Path.Combine(home, "sponsor-test"), "");
        var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
            media: Stage3OReplay.Plan(Top), hasExplicitMedia: true, localDownloads: enabled);
        using (var app = replay.Open(paths))
        {
            try
            {
                app.Queue.Add(job);
                await Stage3OReplayTests.RunAsync(app, [job.Id], token);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        var movie = Path.Combine(home, "output", Id + ".mp4");
        var json = Path.ChangeExtension(movie, ".json");
        var bytes = File.ReadAllBytes(movie);
        var hits = requests.Count;
        var count = 0;
        var original = File.ReadAllBytes(json);
        ChangePages(home, "B");
        using (var app = replay.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var preview = await app.RefreshJson.PreviewAsync(job.Id, token);
                Assert.Contains("Top B", preview.Json);
                Assert.Contains("Discussion B", preview.Json);
            }
            finally { await app.ShutdownAsync(); }
        }
        Assert.Equal(original, File.ReadAllBytes(json));
        var processCount = File.ReadAllLines(Path.Combine(home, "invocations.txt")).Length;
        File.WriteAllText(Path.Combine(home, "packaging-checkpoints.txt"), "");
        foreach (var point in new[] { DownloadRecoveryPoint.JsonRefreshIntent, DownloadRecoveryPoint.JsonRefreshSecured,
                     DownloadRecoveryPoint.JsonRefreshRenamed, DownloadRecoveryPoint.JsonRefreshReferences })
        {
            var version = ++count % 2 == 1 ? "B" : "C";
            ChangePages(home, version);
            await WriteChildRequestAsync(home, job.Id, point, token);
            await RunChildAsync(home, job.Id, "cut", token, point);
            var prior = replay.Calls;
            var first = await ChildObserveAsync(home, job.Id, "observe", token);
            var updated = File.ReadAllBytes(json);
            var second = await ChildObserveAsync(home, job.Id, "again", token);
            Assert.NotEqual(first.Pid, second.Pid);
            Assert.Contains("Top " + version, File.ReadAllText(json));
            Assert.Equal(updated, File.ReadAllBytes(json));
            Assert.Equal(bytes, File.ReadAllBytes(movie));
            Assert.Equal(hits, requests.Count);
            Assert.Equal(prior, replay.Calls);
            var calls = File.ReadAllLines(Path.Combine(home, "invocations.txt"));
            Assert.Single(calls, c => c == "download");
            Assert.All(calls, c => Assert.True(c is "analyze" or "download"));
            Assert.Equal(processCount + count, calls.Length);
            Assert.DoesNotContain(File.ReadAllLines(Path.Combine(home, "packaging-checkpoints.txt")),
                checkpoint => checkpoint is "ArchiveSaved" or "IntervalEncodingStarted");
            Assert.Equal(2 + count, replay.Calls.Count(c => c.StartsWith("comments ")));
            Assert.Single(replay.Calls, c => c.StartsWith("media "));
            Assert.Equal(2, Directory.GetFiles(Path.Combine(home, "output")).Length);
            Assert.Empty(Directory.GetFiles(Path.Combine(paths.RootDirectory, "JsonRefresh")));
            foreach (var state in new[] { first, second })
            {
                Assert.Equal(DownloadStatus.Completed, state.After);
                Assert.Equal(job.Id, Assert.Single(state.Archive).JobId);
                var history = Assert.Single(state.History);
                Assert.Equal(job.Id, history.QueueItemId);
                Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(updated)),
                    history.Artifacts!.Value.Single(e => e.Kind == DownloadArtifactKind.Metadata).Sha256);
            }
        }
    }

    internal static Dictionary<int, string> Movie => new()
        { [21] = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4") };

    [CommentReplayTheory, Trait("Fixture", "Stage3RBaseline")]
    [InlineData(true)]
    public async Task RepairOfPublishedJsonReplaysReceiptEvenAfterSourceChanges(bool top)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "baseline");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        using var app = replay.Open(paths);
        try
        {
            var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
                media: Stage3OReplay.Plan(Top), hasExplicitMedia: true);
            app.Queue.Add(job);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            job = app.Queue.Find(job.Id)!;
            var json = Path.ChangeExtension(job.FinalFile!, ".json");
            Stage3OReplay.VerifyFile(json, top);
            var prior = File.ReadAllBytes(json);
            var calls = replay.Calls;
            var hits = requests.Count;
            ChangePages(home, "B");
            await app.VODExecutor.RetryCommentExportAsync(job, token);
            Assert.Equal(calls, replay.Calls);
            Assert.Equal(hits, requests.Count);
            Assert.Equal(prior, File.ReadAllBytes(json));
            Assert.Single(app.History.Snapshot());
            Assert.Single(await app.Archives.SearchAsync("fixture", "", 20, token));
        }
        finally { await app.ShutdownAsync(); }
    }
}
