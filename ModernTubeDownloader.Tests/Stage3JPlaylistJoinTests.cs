using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3JPlaylistJoinTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Fixture", "Stage3J")]
    public async Task DependencyGateNeverClaimsTheOnlySlotAheadOfItsSource()
    {
        var root = Directory.CreateTempSubdirectory("mtd-3j-gate-");
        try
        {
            var paths = AppPaths.Create(root.FullName); paths.EnsureCreated();
            var queue = new DownloadQueueService(new QueuePersistenceService(paths, new NullAppLogger()), new NullAppLogger());
            var import = Guid.NewGuid();
            var rows = new[] { PartJob(47, import, "https://example.test/"), PartJob(53, import, "https://example.test/") };
            var plan = Plan(root.FullName, import, [Part(rows[1]), Part(rows[0])]);
            var job = await queue.AddPlaylistJoinAsync("Fixture", plan, rows, default);
            Assert.True(queue.Move(job, 0));
            await Assert.ThrowsAsync<PlaylistJoinException>(() => queue.AddPlaylistJoinAsync("Fixture", plan, rows, default));
            Assert.Equal(rows[0].Id, queue.TryTakeNext()!.Id);
            queue.Update(rows[0].Id, item => item.Status = DownloadStatus.Completed);
            queue.ReleaseAdmission(rows[0].Id);
            Assert.Equal(rows[1].Id, queue.TryTakeNext()!.Id);
            Assert.True(queue.CancelWaitingPlaylistJoin(job));
            Assert.Equal(DownloadStatus.Waiting, queue.Find(rows[1].Id)!.Status);
            await queue.SaveAsync();
            var reopened = new DownloadQueueService(new QueuePersistenceService(paths, new NullAppLogger()), new NullAppLogger());
            await reopened.LoadAsync();
            Assert.Equal(new[] { 53, 47 }, reopened.Find(job)!.PlaylistJoin!.Parts.Select(part => part.Position));
            Assert.Equal(DownloadStatus.Cancelled, reopened.Find(job)!.Status);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3J")]
    public async Task OnePartAndDuplicateSourcesAreRejectedBeforeAdmission()
    {
        var import = Guid.NewGuid();
        var one = Part(PartJob(21, import, "https://example.test/"));
        var bad = Plan(Path.GetTempPath(), import, [one]);
        Assert.Equal("Join.Count", Assert.Throws<PlaylistJoinException>(() => PlaylistJoinService.Validate(bad)).Message);
        Assert.Equal("Join.Invalid", Assert.Throws<PlaylistJoinException>(() => PlaylistJoinService.Validate(
            bad with { Parts = [one, one with { Position = 53, JobId = Guid.NewGuid() }] })).Message);
        var rows = Enumerable.Range(1, 53).Select(i => new PlaylistEntry("p" + i, "Fixture " + i,
            "https://example.test/p" + i, i, null, null, null, null, null)).ToArray();
        var selection = new PlaylistSelection(new("fixture", "Fixture", null, "https://example.test/playlist", null, rows));
        selection.Clear();
        foreach (var ordinal in new[] { 20, 46, 52 }) selection.Set(ordinal, true);
        await selection.CheckEntriesAsync([46], (_, _) => Task.FromResult(new PlaylistFormatCheck(PlaylistCheckState.MetadataOnly,
            KnownNoFormats: true)), null, default);
        Assert.Equal(new int?[] { 21, 53 }, selection.CreateQueueItems(QualityPreset.Find("best")).Select(item => item.PlaylistIndex));
        Assert.False(selection.CanAdmit(46));
        var multiVideo = PlaylistMetadata.Parse("""{"_type":"multi_video","entries":[]}""", selection.Playlist.SourceUrl);
        Assert.True(multiVideo.IsMultiVideo);
        Assert.All(new PlaylistSelection(multiVideo with { Entries = rows[..2] }).CreateQueueItems(QualityPreset.Find("best")),
            row => Assert.Null(row.PlaylistImportId));
    }

    [Fact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task RealDownloadsJoinInApprovedOrderAcrossRestartWithoutReusingTheNetwork()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is not { Length: > 0 } evidence) return;
        var home = CreateFixture(evidence, "order");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var token = limit.Token;
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<(string Path, string Method, string Range)>();
        await using var server = await StartServer(media, requests, token);
        var origin = server.Urls.Single();
        var paths = await MakeProfileAsync(home, token);
        var import = Guid.NewGuid();
        var part21 = PartJob(21, import, origin);
        var part47 = PartJob(47, import, origin);
        var part53 = PartJob(53, import, origin);
        part53.ScheduledStart = new(DateTimeOffset.UtcNow.AddMinutes(30), "UTC", 0);
        Guid operation;
        var sw = Stopwatch.StartNew();
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            var existing = await RecordPrimaryAsync(app, part21, media[21], token);
            var plan = Plan(app.Settings.Current.FinalOutputDirectory, import, [Part(part53), existing, Part(part47)]);
            operation = await app.Queue.AddPlaylistJoinAsync("Fixture playlist", plan, [part47, part53], token);
            Assert.True(app.Queue.Move(operation, 0));
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            await WaitAsync(app.Queue, part47.Id, DownloadStatus.Completed, token);
            Assert.Equal(DownloadStatus.Queued, app.Queue.Find(operation)!.Status);
            Assert.Equal(DownloadStatus.Queued, app.Queue.Find(part53.Id)!.Status);
            await app.ShutdownAsync();
        }
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            var persisted = app.Queue.Find(operation)!.PlaylistJoin!;
            Assert.Equal(new[] { 53, 21, 47 }, persisted.Parts.Select(row => row.Position));
            Assert.Equal(part21.Id, persisted.Parts[1].JobId);
            Assert.Equal(DownloadStatus.Completed, app.Queue.Find(part47.Id)!.Status);
            app.Queue.Update(part53.Id, item => item.ScheduledStart = null, persist: true);
            await app.StartWorkAsync();
            await WaitAsync(app.Queue, operation, DownloadStatus.Completed, token);
            Assert.True(app.Queue.Find(part47.Id)!.CompletedAt < app.Queue.Find(part53.Id)!.CompletedAt);
            Assert.Equal(4, app.History.Snapshot().Count);
            Assert.Single(app.History.Snapshot(), row => row.IsPlaylistJoin);
            Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
            var published = app.Queue.Find(operation)!.FinalFile!;
            await CheckBoundariesAsync(home, published, token);
            foreach (var row in app.History.Snapshot().Where(row => !row.IsPlaylistJoin))
                Assert.Equal(Hash(await File.ReadAllBytesAsync(media[row.PlaylistIndex!.Value], token)), Hash(await File.ReadAllBytesAsync(row.FinalPath, token)));
            Assert.DoesNotContain(requests, req => req.Path == "/p021.mp4");
            Assert.Contains(requests, req => req.Path == "/p047.mp4" && req.Method == "GET");
            Assert.Contains(requests, req => req.Path == "/p053.mp4" && req.Method == "GET");
            var count47 = requests.Count(req => req.Path == "/p047.mp4" && req.Method == "GET");
            var count53 = requests.Count(req => req.Path == "/p053.mp4" && req.Method == "GET");
            output.WriteLine($"verified 53,21,47; GET 53/21/47={count53}/0/{count47}; elapsed={sw.ElapsedMilliseconds}ms; outputBytes={new FileInfo(published).Length}");
            await app.ShutdownAsync();
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task MissingAndChangedPartsFailAndAConfirmedMovedPartCanBeRetried()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is not { Length: > 0 } evidence) return;
        var home = CreateFixture(evidence, "missing");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        var import = Guid.NewGuid();
        PlaylistJoinPart[] approved = [
            await RecordPrimaryAsync(app, PartJob(53, import, "https://example.test/"), media[53], token),
            await RecordPrimaryAsync(app, PartJob(21, import, "https://example.test/"), media[21], token),
            await RecordPrimaryAsync(app, PartJob(47, import, "https://example.test/"), media[47], token)
        ];
        var directory = app.Settings.Current.FinalOutputDirectory;
        var plan = Plan(directory, import, [.. approved]);
        var id = await app.Queue.AddPlaylistJoinAsync("Fixture", plan, [], token);
        var old = app.History.Find(approved[2].JobId)!.FinalPath;
        var moved = Path.Combine(home, "Przeniesiony dźwięk '47'.mp4");
        File.Move(old, moved);
        File.WriteAllText(Path.Combine(directory, "joined.mp4"), "foreign file");
        app.Queue.SetPaused(false);
        await app.StartWorkAsync();
        var failed = await WaitAsync(app.Queue, id, DownloadStatus.Failed, token);
        Assert.Equal("Join.Missing", failed.FailureMessageKey);
        Assert.Contains("#47", failed.FailureTechnicalSummary);
        Assert.Equal(3, app.History.Snapshot().Count);
        Assert.False(File.Exists(Path.Combine(directory, "joined (2).mp4")));
        var original = await File.ReadAllBytesAsync(moved, token);
        var changed = original.ToArray();
        changed[^1] ^= 0x01;
        await File.WriteAllBytesAsync(old, changed, token);
        Assert.True(app.Queue.Retry(id));
        failed = await WaitAsync(app.Queue, id, DownloadStatus.Failed, token);
        Assert.Equal("Join.Changed", failed.FailureMessageKey);
        Assert.False(File.Exists(Path.Combine(directory, "joined (2).mp4")));
        await app.History.RelocatePathsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [old] = moved }, token);
        Assert.True(app.Queue.Retry(id));
        var completed = await WaitAsync(app.Queue, id, DownloadStatus.Completed, token);
        Assert.Equal("joined (2).mp4", Path.GetFileName(completed.FinalFile));
        Assert.Equal("foreign file", await File.ReadAllTextAsync(Path.Combine(directory, "joined.mp4"), token));
        Assert.Equal(Hash(original), Hash(await File.ReadAllBytesAsync(moved, token)));
        await app.ShutdownAsync();
    }

    [Theory]
    [InlineData(true, "audio.sample_rate")]
    [InlineData(false, "video.width")]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task DifferentAudioAndVideoParametersAndLowSpacePreventAJoin(bool audio, string field)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is not { Length: > 0 } evidence) return;
        var home = CreateFixture(evidence, "incompatible");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        var import = Guid.NewGuid();
        var a = await CreateMedia(home, 21, "green", 440, "96x64", 48000, token);
        var b = await CreateMedia(home, 47, "red", 330, audio ? "96x64" : "128x72", audio ? 44100 : 48000, token);
        var plan = Plan(app.Settings.Current.FinalOutputDirectory, import,
            [await RecordPrimaryAsync(app, PartJob(21, import, "https://example.test/"), a, token),
             await RecordPrimaryAsync(app, PartJob(47, import, "https://example.test/"), b, token)]);
        var job = new DownloadQueueItem { PlaylistJoin = plan };
        var noSpace = new DownloadQueueService(new QueuePersistenceService(paths, app.Logger), app.Logger,
            storage: new(new NoSpace()));
        var bounded = new PlaylistJoinService(paths, app.Settings, noSpace, app.History, app.Tools, app.Logger);
        await Assert.ThrowsAsync<StorageSpaceException>(() => bounded.ExecuteAsync(job, (_, _) => { }, token));
        var error = await Assert.ThrowsAsync<PlaylistJoinException>(() => app.PlaylistJoin.ExecuteAsync(job, (_, _) => { }, token));
        Assert.Equal("Join.Incompatible", error.Message);
        Assert.Contains(field, error.Details);
        Assert.False(File.Exists(Path.Combine(plan.Directory, plan.FileName)));
        await app.ShutdownAsync();
    }

    [Theory]
    [InlineData("PlaylistJoinStarted", 2)]
    [InlineData("ArtifactRenamed", 1)]
    [Trait("Fixture", "Stage3JProcess")]
    public async Task ChildProcessRestartKeepsOneResultAndOnlyRepeatsAnUnfinishedJoin(string cutName, int expectedFfmpegCalls)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is not { Length: > 0 } evidence) return;
        var home = CreateFixture(evidence, cutName);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(media, requests, token);
        var cut = Enum.Parse<DownloadRecoveryPoint>(cutName);
        Guid operation;
        string destination;
        var archiveIdentity = new DownloadArchiveIdentity("youtube", "mtd3j000021");
        DownloadArchiveEntry archiveBefore;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            var import = Guid.NewGuid();
            destination = app.Settings.Current.FinalOutputDirectory;
            var approved = new List<PlaylistJoinPart>();
            foreach (var position in new[] { 53, 21, 47 })
                approved.Add(await RecordPrimaryAsync(app, PartJob(position, import, server.Urls.Single()), media[position], token));
            await app.Archives.RecordAsync(new("fixture", archiveIdentity, approved[1].JobId), token);
            archiveBefore = Assert.Single(await app.Archives.SearchAsync("fixture", "", 20, token));
            operation = await app.Queue.AddPlaylistJoinAsync("Crash fixture", Plan(destination, import, [.. approved]), [], token);
            app.Queue.SetPaused(false);
            await app.Queue.SaveAsync(token);
            await app.Settings.SaveAsync(token);
            await app.ShutdownAsync();
        }
        await WriteChildRequestAsync(home, operation, cut, token);
        await RunChildAsync(home, operation, "cut", token, cut);
        var joined = Path.Combine(destination, "joined.mp4");
        Assert.Equal(cut == DownloadRecoveryPoint.ArtifactRenamed, File.Exists(joined));
        var publishedDigest = File.Exists(joined) ? Hash(await File.ReadAllBytesAsync(joined, token)) : null;
        var workspaceBytes = Directory.EnumerateFiles(Path.Combine(home, "work", "playlist-joins"), "*", SearchOption.AllDirectories)
            .Sum(file => new FileInfo(file).Length);
        var before = await ChildObserveAsync(home, operation, "observe", token);
        Assert.Equal(DownloadStatus.Interrupted, before.After);
        var retry = await ChildObserveAsync(home, operation, "retry", token);
        var again = await ChildObserveAsync(home, operation, "again", token);
        Assert.True(retry.After == DownloadStatus.Completed, retry.Error);
        Assert.Equal(retry.Final, again.Final);
        Assert.Equal(DownloadStatus.Completed, again.After);
        Assert.Equal(4, again.History.Length);
        Assert.Single(again.History, row => row.IsPlaylistJoin);
        Assert.Equal(archiveBefore, Assert.Single(again.Archive));
        Assert.Equal(archiveBefore, Assert.Single(retry.Archive));
        Assert.Empty(requests);
        Assert.Equal(4, Directory.GetFiles(destination, "*.mp4").Length);
        var result = Assert.Single(again.History, row => row.IsPlaylistJoin);
        var digest = Hash(await File.ReadAllBytesAsync(joined, token));
        Assert.Equal(result.FileSha256, digest);
        if (publishedDigest is not null) Assert.Equal(publishedDigest, digest);
        foreach (var row in again.History.Where(row => !row.IsPlaylistJoin))
            Assert.Equal(Hash(await File.ReadAllBytesAsync(media[row.PlaylistIndex!.Value], token)), Hash(await File.ReadAllBytesAsync(row.FinalPath, token)));
        var count = File.ReadAllLines(Path.Combine(home, "join-starts.txt")).Length;
        Assert.Equal(expectedFfmpegCalls, count);
        output.WriteLine($"{cutName}: FFmpeg joins={count}, media requests={requests.Count}, history={again.History.Length}, archive={again.Archive.Length}, workspace bytes={workspaceBytes}, result SHA256={digest}");
    }

    [Fact]
    [Trait("Fixture", "Stage3JProcess")]
    public async Task InterruptedPublicJsonWithACommentAndReplyRecoversExactBytes()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is not { Length: > 0 } evidence) return;
        var home = CreateFixture(evidence, "positive-comments");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var movie = await CreateMedia(home, 21, "green", 440, "96x64", 48000, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(new() { [21] = movie }, requests, token);
        var settings = new SettingsService(paths, new NullAppLogger()); await settings.LoadAsync(token);
        settings.Current.QueuePaused = false; await settings.SaveAsync(token);
        var item = new DownloadQueueItem
        {
            Title = "Comments fixture", VideoId = "mtd3i000001", SourceUrl = server.Urls.Single().TrimEnd('/') + "/p021.mp4",
            OutputDirectory = settings.Current.FinalOutputDirectory, Status = DownloadStatus.Finalizing,
            MediaIntent = new(Output: new(Metadata: true) { Comments = true })
        };
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, settings.Current.LegacyArguments);
        await new QueuePersistenceService(paths, new NullAppLogger()).SaveAsync([item], token);
        await WriteChildRequestAsync(home, item.Id, DownloadRecoveryPoint.MetadataSidecarRenamed, token);
        await RunChildAsync(home, item.Id, "cut", token, DownloadRecoveryPoint.MetadataSidecarRenamed, positiveComments: true);
        var json = Path.Combine(item.OutputDirectory, "commented.json");
        var prepared = Encoding.UTF8.GetBytes(DownloadOutputArtifacts.PublicJson(item, null,
            LocalVideoComments.Parse(Stage3FProcessHost.SyntheticCommentResponse, item.VideoId)));
        Assert.Equal(Hash(prepared), Hash(await File.ReadAllBytesAsync(json, token)));
        Assert.False(File.Exists(Path.Combine(item.OutputDirectory, "commented.mp4")));
        var first = await ChildObserveAsync(home, item.Id, "retry", token);
        var again = await ChildObserveAsync(home, item.Id, "again", token);
        Assert.Equal(DownloadStatus.Completed, again.After);
        Assert.Equal(first.Final, again.Final);
        Assert.Single(again.History);
        Assert.Single(again.Archive);
        Assert.Empty(requests);
        var actual = await File.ReadAllBytesAsync(json, token);
        Assert.Equal(prepared, actual);
        Assert.DoesNotContain("PRIVATE_TEST_AUTHOR", Encoding.UTF8.GetString(actual));
        using var doc = JsonDocument.Parse(actual);
        var comments = doc.RootElement.GetProperty("comments");
        Assert.Equal(2, comments.GetProperty("count").GetInt32());
        Assert.Equal("Komentarz 😀", comments.GetProperty("entries")[0].GetProperty("text").GetString());
        Assert.Equal(1, comments.GetProperty("entries")[1].GetProperty("replyTo").GetInt32());
        output.WriteLine($"comment rows=2; replies=1; sha256={Hash(actual)}; media requests={requests.Count}");
    }

    private static Task WriteChildRequestAsync(string home, Guid id, DownloadRecoveryPoint cut, CancellationToken token) =>
        File.WriteAllTextAsync(Path.Combine(home, "fixture.json"), JsonSerializer.Serialize(new Stage3FProcessHost.Request(id, cut)), token);

    private static async Task<Stage3FProcessHost.Observation> ChildObserveAsync(string home, Guid id, string operation, CancellationToken token)
    {
        await RunChildAsync(home, id, operation, token);
        return JsonSerializer.Deserialize<Stage3FProcessHost.Observation>(
            await File.ReadAllTextAsync(Path.Combine(home, operation + ".json"), token))!;
    }

    private static async Task RunChildAsync(string home, Guid id, string operation, CancellationToken token,
        DownloadRecoveryPoint? cut = null, bool positiveComments = false)
    {
        var pipeName = id.ToString("N");
        using var pipe = cut is not null ? new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly) : null;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        var args = positiveComments ? new[] { "--stage3j-comments-child", home, pipeName } :
            new[] { "--stage3f-child", home, operation, pipeName };
        start.ArgumentList.Add(typeof(Stage3FProcessHost).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync(token);
        var trace = process.StandardOutput.ReadToEndAsync(token);
        try
        {
            var exited = process.WaitForExitAsync(token);
            if (pipe is not null)
            {
                var connected = pipe.WaitForConnectionAsync(token);
                Assert.Same(connected, await Task.WhenAny(connected, exited));
                await connected;
                using var reader = new StreamReader(pipe, leaveOpen: true);
                var reached = reader.ReadLineAsync(token).AsTask();
                if (await Task.WhenAny(reached, exited) == exited)
                    throw new InvalidOperationException($"Child exited before {cut}: {await errors}");
                Assert.Equal($"{process.Id}:{cut}", await reached);
                process.Kill();
                await exited;
                Assert.NotEqual(0, process.ExitCode);
            }
            else
            {
                await exited;
                Assert.True(process.ExitCode == 0, await errors);
            }
            await File.WriteAllTextAsync(Path.Combine(home, $"{operation}-child.log"), (await trace) + (await errors), token);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task CheckBoundariesAsync(string home, string path, CancellationToken token)
    {
        // The regular 0.8 second clips need one AAC frame of headroom at each boundary.
        foreach (var (time, color, frequency) in new[] { (0.73, 2, 550), (0.94, 1, 440), (1.55, 1, 440), (1.76, 0, 330) })
        {
            var t = time.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var rgb = Path.Combine(home, $"sample-{t}.rgb");
            var pcm = Path.Combine(home, $"sample-{t}.pcm");
            await Tool(ToolPath("FFMPEG"), ["-v", "error", "-ss", t, "-i", path, "-map", "0:v:0", "-frames:v", "1",
                "-vf", "scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", rgb], token);
            await Tool(ToolPath("FFMPEG"), ["-v", "error", "-ss", t, "-i", path, "-map", "0:a:0", "-t", "0.06",
                "-ac", "1", "-ar", "8000", "-f", "s16le", pcm], token);
            var image = await File.ReadAllBytesAsync(rgb, token);
            Assert.Equal(3, image.Length);
            Assert.Equal(image.Max(), image[color]);
            Assert.True(image[color] > 80);
            var samples = await File.ReadAllBytesAsync(pcm, token);
            int crossings = 0;
            for (var index = 2; index < samples.Length; index += 2)
                if (BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(index - 2)) <= 0 &&
                    BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(index)) > 0) crossings++;
            Assert.InRange(crossings, (int)(frequency * 0.06) - 2, (int)(frequency * 0.06) + 2);
        }
    }

    private static async Task<AppPaths> MakeProfileAsync(string home, CancellationToken token)
    {
        var paths = AppPaths.Create(Path.Combine(home, "profile")); paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger()); await settings.LoadAsync(token);
        settings.Current.QueuePaused = true;
        settings.Current.EnableWebRemote = false;
        settings.Current.Updates.AutomaticChecks = false;
        settings.Current.RetryFailedDownloads = false;
        settings.Current.AutoResumeAfterRestart = false;
        settings.Current.MaxSimultaneousDownloads = 1;
        settings.Current.EnableInterDownloadDelay = false;
        settings.Current.TemporaryDirectory = Path.Combine(home, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(home, "output");
        settings.Current.SaveMetadataJsonSidecar = false;
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = ToolPath("YTDLP");
        settings.Current.CustomFfmpegPath = ToolPath("FFMPEG");
        settings.Current.CustomFfprobePath = ToolPath("FFPROBE");
        settings.Current.CustomDenoPath = ToolPath("DENO");
        await settings.SaveAsync(token);
        return paths;
    }

    private static DownloadQueueItem PartJob(int position, Guid import, string origin) => new()
    {
        PlaylistImportId = import, PlaylistId = "fixture", PlaylistTitle = "Fixture", PlaylistIndex = position,
        SourceUrl = origin.TrimEnd('/') + $"/p{position:D3}.mp4", VideoId = $"p{position:D3}", Title = "Position " + position,
        PreferredVideoContainer = PreferredVideoContainer.Mp4, VerifyForPlaylistJoin = true,
        MediaIntent = new(YtDlpFormatMode.Native, "b", Output: new(Template: "%(id)s.%(ext)s", Metadata: false))
    };

    private static PlaylistJoinPart Part(DownloadQueueItem item, PlaylistJoinReceipt? receipt = null) =>
        new(item.PlaylistIndex!.Value, item.Title, item.VideoId, item.SourceUrl, item.Id, item.JobSessionId,
            PlaylistJoinService.Variant(item), receipt);

    private static PlaylistJoinPlan Plan(string folder, Guid import, System.Collections.Immutable.ImmutableArray<PlaylistJoinPart> parts) =>
        new(import, "fixture", folder, "joined.mp4", parts);

    private static async Task<PlaylistJoinPart> RecordPrimaryAsync(AppServices app, DownloadQueueItem item, string input, CancellationToken token)
    {
        var path = app.Settings.Current.FinalOutputDirectory;
        var files = await new DownloadArtifactPublisher(app.Paths, null).PublishAsync(item, Path.GetDirectoryName(input)!, path, item.VideoId + ".mp4",
            [new(DownloadArtifactKind.PrimaryMedia, "mp4", input, true)], false, FileConflictBehavior.Fail, token);
        var file = Assert.Single(files);
        await app.History.AddAsync(new(item.Id, item.Title, item.SourceUrl, item.VideoId, "", "Fixture", file.Path!,
            DateTimeOffset.UtcNow, "Completed", PlaylistId: item.PlaylistId, PlaylistTitle: item.PlaylistTitle, PlaylistIndex: item.PlaylistIndex,
            DurationSeconds: 0.8, FileSizeBytes: file.Bytes)
        { Artifacts = [file], PlaylistImportId = item.PlaylistImportId }, token);
        return Part(item, new(file.Id, file.Bytes!.Value, file.Sha256!));
    }

    private static async Task<DownloadQueueItem> WaitAsync(DownloadQueueService queue, Guid id, DownloadStatus expected, CancellationToken token)
    {
        while (true)
        {
            var item = queue.Find(id);
            if (item?.Status == expected) return item;
            if (item?.Status is DownloadStatus.Failed or DownloadStatus.Completed or DownloadStatus.Cancelled)
                throw new InvalidOperationException($"{item.VideoId}: {item.Status}, {item.FailureMessageKey}, {item.FailureTechnicalSummary}");
            await Task.Delay(20, token);
        }
    }

    private static async Task<WebApplication> StartServer(Dictionary<int, string> media,
        ConcurrentQueue<(string, string, string)> requests, CancellationToken token)
    {
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        var server = builder.Build();
        foreach (var (key, file) in media)
            server.MapMethods($"/p{key:D3}.mp4", ["GET", "HEAD"], (HttpContext http) =>
            {
                requests.Enqueue((http.Request.Path, http.Request.Method, http.Request.Headers.Range.ToString()));
                return Results.File(file, "video/mp4", enableRangeProcessing: true);
            });
        await server.StartAsync(token);
        return server;
    }

    private static async Task<Dictionary<int, string>> GenerateAsync(string home, CancellationToken token) => new()
    {
        [21] = await CreateMedia(home, 21, "green", 440, "96x64", 48000, token),
        [47] = await CreateMedia(home, 47, "red", 330, "96x64", 48000, token),
        [53] = await CreateMedia(home, 53, "blue", 550, "96x64", 48000, token)
    };

    private static async Task<string> CreateMedia(string home, int number, string color, int frequency, string size, int rate, CancellationToken token)
    {
        var file = Path.Combine(home, $"source-{number:D3}.mp4");
        await Tool(ToolPath("FFMPEG"), ["-v", "error", "-f", "lavfi", "-i", $"color=c={color}:s={size}:r=25:d=0.8",
            "-f", "lavfi", "-i", $"sine=frequency={frequency}:sample_rate={rate}:duration=0.8",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-bf", "0", "-c:a", "aac", "-ac", "2", file], token);
        return file;
    }

    private static async Task Tool(string path, IReadOnlyList<string> args, CancellationToken token)
    {
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(new(path, args), token);
        Assert.True(result.IsSuccess, result.StandardErrorText);
    }

    private static string CreateFixture(string root, string name) =>
        Directory.CreateDirectory(Path.Combine(root, $"{name}-{Guid.NewGuid():N}")).FullName;
    private static string ToolPath(string name) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + name));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private sealed class NoSpace : IQueueStorageProbe
    {
        public Task CheckWritableAsync(IEnumerable<string> folders, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string folder) => 0;
    }
}
