using System.Collections.Concurrent;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;

namespace ModernTubeDownloader.Tests;

internal sealed class CommentReplayTheoryAttribute : TheoryAttribute
{
    public CommentReplayTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3O_PAGES") is null)
            Skip = "Generate local request fixtures with Qualify-YtDlpComments.py.";
    }
}

// Only the test assembly can supply these synthetic pages. The runner still acquires the reviewed executable.
internal sealed class Stage3OReplay(string home, bool prefixFixture = false) : IProcessRunner
{
    private readonly AsyncProcessRunner processes = new(new NullAppLogger());
    private string? attempt;
    internal bool BlockJsonWrite { get; set; }
    internal void RestoreWrites()
    {
        Directory.Delete(Path.Combine(attempt!, "public-metadata.json"), recursive: false);
        BlockJsonWrite = false;
    }
    internal static string[] Sources => [Url, Url[..^1] + "2", Url[..^1] + "3"];
    // Concurrent reviews share a trace. Only serialize the file I/O, never extraction.
    private readonly Lock traceLock = new();
    internal string[] Calls
    {
        get { lock (traceLock) return File.Exists(Trace) ? File.ReadAllLines(Trace) : []; }
    }

    private void Append(string path, IEnumerable<string> lines)
    {
        lock (traceLock) File.AppendAllLines(path, lines);
    }

    private string Trace => Path.Combine(home, "operations.txt");
    private string Pages => Path.Combine(home, "pages");
    internal static bool Exists(string home) => File.Exists(Path.Combine(home, "replay-origin.txt"));

    internal void Prepare(string origin)
    {
        Directory.CreateDirectory(Pages);
        foreach (var path in Directory.GetFiles(Environment.GetEnvironmentVariable("MTD_STAGE3O_PAGES")!, "*.dump"))
        {
            var name = Path.GetFileName(path);
            var contents = File.ReadAllText(path).Replace("https://example.invalid/video.mp4", origin + "/p021.mp4");
            if (prefixFixture)
            {
                // Both reviewed builds key the synthetic player response by the request body.
                name = name.Replace(Id, Stage3Q1Tests.Target)
                    .Replace("b5c60991fabd96b9bf1d90306a995415", "ce139c3862ca7f46463108ae6f86dd8b")
                    .Replace("c87084311b4839b6e4caa6742c1d6f4d", "91fb58cc7712eeaa641b201262e08d59");
                contents = contents.Replace(Id, Stage3Q1Tests.Target);
            }
            File.WriteAllText(Path.Combine(Pages, name), contents);
        }
        File.WriteAllText(Path.Combine(home, "replay-origin.txt"), origin);
    }

    internal AppServices Open(AppPaths paths, HttpClient? client = null) =>
        AppServices.CreateCore(paths, client, null, null, null, true, AppBranding.Version, ytDlpInvocations: this);

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
    {
        var args = request.Arguments.ToList();
        Assert.DoesNotContain(args, x => x.StartsWith("--sponsorblock-", StringComparison.Ordinal));
        if (File.Exists(Path.Combine(home, "sponsor-test")))
            Append(Path.Combine(home, "invocations.txt"), [args.Contains("--no-simulate") ? "download" : "analyze"]);
        var comments = args.Contains("--write-comments");
        if (!comments) Assert.DoesNotContain("--extractor-args", args);
        if (args.Contains("--flat-playlist") && !Sources.Contains(args[^1]))
        {
            Assert.False(comments);
            var search = args[^1].StartsWith("ytsearch", StringComparison.Ordinal);
            return new(0, [JsonSerializer.Serialize(new
            {
                _type = "playlist", id = "controlled", title = "Discovery",
                extractor_key = search ? "YoutubeSearch" : "YoutubeTab",
                entries = Sources.Select(url => new { id = url[^11..], title = "Row", ie_key = "Youtube", url })
            })], [], TimeSpan.Zero);
        }
        var source = args[^1];
        if (!request.StandardInputBytes.IsEmpty)
        {
            Assert.Equal(new[] { "--use-extractors", "-all,end", "--load-info-json", "-" }, args.TakeLast(4));
            using var doc = JsonDocument.Parse(request.StandardInputBytes);
            source = doc.RootElement.GetProperty("webpage_url").GetString()!;
            Assert.DoesNotContain("http_chunk_size", doc.RootElement.GetRawText());
        }
        if (prefixFixture) Assert.Equal(Url.Replace(Id, Stage3Q1Tests.Target), source);
        else Assert.Contains(source, Sources);
        if (comments)
        {
            Assert.Equal(LocalVideoComments.CaptureLimit, request.CaptureCharactersPerStream);
            Assert.True(request.StopOnCaptureLimit);
            Assert.Single(args, x => x == "--extractor-args");
            Assert.DoesNotContain(args, x => x.Contains("cookie") || x == "--js-runtimes");
            Append(Trace, ["comments " + source[^1] + " " + args[args.IndexOf("--extractor-args") + 1]]);
            if (BlockJsonWrite) Directory.CreateDirectory(Path.Combine(attempt!, "public-metadata.json"));
        }
        else if (args.Contains("--no-simulate"))
        {
            Append(Trace, ["media " + source[^1]]);
            attempt = Path.GetDirectoryName(args[args.IndexOf("-P") + 1]);
        }
        var origin = File.ReadAllText(Path.Combine(home, "replay-origin.txt"));
        Assert.Equal("127.0.0.1", new Uri(origin).Host);
        args.InsertRange(0, ["--load-pages", "--proxy", origin]);
        var result = await processes.RunAsync(request with { WorkingDirectory = Pages, Arguments = args }, cancellationToken);
        if (!result.IsSuccess || result.StandardErrorText.Contains("Unable to load request"))
            Append(Path.Combine(home, "fixture-errors.txt"), result.StandardError);
        Assert.DoesNotContain("Unable to load request", result.StandardErrorText);
        Assert.True(result.IsSuccess, result.StandardErrorText);
        return result;
    }

