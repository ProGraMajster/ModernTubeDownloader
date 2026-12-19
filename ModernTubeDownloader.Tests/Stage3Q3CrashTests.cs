using System.Collections.Concurrent;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [SponsorReplay, Trait("Fixture", "Stage3Q3Recovery")]
    [InlineData(true)]
    public async Task DefaultCutSurvivesProcessDeathAndJsonRepair(bool modern)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "crash");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        var source = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3Q_SOURCE")!, "p021.mp4");
        await using var server = await StartServer(new() { [21] = source }, requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        var checkpoints = Path.Combine(home, "packaging-checkpoints.txt");
        var trace = Path.Combine(home, "invocations.txt");
        foreach (var name in new[] { "sponsor-test", "sponsor-default", "packaging-checkpoints.txt" })
            File.WriteAllText(Path.Combine(home, name), "");
        var store = new SponsorServers(paths);
        var choice = new SponsorSelection(await store.DefaultAsync(true, false, token), true, true, false, SponsorProcessor.Isolated);
        var media = Stage3OReplay.Plan(Top) with { Mode = YtDlpFormatMode.Mtd, Format = null };
        var job = Stage3Q3PolicyTests.Approved(choice, media);
        var id = job.Id;
        using (var app = replay.Open(paths))
        {
            try
            {
                app.Queue.Add(job);
                await app.Queue.SaveAsync(token);
                app.Settings.Current.QueuePaused = false;
                await app.Settings.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        await WriteChildRequestAsync(home, id, DownloadRecoveryPoint.PrimaryMediaRenamed, token);
        await RunChildAsync(home, id, "cut", token, DownloadRecoveryPoint.PrimaryMediaRenamed);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(home, "output"), "*.mp4"));
        var bytes = File.ReadAllBytes(file);
        int transfers = requests.Count;
        await store.DefaultAsync(false, true, token);
        var first = await ChildObserveAsync(home, id, "retry", token);
        var again = await ChildObserveAsync(home, id, "again", token);
        Assert.NotEqual(first.Pid, again.Pid);
        foreach (var observed in new[] { first, again })
        {
            Assert.Equal(DownloadStatus.Completed, observed.After);
            Assert.Equal(id, Assert.Single(observed.History).QueueItemId);
            Assert.Equal(id, Assert.Single(observed.Archive).JobId);
            Assert.Equal(file, observed.Final);
        }
        for (var pass = 0; pass < 2; pass++)
        {
            using var app = replay.Open(paths);
            app.VODExecutor.SponsorApi = new(() => new Stage3QRecoveryTests.ChildHandler(home));
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                if (pass == 0)
                {
                    Assert.Equal("Comments.ExportFailed", app.Queue.Find(id)!.StatusMessageKey);
                    using (var host = ModernFormsTestHost.Create())
                    {
                        var view = OpenLocalDownloads(app, modern, host);
                        Task? repair = null;
                        Ui(host, () => repair = view.RetryCommentExportAsync(id));
                        WaitForTool(host, () => repair!.IsCompleted);
                        repair!.GetAwaiter().GetResult();
                    }
                    await app.Queue.SaveAsync(token);
                }
                var item = app.Queue.Find(id)!;
                Assert.Equal("SponsorServer.Removed", item.StatusMessageKey);
                Assert.Equal(file, Assert.Single(item.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.PrimaryMedia).Path);
                Stage3OReplay.VerifyFile(Assert.Single(item.Artifacts!.Value, a => a.Kind == DownloadArtifactKind.Metadata).Path!, true);
                Assert.Equal(id, Assert.Single(app.History.Snapshot()).QueueItemId);
                Assert.Equal(id, Assert.Single(await app.Archives.SearchAsync("fixture", "", 20, token)).JobId);
                Assert.Equal(bytes, File.ReadAllBytes(file));
                Assert.Equal(transfers, requests.Count);
                Assert.Single(File.ReadLines(checkpoints), s => s == "IntervalEncodingStarted");
                Assert.Single(File.ReadLines(trace), s => s == "built-in");
                Assert.Single(replay.Calls, s => s.StartsWith("media "));
                Assert.Equal(2, replay.Calls.Count(s => s.StartsWith("comments ")));
            }
            finally { await app.ShutdownAsync(); }
        }
    }
}
