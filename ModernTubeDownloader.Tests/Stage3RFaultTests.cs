using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3RTests;
using RefreshService = ModernTubeDownloader.Services.DownloadArtifactPublisher.JsonRefresh;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3RFaultTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    private sealed class Space : IQueueStorageProbe
    {
        internal bool Full;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string directory) => Full ? 0 : long.MaxValue;
    }

    private sealed class Probe(Stage3OReplay replay) : IProcessRunner
    {
        internal string? Fault;
        internal readonly TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ConcurrentQueue<string> Reads = new();
        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            var args = request.Arguments;
            if (args.Contains("--write-comments") || args.Contains("--no-write-comments") && args.Contains("--skip-download") &&
                args.Contains("--dump-single-json") && args.Contains("--no-js-runtimes"))
            {
                Assert.Contains("--skip-download", args);
                Assert.DoesNotContain("--no-simulate", args);
                Reads.Enqueue(args.Contains("--write-comments") ? "comments" : "metadata");
                if (Fault == "wait")
                {
                    Waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                }
                if (Fault == "network") return new(1, [], [], TimeSpan.Zero);
                if (Fault == "invalid") return new(0, ["{"], [], TimeSpan.Zero);
                if (Fault == "identity") return new(0, ["{}"], [], TimeSpan.Zero);
            }
            return await replay.RunAsync(request, token);
        }
    }

    [CommentReplayTheory, Trait("Fixture", "Stage3RFaults")]
    [InlineData("race")]
    [InlineData("files")]
    [InlineData("organizer")]
    [InlineData("metadata")]
    [InlineData("legacy")]
    public async Task RefuseUnconfirmedChangesAndPreserveLocalEvidence(string scenario)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(140));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(Movie, requests, token);
        var replay = new Stage3OReplay(home);
        replay.Prepare(server.Urls.Single());
        var runner = new Probe(replay);
        var stopped = false;
        var space = new Space();
        var metadata = scenario is "metadata" or "legacy";
        var plan = Stage3OReplay.Plan(metadata ? null : New);
        if (metadata) plan = plan with { Workflow = null };
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version,
            storageProbe: space, ytDlpInvocations: runner);
        try
        {
            var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
                media: plan, hasExplicitMedia: true, localDownloads: scenario != "legacy");
            app.Queue.Add(job);
            await Stage3OReplayTests.RunAsync(app, [job.Id], token);
            job = app.Queue.Find(job.Id)!;
            var video = job.FinalFile!;
            var json = Path.ChangeExtension(video, ".json");
            var bytes = File.ReadAllBytes(video);
            var prior = File.ReadAllBytes(json);
            var hits = requests.Count;
            var completed = Assert.Single(app.History.Snapshot()).CompletedAt;
            var refresh = app.RefreshJson;
            ChangePages(home, "B");
            runner.Reads.Clear();
            Task<RefreshService.Review> Preview() => refresh.PreviewAsync(job.Id, token);
            async Task Refused(Func<Task> call)
            {
                var error = await Record.ExceptionAsync(call);
                Assert.True(error is not null && RefreshService.IsRecoverable(error), error?.ToString() ?? "unexpected success");
            }
            if (scenario == "legacy")
            {
                await app.Queue.SaveAsync(token);
                Assert.DoesNotContain("localJsonSource", File.ReadAllText(paths.QueueFile));
                var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
                var saved = File.ReadAllText(journal);
                Assert.DoesNotContain("refreshSource", saved);
                await app.ShutdownAsync();
                stopped = true;
                using var reopened = replay.Open(paths);
                try
                {
                    await reopened.RefreshRecovery;
                    var previous = Assert.Single(reopened.Queue.Snapshot());
                    var old = await new DownloadArtifactPublisher(paths, null).ResumeAsync(previous, token);
                    Assert.Equal(previous.Artifacts!.Value.ToArray(), old);
                    var error = await Assert.ThrowsAsync<InvalidDataException>(() => reopened.RefreshJson.PreviewAsync(job.Id, token));
                    Assert.Equal("Refresh.Legacy", error.Message);
                    Assert.Empty(await reopened.Archives.SearchAsync("fixture", "", 20, token));
                    Assert.Equal(saved, File.ReadAllText(journal));
                    Assert.Equal(prior, File.ReadAllBytes(json));
                    Assert.Equal(completed, Assert.Single(reopened.History.Snapshot()).CompletedAt);
                    Assert.Equal(bytes, File.ReadAllBytes(video));
                    Assert.Equal(hits, requests.Count);
                }
                finally { await reopened.ShutdownAsync(); }
                return;
            }
            if (scenario == "metadata")
            {
                var old = job.LocalJsonSource;
                job.LocalJsonSource = false;
                Assert.Equal("Refresh.Legacy", (await Assert.ThrowsAsync<InvalidDataException>(Preview)).Message);
                job.LocalJsonSource = old;
                Assert.Empty(runner.Reads);
                var journal = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications"), "*.json"));
                var original = File.ReadAllText(journal);
                var edited = System.Text.Json.Nodes.JsonNode.Parse(original)!;
                edited["revision"] = Guid.NewGuid();
                File.WriteAllText(journal, edited.ToJsonString());
                await Refused(Preview);
                Assert.Empty(runner.Reads);
                File.WriteAllText(journal, original);
                var review = await Preview();
                Assert.Null(review.NewCount);
                Assert.DoesNotContain("comments", review.Json);
                Assert.Equal(["metadata"], runner.Reads);
                ChangePages(home, "C");
                await refresh.CommitAsync(review, token);
                Assert.Equal(review.Json, File.ReadAllText(json));
                Assert.Equal(["metadata"], runner.Reads);
                Assert.Contains("Discussion B", File.ReadAllText(json));
                Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
            }
            else if (scenario == "files")
            {
                foreach (var fault in new[] { "network", "identity", "invalid" })
                {
                    runner.Fault = fault;
                    await Refused(Preview);
                }
                runner.Fault = "wait";
                using (var abort = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    var pending = refresh.PreviewAsync(job.Id, abort.Token);
                    await runner.Waiting.Task.WaitAsync(token);
                    abort.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                }
                runner.Fault = null;
                var review = await Preview();
                using (File.Open(json, FileMode.Open, FileAccess.Read, FileShare.None))
                    await Refused(() => refresh.CommitAsync(review, token));
                var alias = Path.Combine(home, "other.json");
                Assert.True(CreateHardLinkW(alias, json, IntPtr.Zero));
                await Refused(() => refresh.CommitAsync(review, token));
                Assert.Equal(prior, File.ReadAllBytes(alias));
                File.Delete(alias);
                var output = Path.GetDirectoryName(video)!;
                var moved = Path.Combine(home, "outside");
                Directory.Move(output, moved);
                var process = new System.Diagnostics.ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true,
                    ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "New-Item -ItemType Junction -Path $env:MTD_LINK -Target $env:MTD_TARGET | Out-Null" } };
                process.Environment["MTD_LINK"] = output;
                process.Environment["MTD_TARGET"] = moved;
                using (var child = System.Diagnostics.Process.Start(process)!)
                {
                    await child.WaitForExitAsync(token);
                    Assert.Equal(0, child.ExitCode);
                }
                Assert.True(File.GetAttributes(output).HasFlag(FileAttributes.ReparsePoint));
                await Refused(() => refresh.CommitAsync(review, token));
                Assert.Equal(prior, File.ReadAllBytes(json));
                Directory.Delete(output, false);
                Directory.Move(moved, output);
                space.Full = true;
                await Refused(() => refresh.CommitAsync(review, token));
                Assert.True(app.Queue.Storage.State.IsBlocked);
                Assert.Equal(prior, File.ReadAllBytes(json));
                space.Full = false;
            }
            else if (scenario == "race")
            {
                var review = await Preview();
                var foreign = Enumerable.Repeat((byte)77, prior.Length).ToArray();
                var savedVideo = Path.Combine(home, "saved.mp4");
                File.Move(video, savedVideo);
                File.WriteAllBytes(video, bytes);
                await Refused(() => refresh.CommitAsync(review, token));
                File.Move(video, Path.Combine(home, "foreign.mp4"));
                File.Move(savedVideo, video);
                var original = Path.Combine(home, "saved.json");
                File.Move(json, original);
                File.WriteAllBytes(json, prior);
                await Refused(() => refresh.CommitAsync(review, token)); // identical bytes, different identity
                File.WriteAllBytes(json, foreign);
                await Refused(() => refresh.CommitAsync(review, token));
                Assert.Equal(foreign, File.ReadAllBytes(json));
                File.Move(json, Path.Combine(home, "first-foreign.json"));
                File.Move(original, json);
                File.WriteAllBytes(json, foreign);
                await Refused(() => refresh.CommitAsync(review, token)); // original identity, changed bytes
                File.WriteAllBytes(json, prior);
                DownloadRecoveryCheckpoint.Observer = point =>
                {
                    if (point == DownloadRecoveryPoint.JsonRefreshSecured)
                    {
                        using var other = new FileStream(json, FileMode.CreateNew, FileAccess.Write);
                        other.Write(foreign);
                    }
                };
                await Refused(() => refresh.CommitAsync(review, token));
                DownloadRecoveryCheckpoint.Observer = null;
                await Refused(() => refresh.RecoverAsync(job.Id, token));
                Assert.Equal(foreign, File.ReadAllBytes(json));
                var directory = Path.GetDirectoryName(json)!;
                Assert.Equal(prior, File.ReadAllBytes(Assert.Single(Directory.GetFiles(directory, ".mtd-*.old"))));
                Assert.Equal(review.Json, File.ReadAllText(Assert.Single(Directory.GetFiles(directory, ".mtd-*.new"))));
                Assert.Equal("Refresh.Pending", (await Assert.ThrowsAsync<InvalidDataException>(Preview)).Message);
                File.Move(json, Path.Combine(home, "second-foreign.json"));
                await refresh.RecoverAsync(job.Id, token);
                Assert.Equal(review.Json, File.ReadAllText(json));
                Assert.Equal(2, Directory.GetFiles(directory).Length);
            }
            else
            {
                var previews = await Task.WhenAll(Preview(), Preview());
                await refresh.CommitAsync(previews[0], token);
                await Refused(() => refresh.CommitAsync(previews[1], token));
                Stage3OReplay.VerifyFile(json, false);
                ChangePages(home, "C");
                var stale = await Preview();
                var destination = Directory.CreateDirectory(Path.Combine(home, "organized")).FullName;
                var list = new OrganizerSourceList("fixture", destination, Entries: [new() { Url = Url }]);
                var move = await app.Organizer.BuildPlanAsync([list], Path.GetDirectoryName(video)!, true, token: token);
                var match = Assert.Single(move.Matches);
                Assert.Equal(OrganizerMatchStatus.Found, match.Status);
                var journal = await app.Organizer.MoveSelectedAsync(move, [match.Id], token);
                Assert.Equal(OrganizerJournalState.Completed, journal.State);
                Assert.False(File.Exists(json));
                await Refused(() => refresh.CommitAsync(stale, token));
                Assert.Equal(OrganizerJournalState.Undone, (await app.Organizer.UndoAsync(journal.Id, token)).State);
                await Refused(() => refresh.CommitAsync(stale, token));
                var valid = await Preview();
                await refresh.CommitAsync(valid, token);
                Assert.Equal(valid.Json, File.ReadAllText(json));
            }
            Assert.Equal(hits, requests.Count);
            Assert.Equal(bytes, File.ReadAllBytes(video));
            Assert.Equal(completed, Assert.Single(app.History.Snapshot()).CompletedAt);
        }
        finally { DownloadRecoveryCheckpoint.Observer = null; if (!stopped) await app.ShutdownAsync(); }
    }

    [Theory, Trait("Fixture", "Stage3RPolicy")]
    [InlineData("--no-force-overwrites")]
    [InlineData("--no-force-overw")]
    [InlineData("--force-overwrites")]
    [InlineData("--force-overw")]
    [InlineData("--yes-overwrites")]
    [InlineData("--yes-overw")]
    public void CustomArgumentsCannotOverrideProtection(string option)
    {
        Assert.Throws<CustomArgumentException>(() =>
            CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("--no-overwrites " + option));
    }

    [Fact, Trait("Fixture", "Stage3RPolicy")]
    public void EmptyDiscussionRequiresPositiveEvidence()
    {
        var request = new LocalCommentRequest(Url, Id, Top);
        var original = new PublicVideoMetadata(Id, "A", null, null, null, 20, null, null, Url);
        string Reply(int total, string provider = "Youtube", string id = Id) => JsonSerializer.Serialize(new
            { id, extractor_key = provider, availability = "public", webpage_url = Url, title = "B", duration = 24,
                comments = Array.Empty<string>(), comment_count = total });
        Assert.Throws<InvalidDataException>(() => RefreshService.Project(Reply(2), request, original));
        Assert.Throws<InvalidDataException>(() => RefreshService.Project(Reply(0, "Generic"), request, original));
        Assert.Throws<InvalidDataException>(() => RefreshService.Project(Reply(0, id: Id.ToUpperInvariant()), request, original));
        foreach (var rows in new object[] { new[] { new { id = "a", text = "x", parent = "missing" } },
            new[] { new { id = "a", text = "x" }, new { id = "a", text = "y" } }, new[] { new { id = "a" } } })
        {
            var broken = System.Text.Json.Nodes.JsonNode.Parse(Reply(((Array)rows).Length))!;
            broken["comments"] = JsonSerializer.SerializeToNode(rows);
            Assert.Throws<InvalidDataException>(() => RefreshService.Project(broken.ToJsonString(), request, original));
        }
        var empty = RefreshService.Project(Reply(0), request, original);
        Assert.Equal("complete", empty.Comments?.Status);
        Assert.Equal(0, empty.Comments?.Count);
        Assert.Equal(20, empty.Duration);
    }
}
