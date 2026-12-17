using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3KWorkingAudioTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Fixture", "Stage3K")]
    public void OnlyAnExplicitDesktopChoiceCanEnterAWorkingAudioSnapshot()
    {
        var metadata = new VideoMetadata { Id = "checked", Title = "Checked", WebpageUrl = "https://example.test/checked.mp4" };
        var quality = QualityPreset.Find("best");
        var legacy = new AppSettings().LegacyArguments;
        var media = Intent(YtDlpWorkingAudioMode.ReuseVerified);
        Assert.Throws<ArgumentException>(() => DownloadPreparation.PrepareVideo(metadata, quality, PreferredVideoContainer.Auto,
            media: media, hasExplicitMedia: true));
        var job = DownloadPreparation.PrepareVideo(metadata, quality, PreferredVideoContainer.Auto,
            media: media, hasExplicitMedia: true, allowLocalWorkingAudio: true);
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
        Assert.Equal(11, job.YtDlpOptionSnapshot.Value.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(YtDlpWorkingAudioMode.ReuseVerified, YtDlpJobOptions.Read(job, legacy)!.Media!.WorkingAudio);
        job.MediaIntent = null;
        Assert.Equal(YtDlpWorkingAudioMode.ReuseVerified, YtDlpJobOptions.MediaForEditing(job)?.WorkingAudio);
        Assert.Throws<ArgumentException>(() => YtDlpJobOptions.ValidateWorkingAudioJob(job, media, "--limit-rate 2M"));
        job.LocalWorkingAudioApproved = false;
        Assert.Throws<ArgumentException>(() => YtDlpJobOptions.ValidateWorkingAudioJob(job, media, ""));
        job.LocalWorkingAudioApproved = true;
        job.PlaylistId = "playlist";
        Assert.Throws<ArgumentException>(() => YtDlpJobOptions.ValidateWorkingAudioJob(job, media, ""));
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(media with { KeepVideo = false }));
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(media with { AudioQuality = "128K" }));
        Assert.Null(YtDlpMediaPolicy.Freeze(media with { WorkingAudio = null })!.WorkingAudio);
    }

    [Stage3JMediaTheory]
    [InlineData("WorkingAudioSourceSaved", YtDlpWorkingAudioMode.ReuseVerified, 1)]
    [InlineData("WorkingAudioStarted", YtDlpWorkingAudioMode.ReuseVerified, 2)]
    [InlineData("WorkingAudioVerified", YtDlpWorkingAudioMode.ReuseVerified, 1)]
    [InlineData("WorkingAudioVerified", YtDlpWorkingAudioMode.Rebuild, 2)]
    [InlineData("JournalSaved", YtDlpWorkingAudioMode.Rebuild, 1)]
    [InlineData("PrimaryMediaRenamed", YtDlpWorkingAudioMode.Rebuild, 1)]
    [Trait("Fixture", "Stage3KProcess")]
    public async Task ProcessDeathKeepsACompleteSourceAndHonorsTheFrozenPolicy(
        string point, YtDlpWorkingAudioMode mode, int expectedStarts)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "audio-" + point + "-" + mode);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(media, requests, token);
        Guid id;
        string destination;
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            destination = app.Settings.Current.FinalOutputDirectory;
            app.Settings.Current.ConflictBehavior = FileConflictBehavior.Rename;
            id = Enqueue(app, server.Urls.Single(), mode).Id;
            var preset = new EffectiveDownloadPreset("Preset", QualityPreset.Find("360"), PreferredVideoContainer.Mkv,
                new(), new(), destination, new(true, true, false, false));
            var preview = app.Queue.PreviewBatch(QueueBatchAction.ApplyPreset, DownloadPriority.Normal,
                new HashSet<Guid> { id }, preset);
            Assert.Equal(QueueBatchSkip.State, Assert.Single(preview.Entries).Skip);
            app.Queue.SetPaused(false);
            await app.Queue.SaveAsync(token);
            await app.Settings.SaveAsync(token);
            await app.ShutdownAsync();
        }
        var cut = Enum.Parse<DownloadRecoveryPoint>(point);
        await WriteChildRequestAsync(home, id, cut, token);
        await RunChildAsync(home, id, "cut", token, cut);
        var before = await ChildObserveAsync(home, id, "observe", token);
        Assert.Equal(DownloadStatus.Interrupted, before.After);
        var original = Assert.Single(Directory.GetFiles(Path.Combine(home, "work"), "source-*.mp4", SearchOption.AllDirectories));
        var sourceHash = await HashAsync(media[21], token);
        Assert.Equal(sourceHash, await HashAsync(original, token));
        var afterTransfer = requests.ToArray();
        Assert.NotEmpty(afterTransfer);
        var finalName = Path.Combine(destination, "clip.m4a");
        byte[]? foreign = null;
        if (cut == DownloadRecoveryPoint.PrimaryMediaRenamed)
            Assert.True(File.Exists(finalName));
        else
            Assert.False(File.Exists(finalName));
        string? incomplete = null;
        if (cut == DownloadRecoveryPoint.WorkingAudioStarted)
        {
            incomplete = Path.Combine(Path.GetDirectoryName(original)!, $"audio-{Guid.NewGuid():N}.m4a");
            var input = await File.ReadAllBytesAsync(original, token);
            await File.WriteAllBytesAsync(incomplete, input[..64], token);
        }
        if (cut == DownloadRecoveryPoint.WorkingAudioVerified && mode == YtDlpWorkingAudioMode.ReuseVerified)
        {
            var readyFile = Assert.Single(Directory.GetFiles(Path.Combine(home, "work"), "audio-*.m4a", SearchOption.AllDirectories));
            var good = await File.ReadAllBytesAsync(readyFile, token);
            foreign = Enumerable.Repeat((byte)0x2a, good.Length).ToArray();
            await File.WriteAllBytesAsync(readyFile, foreign, token);
            var refused = await ChildObserveAsync(home, id, "retry", token);
            Assert.Equal(DownloadStatus.Failed, refused.After);
            Assert.Equal("MediaOptions.WorkingAudioChanged", refused.Error);
            Assert.Empty(refused.History);
            Assert.False(File.Exists(finalName));
            Assert.Equal(foreign, await File.ReadAllBytesAsync(readyFile, token));
            await File.WriteAllBytesAsync(readyFile, good, token);
            await File.WriteAllBytesAsync(finalName, foreign, token);
        }
        if (cut == DownloadRecoveryPoint.JournalSaved)
        {
            using var user = WindowsIdentity.GetCurrent();
            var folder = new DirectoryInfo(destination);
            var acl = folder.GetAccessControl();
            var deny = new FileSystemAccessRule(user.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
            acl.AddAccessRule(deny);
            folder.SetAccessControl(acl);
            try
            {
                var denied = await ChildObserveAsync(home, id, "retry", token);
                Assert.Equal(DownloadStatus.Failed, denied.After);
                Assert.Empty(denied.History);
                Assert.True(File.Exists(original));
            }
            finally
            {
                acl.RemoveAccessRuleSpecific(deny);
                folder.SetAccessControl(acl);
            }
        }
        var retried = await ChildObserveAsync(home, id, "retry", token);
        var again = await ChildObserveAsync(home, id, "again", token);
        Assert.True(retried.After == DownloadStatus.Completed, retried.Error);
        Assert.Equal(DownloadStatus.Completed, again.After);
        Assert.Equal(retried.Final, again.Final);
        var history = Assert.Single(again.History);
        Assert.Equal(Assert.Single(retried.History).CompletedAt, history.CompletedAt);
        Assert.Equal(again.Final, history.FinalPath);
        var archive = Assert.Single(again.Archive);
        Assert.Equal(DownloadArchiveOrigin.VerifiedPublication, archive.Origin);
        Assert.Equal(id, archive.JobId);
        Assert.Equal(afterTransfer, requests.ToArray());
        if (incomplete is not null) Assert.Equal(64, new FileInfo(incomplete).Length);
        Assert.Single(File.ReadAllLines(Path.Combine(home, "audio-history.txt")));
        var starts = File.ReadAllLines(Path.Combine(home, "audio-starts.txt")).Length;
        Assert.Equal(expectedStarts, starts);
        if (foreign is not null)
        {
            Assert.Equal("clip (2).m4a", Path.GetFileName(again.Final));
            Assert.Equal(foreign, await File.ReadAllBytesAsync(finalName, token));
        }
        Assert.Equal(foreign is null ? 1 : 2, Directory.GetFiles(destination, "*.m4a").Length);
        Assert.Single(Directory.GetFiles(destination, "*.original.mp4"));
        var written = history.Artifacts!.Value;
        var audio = Assert.Single(written, file => file.Kind == DownloadArtifactKind.PrimaryMedia);
        var video = Assert.Single(written, file => file.Kind == DownloadArtifactKind.AdditionalMedia);
        Assert.Equal(sourceHash, await HashAsync(video.Path!, token));
        Assert.Equal(audio.Sha256, await HashAsync(audio.Path!, token));
        using var verified = AppServices.Create(paths, deferWorkStart: true);
        var probe = new FfmpegService(new(verified.Logger), verified.Tools, verified.Logger);
        var format = await probe.TryProbeMediaAsync(audio.Path!, token, localArtifact: true);
        Assert.NotNull(format);
        Assert.True(format.HasAudio);
        Assert.False(format.HasVideo);
        Assert.Equal("aac", Assert.Single(format.AudioCodecs));
        Assert.Equal(await probe.HashAudioPacketsAsync(video.Path!, token), await probe.HashAudioPacketsAsync(audio.Path!, token));
        await verified.ShutdownAsync();
        output.WriteLine($"{point}/{mode}: starts={starts}, total requests={requests.Count}, later requests=0, history=1, archive=1, MP4={sourceHash}, M4A={audio.Sha256}");
    }

    [Stage3JMediaTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3KMedia")]
    public async Task LowSpaceOrCancellationKeepsTheVerifiedSourceForRetry(bool cancel)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), cancel ? "audio-cancel" : "audio-low-space");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(media, requests, token);
        var capacity = new AudioStorageProbe();
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, "1.5.0", storageProbe: capacity);
        var job = Enqueue(app, server.Urls.Single(), YtDlpWorkingAudioMode.ReuseVerified);
        var starts = 0;
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            if (point == DownloadRecoveryPoint.WorkingAudioStarted)
            {
                Interlocked.Increment(ref starts);
                if (cancel && starts == 1) app.Processor.CancelActive(job.Id);
            }
            if (!cancel && point == DownloadRecoveryPoint.WorkingAudioVerified && starts == 1) capacity.Full = true;
        };
        try
        {
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            await WaitForStatusAsync(app.Queue, job.Id, cancel ? DownloadStatus.Cancelled : DownloadStatus.Failed, token);
            var requestCount = requests.Count;
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(Directory.GetFiles(app.Settings.Current.FinalOutputDirectory, "*.m4a"));
            var original = Assert.Single(Directory.GetFiles(Path.Combine(home, "work"), "source-*.mp4", SearchOption.AllDirectories));
            Assert.Equal(await HashAsync(media[21], token), await HashAsync(original, token));
            if (!cancel)
            {
                Assert.True(app.Queue.Storage.State.IsBlocked);
                capacity.Full = false;
                Assert.True(await app.Queue.ResumeAsync(token));
            }
            Assert.True(app.Queue.Retry(job.Id));
            await WaitForStatusAsync(app.Queue, job.Id, DownloadStatus.Completed, token);
            Assert.Equal(requestCount, requests.Count);
            Assert.Single(app.History.Snapshot());
            Assert.Single(await app.Archives.SearchAsync("fixture", "", 20, token));
            Assert.Equal(cancel ? 2 : 1, starts);
        }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
        await app.ShutdownAsync();
    }

    [Stage3JMediaTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Fixture", "Stage3KFake")]
    public async Task ZeroExitWithoutValidAudioCannotCompleteTheJob(bool corrupt)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), corrupt ? "audio-corrupt-tool" : "audio-empty-tool");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(media, requests, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        app.Settings.Current.CustomFfmpegPath = CoreTests.FakeToolPath();
        var job = Enqueue(app, server.Urls.Single(), YtDlpWorkingAudioMode.ReuseVerified);
        if (corrupt)
        {
            var work = Directory.CreateDirectory(Path.Combine(home, "work", "sessions", job.JobSessionId.ToString("N"), "working-audio"));
            await File.WriteAllTextAsync(Path.Combine(work.FullName, "fixture-corrupt-audio"), "", token);
        }
        app.Queue.SetPaused(false);
        await app.StartWorkAsync();
        await WaitForStatusAsync(app.Queue, job.Id, DownloadStatus.Failed, token);
        Assert.Equal("MediaOptions.WorkingAudioVerification", app.Queue.Find(job.Id)!.FailureTechnicalSummary);
        Assert.Empty(app.History.Snapshot());
        Assert.Empty(await app.Archives.SearchAsync("fixture", "", 20, token));
        Assert.Empty(Directory.GetFiles(app.Settings.Current.FinalOutputDirectory, "*.m4a"));
        var original = Assert.Single(Directory.GetFiles(Path.Combine(home, "work"), "source-*.mp4", SearchOption.AllDirectories));
        Assert.Equal(await HashAsync(media[21], token), await HashAsync(original, token));
        Assert.Equal(corrupt ? 1 : 0, Directory.GetFiles(Path.Combine(home, "work"), "audio-*.m4a", SearchOption.AllDirectories).Length);
        await app.ShutdownAsync();
    }

    private static async Task WaitForStatusAsync(DownloadQueueService queue, Guid id, DownloadStatus status, CancellationToken token)
    {
        while (queue.Find(id) is { } job && job.Status != status)
        {
            if (job.Status is DownloadStatus.Failed or DownloadStatus.Completed or DownloadStatus.Cancelled)
                throw new InvalidOperationException($"{job.Status}: {job.FailureMessageKey} ({job.FailureTechnicalSummary})");
            await Task.Delay(20, token);
        }
        Assert.Equal(status, queue.Find(id)!.Status);
    }

    private sealed class AudioStorageProbe : IQueueStorageProbe
    {
        internal volatile bool Full;
        public long? AvailableBytes(string directory) => Full ? 0 : long.MaxValue;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
    }

    private static DownloadQueueItem Enqueue(AppServices app, string origin, YtDlpWorkingAudioMode mode)
    {
        var item = DownloadPreparation.PrepareVideo(new() { Id = "p021", Title = "Working Audio",
            WebpageUrl = origin.TrimEnd('/') + "/p021.mp4" }, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: Intent(mode), hasExplicitMedia: true, allowLocalWorkingAudio: true);
        app.Queue.Add(item);
        return item;
    }

    private static YtDlpMediaIntent Intent(YtDlpWorkingAudioMode mode) => new(YtDlpFormatMode.Native, "b",
        Audio: YtDlpAudioFormat.M4a, Output: new("clip.%(ext)s", Metadata: false),
        Workflow: new(Archive: new("fixture", DownloadArchiveMode.DownloadAgain)))
        { KeepVideo = true, WorkingAudio = mode };

    private static async Task<string> HashAsync(string path, CancellationToken token) =>
        Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path, token)));
}
