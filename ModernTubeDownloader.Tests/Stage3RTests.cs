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