    internal static YtDlpMediaIntent Plan(YtDlpCommentOptions? choice) =>
        new(YtDlpFormatMode.Native, "b", Output: new(Template: "%(id)s.%(ext)s", Metadata: true)
            { Comments = choice is not null, CommentOptions = choice },
            Workflow: new(Archive: new("fixture", DownloadArchiveMode.SkipExisting)));

    internal static void VerifyFile(string path, bool top)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var section = doc.RootElement.GetProperty("comments");
        Assert.Equal(25, section.GetProperty("count").GetInt32());
        var rows = section.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(25, rows.Length);
        Assert.Equal(top ? "TOP" : "NEW", rows[0].GetProperty("text").GetString());
        var replies = rows.Select((row, i) => (row, i)).Where(x => x.row.TryGetProperty("replyTo", out _))
            .Select(x => (x.i + 1, x.row.GetProperty("replyTo").GetInt32())).ToArray();
        Assert.Equal(top ? [(2, 1), (3, 1), (5, 4), (6, 4)] : Array.Empty<(int, int)>(), replies);
        Assert.All(rows, row => Assert.All(row.EnumerateObject(), field =>
            Assert.Contains(field.Name, new[] { "text", "replyTo", "timestamp" })));
    }
}

[Trait("Fixture", "Stage3OReplay")]
public sealed class Stage3OReplayTests
{
    [CommentReplayTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublicationAndRecoveryUseTheAdmittedOrder(bool cut)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "comments-" + cut);
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var replay = new Stage3OReplay(home) { BlockJsonWrite = !cut };
        replay.Prepare(server.Urls.Single());
        Guid id;
        using (var app = replay.Open(paths))
        {
            try
            {
                await app.Tools.Initialization.WaitAsync(token);
                var preset = await app.DownloadPresets.SaveAsync(null, "Discussion", new(Media: Stage3OReplay.Plan(Top)), token);
                var effective = DownloadPresetLibrary.Resolve(app.Settings.Current, preset, MediaTimeRange.Full);
                var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto, preset: effective);
                id = job.Id;
                app.Queue.Add(job);
                var duplicate = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto, preset: effective);
                Assert.Equal(0, app.Queue.AddRangeSkippingDuplicates([duplicate]).Added);
                await app.DownloadPresets.SaveAsync(preset.Id, preset.Name, new(Media: Stage3OReplay.Plan(New)), token);
                Assert.Empty(replay.Calls);
                await app.Queue.SaveAsync(token);
                if (cut)
                {
                    app.Settings.Current.QueuePaused = false;
                    await app.Settings.SaveAsync(token);
                }
            }
            finally { await app.ShutdownAsync(); }
        }

        var json = Path.Combine(home, "output", Id + ".json");
        if (cut)
        {
            await WriteChildRequestAsync(home, id, DownloadRecoveryPoint.MetadataSidecarRenamed, token);
            await RunChildAsync(home, id, "cut", token, DownloadRecoveryPoint.MetadataSidecarRenamed);
            Stage3OReplay.VerifyFile(json, true);
            var before = File.ReadAllBytes(json);
            var count = requests.Count;
            var first = await ChildObserveAsync(home, id, "retry", token);
            var again = await ChildObserveAsync(home, id, "again", token);
            Assert.NotEqual(first.Pid, again.Pid);
            Assert.Equal(first.Final, again.Final);
            foreach (var observation in new[] { first, again })
            {
                Assert.Equal(DownloadStatus.Completed, observation.After);
                Assert.Equal(id, Assert.Single(observation.History).QueueItemId);
                Assert.Equal(id, Assert.Single(observation.Archive).JobId);
            }
            Assert.Equal(count, requests.Count);
            Assert.Equal(before, File.ReadAllBytes(json));
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(json)!).Length);
        }
        else
        {
            using (var app = replay.Open(paths))
            {
                try
                {
                    await RunAsync(app, [id], token);
                    var job = app.Queue.Find(id)!;
                    Assert.Equal("Comments.ExportFailed", job.StatusMessageKey);
                    Assert.True(File.Exists(job.FinalFile));
                    Assert.False(File.Exists(json));
                    Assert.Single(app.History.Snapshot());
                }
                finally { await app.ShutdownAsync(); }
            }
            replay.RestoreWrites();
            var count = requests.Count;
            using var reopened = replay.Open(paths);
            try
            {
                var job = reopened.Queue.Find(id)!;
                Assert.Equal(Top, YtDlpJobOptions.Read(job, reopened.Settings.Current.LegacyArguments)!.Media!.Output!.CommentOptions);
                Assert.Equal(New, Assert.Single(await reopened.DownloadPresets.ReadAsync(token)).Options.Media!.Output!.CommentOptions);
                File.WriteAllText(json, "foreign");
                await Assert.ThrowsAsync<IOException>(() => reopened.VODExecutor.RetryCommentExportAsync(job, token));
                Assert.Equal("foreign", File.ReadAllText(json));
                File.Move(json, Path.Combine(home, "foreign.txt"));
                var results = await reopened.VODExecutor.RetryCommentExportAsync(job, token);
                Assert.Equal(results, await reopened.VODExecutor.RetryCommentExportAsync(job, token));
                Stage3OReplay.VerifyFile(json, true);
                Assert.Single(reopened.History.Snapshot());
                Assert.Equal(id, Assert.Single(await reopened.Archives.SearchAsync("fixture", "", 20, token)).JobId);
                Assert.Equal(count, requests.Count);
                var hit = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                    media: Stage3OReplay.Plan(New), hasExplicitMedia: true);
                reopened.Queue.Add(hit);
                await RunAsync(reopened, [hit.Id], token, DownloadStatus.Cancelled);
                Assert.Equal("Archive.Existing", reopened.Queue.Find(hit.Id)!.StatusMessageKey);
            }
            finally { await reopened.ShutdownAsync(); }
        }
        Assert.NotEmpty(requests);
        Assert.Single(replay.Calls, line => line == "media 1");
        Assert.Equal(Enumerable.Repeat("comments 1 youtube:comment_sort=top;max_comments=25,25,25,2,2", cut ? 1 : 2),
            replay.Calls.Where(line => line.StartsWith("comments")));
    }

    internal static async Task RunAsync(AppServices app, Guid[] jobs, CancellationToken token, DownloadStatus expected = DownloadStatus.Completed)
    {
        await app.Tools.Initialization.WaitAsync(token);
        app.Queue.SetPaused(false);
        await app.StartWorkAsync();
        foreach (var id in jobs)
        {
            while (app.Queue.Find(id) is { } job && job.Status != expected)
            {
                Assert.True(job.Status is not (DownloadStatus.Cancelled or DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Partial),
                    $"{job.Status} {job.FailureMessageKey} {job.FailureTechnicalSummary}");
                await Task.Delay(50, token);
            }
            Assert.Equal(expected, app.Queue.Find(id)!.Status);
        }
    }
}
