using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3RTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [CommentReplayTheory, Trait("Fixture", "Stage3RControls")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RefreshPublishedDiscussionInDownloads(bool modern, bool warning)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), modern ? "modern" : "classic");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        await using var api = new Stage3QServers { DefaultOnly = true, Fault = warning ? "html" : null };
        await api.StartAsync(token);
        var operations = new ConcurrentQueue<DownloadRecoveryPoint>();
        var status = warning ? "SponsorCut.Kept404" : "SponsorServer.Removed";
        var snapshots = new List<object>();
        File.WriteAllText(Path.Combine(home, "sponsor-test"), "");
        string[] Processes() => File.ReadAllLines(Path.Combine(home, "invocations.txt"));
        Guid id;
        string movie, json;
        DateTimeOffset completed;
        string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        using (var app = replay.Open(paths))
        {
            try
            {
                app.VODExecutor.SponsorApi = api.Api;
                await app.Tools.Initialization.WaitAsync(token);
                app.Settings.Current.PreferredVideoContainer = PreferredVideoContainer.Mp4;
                Submit(app, modern, SponsorBlockMode.Remove, Url, true, local: true, builtIn: true, keep: warning);
                var queued = Assert.Single(app.Queue.Snapshot());
                Assert.True(queued.LocalJsonSource);
                id = queued.Id;
                DownloadRecoveryCheckpoint.Observer = operations.Enqueue;
                await Stage3OReplayTests.RunAsync(app, [id], token);
                var job = app.Queue.Find(id)!;
                Assert.Equal(status, job.StatusMessageKey);
                movie = job.FinalFile!;
                json = Path.ChangeExtension(movie, ".json");
                Stage3OReplay.VerifyFile(json, true);
                completed = Assert.Single(app.History.Snapshot()).CompletedAt;
                await app.Queue.SaveAsync(token);
                var preset = await app.DownloadPresets.SaveAsync(null, "Discussion", new(Media: Stage3OReplay.Plan(Top)), token);
                await app.DownloadPresets.SaveAsync(preset.Id, preset.Name, new(Media: Stage3OReplay.Plan(New)), token);
            }
            finally { DownloadRecoveryCheckpoint.Observer = null; await app.ShutdownAsync(); }
        }

        Assert.Single(api.Calls);
        Assert.Equal(warning ? 0 : 1, operations.Count(p => p == DownloadRecoveryPoint.IntervalEncodingStarted));
        var media = Hash(movie);
        var hits = requests.Count;
        var hashes = new List<string>();
        var sequence = new[] { "A", "B", "reopen", "reopen", "C", "same" };
        var initial = replay.Calls.Length;
        var started = Processes();
        Assert.Single(started, entry => entry == "download");
        var probes = 0;
        foreach (var phase in sequence)
        {
            using var app = replay.Open(paths);
            try
            {
                app.VODExecutor.SponsorApi = api.Api;
                await app.Tools.Initialization.WaitAsync(token);
                await app.RefreshRecovery;
                DownloadRecoveryCheckpoint.Observer = operations.Enqueue;
                var stamp = File.GetLastWriteTimeUtc(json);
                if (phase is "B" or "C" or "same")
                {
                    if (phase != "same") ChangePages(home, phase);
                    if (phase == "B")
                    {
                        RefreshThroughDetails(app, modern, id, replay, false, true);
                        Assert.Equal(stamp, File.GetLastWriteTimeUtc(json));
                        probes++;
                    }
                    RefreshThroughDetails(app, modern, id, replay, phase == "same", false);
                    probes++;
                    if (phase == "same") Assert.Equal(stamp, File.GetLastWriteTimeUtc(json));
                }
                var item = app.Queue.Find(id)!;
                if (phase == "B") await app.VODExecutor.RetryCommentExportAsync(item, token, app.Queue);
                var history = Assert.Single(app.History.Snapshot());
                var archive = Assert.Single(await app.Archives.SearchAsync("default", "", 20, token));
                Assert.Equal(id, archive.JobId);
                Assert.Equal(completed, history.CompletedAt);
                Assert.Equal(movie, history.FinalPath);
                Assert.Equal(movie, item.FinalFile);
                Assert.Equal(media, Hash(movie));
                Assert.Equal(status, item.StatusMessageKey);
                Assert.Equal(warning, item.HasPostProcessingWarnings);
                Assert.Equal(initial + probes, replay.Calls.Length);
                Assert.Equal(Enumerable.Repeat("analyze", probes), Processes().Skip(started.Length));
                Assert.All(replay.Calls.Skip(initial), line => Assert.Equal("comments 1 youtube:comment_sort=top;max_comments=25,25,25,2,2", line));
                Assert.Equal(hits, requests.Count);
                Assert.Single(api.Calls);
                Assert.Equal(warning ? 0 : 1, operations.Count(p => p == DownloadRecoveryPoint.IntervalEncodingStarted));
                Assert.Single(operations, p => p == DownloadRecoveryPoint.ArchiveSaved);
                var digest = Hash(json);
                hashes.Add(digest);
                var file = item.Artifacts!.Value.Single(e => e.Kind == DownloadArtifactKind.Metadata);
                Assert.Equal(json, file.Path);
                Assert.Equal(digest, file.Sha256);
                Assert.Contains(file, history.Artifacts!.Value);
                var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
                Assert.Contains(digest, File.ReadAllText(journal));
                Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(movie)!).Length);
                var preview = await YtDlpExpertService.OpenVideoMetadataAsync(json, token);
                Assert.Equal(ExpertVideoSchema.Mtd, preview.Schema);
                if (phase != "A")
                {
                    var expected = phase is "C" or "same" ? "C" : "B";
                    Assert.Equal("Discussion " + expected, preview.Fields.Title);
                    Assert.Contains("Top " + expected, File.ReadAllText(json));
                }
                snapshots.Add(new { phase, media, digest, journal = Hash(journal), completed, status,
                    initialProcesses = started, metadataProcesses = Processes().Length - started.Length,
                    mediaRequests = requests.Count, refreshRequests = requests.Count - hits, probes, api = api.Calls.Count,
                    encodes = operations.Count(p => p == DownloadRecoveryPoint.IntervalEncodingStarted),
                    archive = operations.Count(p => p == DownloadRecoveryPoint.ArchiveSaved) });
                File.WriteAllText(Path.Combine(home, "refresh.json"), JsonSerializer.Serialize(snapshots));
            }
            finally { DownloadRecoveryCheckpoint.Observer = null; await app.ShutdownAsync(); }
        }
        Assert.Equal(3, hashes.Distinct().Count());
        Assert.Equal(hashes[1], hashes[2]);
        Assert.Equal(hashes[1], hashes[3]);
        Assert.Equal(hashes[4], hashes[5]);
    }

    private static void RefreshThroughDetails(AppServices app, bool modern, Guid id, Stage3OReplay replay, bool same, bool cancel)
    {
        using var host = ModernFormsTestHost.Create();
        var view = OpenLocalDownloads(app, modern, host);
        Ui(host, () => view.RevealQueueItem(id));
        var before = replay.Calls.Length;
        var entry = modern ? "InspectorRefreshJson" : $"QueueSecondaryAction-{id:N}";
        Assert.True(Find<Button>(view, entry).Visible);
        Click(host, view, entry);
        Pump(host, () => host.Windows.Any(w => !w.IsClosed && w.FormRoot is JsonRefreshForm));
        var modal = host.Windows.Single(w => !w.IsClosed && w.FormRoot is JsonRefreshForm);
        var root = Root(Assert.IsType<JsonRefreshForm>(modal.FormRoot));
        Assert.Equal(before, replay.Calls.Length);
        var feedback = Find<Label>(root, "RefreshResult");
        var action = Find<Button>(root, "RefreshAction");
        Click(host, root, "RefreshAction");
        WaitForTool(host, () => feedback.Text != app.Localization["Refresh.Checking"]);
        Assert.Equal(before + 1, replay.Calls.Length);
        if (same) Assert.Equal(app.Localization["Refresh.Same"], feedback.Text);
        else
        {
            Assert.True(action.Enabled, feedback.Text);
            Assert.Contains("comments", feedback.Text);
            Assert.Contains("title", feedback.Text);
            if (!cancel)
            {
                Click(host, root, "RefreshAction");
                WaitForTool(host, () => feedback.Text != app.Localization["Refresh.Checking"]);
                Assert.Equal(app.Localization["Refresh.Done"], feedback.Text);
            }
        }
        Click(host, root, "RefreshCancel");
        Pump(host, () => modal.IsClosed);
        Assert.Equal(before + 1, replay.Calls.Length);
        host.Dispatcher.ThrowUnhandledExceptions();
    }
}
