using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;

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

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(20, true)]
    [InlineData(21, true)]
    [InlineData(53, true)]
    [Trait("Fixture", "Stage3J1")]
    public void CountLimitsApplyToApprovedParts(int count, bool accepted)
    {
        var import = Guid.NewGuid();
        var plan = Plan(Path.GetTempPath(), import, [.. Enumerable.Range(1, count)
            .Select(position => Part(PartJob(position, import, "https://example.test/")))]);
        if (accepted)
        {
            PlaylistJoinService.Validate(plan);
            Assert.True(JsonSerializer.SerializeToUtf8Bytes(plan).Length < 32 * 1024);
        }
        else Assert.Equal("Join.Count", Assert.Throws<PlaylistJoinException>(() => PlaylistJoinService.Validate(plan)).Message);
    }

    [Fact]
    [Trait("Fixture", "Stage3J1")]
    public void SpaceMathAccountsForOnePoolSeparateVolumesAndActiveReservations()
    {
        var probe = new FixtureSpaceProbe();
        var storage = new QueueStorageSafety(probe);
        const long total = 100L * 1024 * 1024;
        var allocations = PlaylistJoinSpace.ForJoin("C:\\work", "C:\\out", total, 0, adopt: true);
        var work = allocations[0].Bytes;
        var floor = QueueStorageSafety.FreeSpaceReserve;
        Assert.Equal(work + floor, Assert.Single(storage.Space(allocations)).Required);
        var split = storage.Space(PlaylistJoinSpace.ForJoin("C:\\work", "D:\\out", total, 0, adopt: false));
        Assert.Equal(work + floor, split[0].Required);
        Assert.Equal(work - total + floor, split[1].Required);
        var afterInputCopies = PlaylistJoinSpace.ForJoin("C:\\work", "D:\\out", total, total, adopt: false);
        Assert.All(afterInputCopies, allocation => Assert.Equal(work - total, allocation.Bytes));
        probe.Free = work + floor;
        using var first = storage.OpenReservation();
        using var second = storage.OpenReservation();
        first.Refresh(allocations);
        Assert.Equal(work, Assert.Single(storage.Space(allocations)).Others);
        Assert.Throws<StorageCommitmentException>(() => second.Refresh(allocations));
        Assert.False(storage.State.IsBlocked);
        second.Refresh(new StorageAllocation("D:\\out", total));
        first.Refresh(new StorageAllocation("C:\\work", 10));
        probe.Free = floor + 9;
        Assert.Throws<StorageSpaceException>(() => first.Refresh(new StorageAllocation("C:\\work", 10)));
        Assert.True(storage.State.IsBlocked);
    }

    [Fact]
    [Trait("Fixture", "Stage3J1")]
    public void InputAndDurationBoundsRejectOverflowImmediately()
    {
        Assert.Equal(PlaylistJoinSpace.MaximumInputBytes, PlaylistJoinSpace.InputBytes([PlaylistJoinSpace.MaximumInputBytes]));
        Assert.Throws<PlaylistJoinException>(() => PlaylistJoinSpace.InputBytes([PlaylistJoinSpace.MaximumInputBytes, 1]));
        Assert.Throws<PlaylistJoinException>(() => PlaylistJoinSpace.InputBytes([long.MaxValue, long.MaxValue]));
        PlaylistJoinSpace.CheckDuration(14400);
        Assert.Throws<PlaylistJoinException>(() => PlaylistJoinSpace.CheckDuration(14400.01));
        Assert.Equal(TimeSpan.FromMinutes(15), PlaylistJoinSpace.LocalWorkTimeout);
    }

    private sealed class FixtureSpaceProbe : IQueueStorageProbe
    {
        private long free;
        internal long Free { get => Interlocked.Read(ref free); set => Interlocked.Exchange(ref free, value); }
        public long? AvailableBytes(string directory) => Free;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
    }

    [Stage3JMediaTheory]
    [InlineData(21)]
    [InlineData(53)]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task ManyShortClipsRetainAllPacketsAcrossQueueReopen(int count)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "parts-" + count);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = (await GenerateAsync(home, token)).Values.ToArray();
        Guid operation;
        var order = Enumerable.Range(1, count).Reverse().ToArray();
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            var import = Guid.NewGuid();
            var approved = new List<PlaylistJoinPart>();
            foreach (var position in order)
                approved.Add(await RecordPrimaryAsync(app, PartJob(position, import, "https://example.test/"), media[(position - 1) % media.Length], token));
            operation = await app.Queue.AddPlaylistJoinAsync("Large selection", Plan(app.Settings.Current.FinalOutputDirectory, import, [.. approved]), [], token);
            await app.Queue.SaveAsync(token);
            await app.ShutdownAsync();
        }
        using var reopened = AppServices.Create(paths, deferWorkStart: true);
        var plan = reopened.Queue.Find(operation)!.PlaylistJoin!;
        Assert.Equal(order, plan.Parts.Select(row => row.Position));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(plan).Length;
        Assert.InRange(bytes, 1, 32 * 1024);
        var watch = Stopwatch.StartNew();
        using var host = Process.GetCurrentProcess();
        var before = host.WorkingSet64;
        var peak = before;
        reopened.Queue.SetPaused(false);
        await reopened.StartWorkAsync();
        var complete = WaitAsync(reopened.Queue, operation, DownloadStatus.Completed, token);
        while (!complete.IsCompleted)
        {
            host.Refresh();
            peak = Math.Max(peak, host.WorkingSet64);
            await Task.WhenAny(complete, Task.Delay(100, token));
        }
        var job = await complete;
        var result = reopened.History.Find(operation)!;
        Assert.Equal(count, result.PartsCount);
        // This generator's AAC packet coverage needs a 0.832 second advance per
        // interior segment and leaves one 1024-sample AAC frame at the end.
        var fixtureDuration = (count - 1) * 0.832 + 0.8 + 1024d / 48000;
        Assert.InRange(result.DurationSeconds!.Value, fixtureDuration - 0.001, fixtureDuration + 0.001);
        Assert.Equal(count + 1, reopened.History.Snapshot().Count);
        Assert.Equal(result.FileSha256, Hash(await File.ReadAllBytesAsync(job.FinalFile!, token)));
        output.WriteLine($"parts={count}, manifest={bytes} bytes, result={result.FileSizeBytes} bytes, seconds={result.DurationSeconds:F3}, elapsed={watch.ElapsedMilliseconds}ms, host sampled working set before/peak={before}/{peak}");
        await reopened.ShutdownAsync();
    }

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task DeniedPublicationKeepsVerifiedResultForExplicitRetry()
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "denied");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        var import = Guid.NewGuid();
        var destination = new DirectoryInfo(app.Settings.Current.FinalOutputDirectory);
        var parts = new List<PlaylistJoinPart>();
        foreach (var position in new[] { 53, 21, 47 })
            parts.Add(await RecordPrimaryAsync(app, PartJob(position, import, "https://example.test/"), media[position], token));
        var id = await app.Queue.AddPlaylistJoinAsync("Denied output", Plan(destination.FullName, import, [.. parts]), [], token);
        using var user = WindowsIdentity.GetCurrent();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var acl = destination.GetAccessControl();
        acl.AddAccessRule(deny);
        destination.SetAccessControl(acl);
        PreparedPlaylistJoin ready;
        try
        {
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            var failed = await WaitAsync(app.Queue, id, DownloadStatus.Failed, token);
            ready = Assert.IsType<PreparedPlaylistJoin>(failed.PlaylistJoinPrepared);
            Assert.False(File.Exists(Path.Combine(destination.FullName, "joined.mp4")));
            Assert.True(File.Exists(Path.Combine(ready.Workspace, "joined.mp4")));
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            destination.SetAccessControl(acl);
        }
        Assert.True(app.Queue.Retry(id));
        var completed = await WaitAsync(app.Queue, id, DownloadStatus.Completed, token);
        Assert.Equal(ready.Sha256, Hash(await File.ReadAllBytesAsync(completed.FinalFile!, token)));
        Assert.Equal(4, app.History.Snapshot().Count);
        await app.ShutdownAsync();
    }

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task CompetingJoinCountsItsCommitmentAndAFreeSpaceDropKeepsTheVerifiedOutput()
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "competing");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token, workers: 2);
        var probe = new FixtureSpaceProbe { Free = QueueStorageSafety.FreeSpaceReserve + 1_100_000 };
        var media = await GenerateAsync(home, token);
        using var app = AppServices.CreateCore(paths, null, null, null, null, true, AppBranding.Version, storageProbe: probe);
        var import = Guid.NewGuid();
        var parts = new List<PlaylistJoinPart>();
        foreach (var position in new[] { 53, 21, 47 })
            parts.Add(await RecordPrimaryAsync(app, PartJob(position, import, "https://example.test/"), media[position], token));
        var plan = Plan(app.Settings.Current.FinalOutputDirectory, import, [.. parts]);
        var first = await app.Queue.AddPlaylistJoinAsync("First", plan, [], token);
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var joins = 0;
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            if (point == DownloadRecoveryPoint.PlaylistJoinStarted && Interlocked.Increment(ref joins) == 1)
            {
                started.TrySetResult();
                release.Wait(token);
            }
            if (point == DownloadRecoveryPoint.PlaylistJoinVerified && joins == 1)
                probe.Free = QueueStorageSafety.FreeSpaceReserve - 1;
        };
        try
        {
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            await started.Task.WaitAsync(token);
            var second = await app.Queue.AddPlaylistJoinAsync("Second", plan with { FileName = "second.mp4" }, [], token);
            Assert.Equal("Join.SpaceReserved", (await WaitAsync(app.Queue, second, DownloadStatus.Failed, token)).FailureMessageKey);
            Assert.False(app.Queue.Storage.State.IsBlocked);
            release.Set();
            var stopped = await WaitAsync(app.Queue, first, DownloadStatus.Failed, token);
            var ready = Assert.IsType<PreparedPlaylistJoin>(stopped.PlaylistJoinPrepared);
            Assert.True(app.Queue.Storage.State.IsBlocked);
            Assert.False(File.Exists(Path.Combine(plan.Directory, plan.FileName)));
            probe.Free = long.MaxValue;
            Assert.True(await app.Queue.ResumeAsync(token));
            Assert.True(app.Queue.Retry(first));
            Assert.True(app.Queue.Retry(second));
            var firstResult = await WaitAsync(app.Queue, first, DownloadStatus.Completed, token);
            await WaitAsync(app.Queue, second, DownloadStatus.Completed, token);
            Assert.Equal(ready.Sha256, Hash(await File.ReadAllBytesAsync(firstResult.FinalFile!, token)));
            Assert.Equal(2, joins);
            Assert.Equal(2, app.History.Snapshot().Count(row => row.IsPlaylistJoin));
        }
        finally
        {
            release.Set();
            DownloadRecoveryCheckpoint.Observer = null;
        }
        await app.ShutdownAsync();
    }

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task ActiveCancellationOnlyStopsTheJoinAndAllowsRetry()
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "cancel");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        var import = Guid.NewGuid();
        var parts = new List<PlaylistJoinPart>();
        foreach (var position in new[] { 53, 21, 47 })
            parts.Add(await RecordPrimaryAsync(app, PartJob(position, import, "https://example.test/"), media[position], token));
        var plan = Plan(app.Settings.Current.FinalOutputDirectory, import, [.. parts]);
        var id = await app.Queue.AddPlaylistJoinAsync("Cancel", plan, [], token);
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            if (point == DownloadRecoveryPoint.PlaylistJoinStarted) app.Processor.CancelActive(id);
        };
        try
        {
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            await WaitAsync(app.Queue, id, DownloadStatus.Cancelled, token);
        }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
        Assert.False(File.Exists(Path.Combine(plan.Directory, plan.FileName)));
        Assert.Equal(3, app.History.Snapshot().Count);
        Assert.True(app.Queue.Retry(id));
        await WaitAsync(app.Queue, id, DownloadStatus.Completed, token);
        foreach (var source in app.History.Snapshot().Where(row => !row.IsPlaylistJoin))
            Assert.Equal(Hash(await File.ReadAllBytesAsync(media[source.PlaylistIndex!.Value], token)),
                Hash(await File.ReadAllBytesAsync(source.FinalPath, token)));
        await app.ShutdownAsync();
    }

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task RealDownloadsJoinInApprovedOrderAcrossRestartWithoutReusingTheNetwork()
    {
        var evidence = Stage3JQualification.RequireEvidence();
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

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task MissingAndChangedPartsFailAndAConfirmedMovedPartCanBeRetried()
    {
        var evidence = Stage3JQualification.RequireEvidence();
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

    [Stage3JMediaTheory]
    [InlineData(true, "audio.sample_rate")]
    [InlineData(false, "video.width")]
    [Trait("Fixture", "Stage3JMedia")]
    public async Task DifferentAudioAndVideoParametersAndLowSpacePreventAJoin(bool audio, string field)
    {
        var evidence = Stage3JQualification.RequireEvidence();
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
        // Both staged copies predate the concat script. A failed retry must
        // not leave another set of inputs in a different workspace either.
        Assert.Empty(Directory.GetFiles(Path.Combine(home, "work"), "part-*", SearchOption.AllDirectories));
        var retry = await Assert.ThrowsAsync<PlaylistJoinException>(() => app.PlaylistJoin.ExecuteAsync(job, (_, _) => { }, token));
        Assert.Equal("Join.Incompatible", retry.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(home, "work"), "part-*", SearchOption.AllDirectories));
        await app.ShutdownAsync();
    }

    [Stage3JMediaFact, Trait("Fixture", "Stage3JMedia")]
    public async Task Ytdlp03TransferJoinKeepsForeignScratchAndPublishesTheApprovedParts()
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "scratch-collision");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var media = await GenerateAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            var import = Guid.NewGuid();
            var plan = Plan(app.Settings.Current.FinalOutputDirectory, import, [
                await RecordPrimaryAsync(app, PartJob(53, import, "https://example.test/"), media[53], token),
                await RecordPrimaryAsync(app, PartJob(21, import, "https://example.test/"), media[21], token),
                await RecordPrimaryAsync(app, PartJob(47, import, "https://example.test/"), media[47], token)
            ]);
            var id = await app.Queue.AddPlaylistJoinAsync("Fixture", plan, [], token);
            var work = Directory.CreateDirectory(Path.Combine(home, "work", "playlist-joins",
                app.Queue.Find(id)!.JobSessionId.ToString("N"))).FullName;
            string[] names = ["part-000.mp4", "parts.ffconcat", "joined.mp4"];
            foreach (var name in names) await File.WriteAllTextAsync(Path.Combine(work, name), "previous-" + name, token);
            // Even the approved bytes at the right index are insufficient
            // evidence that this pre-existing file belongs to this join.
            var foreign = Path.Combine(work, "part-001.mp4");
            File.Copy(media[21], foreign);
            var wrongProof = new byte[32];
            await File.WriteAllBytesAsync(foreign + ".mtd", wrongProof, token);
            app.Queue.SetPaused(false);
            await app.StartWorkAsync();
            var completed = await WaitAsync(app.Queue, id, DownloadStatus.Completed, token);
            foreach (var name in names)
                Assert.Equal("previous-" + name, await File.ReadAllTextAsync(Path.Combine(work, name), token));
            Assert.Equal(await File.ReadAllBytesAsync(media[21], token), await File.ReadAllBytesAsync(foreign, token));
            Assert.Equal(wrongProof, await File.ReadAllBytesAsync(foreign + ".mtd", token));
            Assert.Single(app.History.Snapshot(), row => row.IsPlaylistJoin);
            await CheckBoundariesAsync(home, completed.FinalFile!, token);
        }
        finally { await app.ShutdownAsync(); }
    }

    [Stage3JMediaTheory]
    [InlineData("PlaylistJoinStarted", 2)]
    [InlineData("PlaylistJoinVerified", 1)]
    [InlineData("ArtifactAdopted", 1)]
    [InlineData("ArtifactRenamed", 1)]
    [Trait("Fixture", "Stage3JProcess")]
    public Task ChildProcessRestartKeepsOneResultAndOnlyRepeatsAnUnfinishedJoin(string cutName, int expectedFfmpegCalls) =>
        CheckCrashAsync(cutName, expectedFfmpegCalls, null);

    [Stage3JMediaFact(secondVolume: true)]
    [Trait("Fixture", "Stage3JProcess")]
    public Task CrossVolumeCopyRetainsBothCopiesUntilPublicationAndRecovers() =>
        CheckCrashAsync("ArtifactStaged", 1, Environment.GetEnvironmentVariable("MTD_STAGE3J_SECOND_VOLUME"), secondVolume: true);

    private async Task CheckCrashAsync(string cutName, int expectedFfmpegCalls, string? volumeRoot, bool secondVolume = false)
    {
        var evidence = Stage3JQualification.RequireEvidence(secondVolume);
        var home = CreateFixture(evidence, cutName);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token, volumeRoot is null ? null : CreateFixture(volumeRoot, "cross-copy"));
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
            var workVolume = Assert.IsType<WindowsStorageVolume>(WindowsStorageVolume.Find(Path.Combine(home, "work")));
            var outputVolume = Assert.IsType<WindowsStorageVolume>(WindowsStorageVolume.Find(destination));
            Assert.Equal(!secondVolume, workVolume.Id == outputVolume.Id);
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
        var stage = Directory.GetFiles(destination, ".mtd-*.partial");
        var provisional = Directory.GetFiles(Path.Combine(home, "work", "playlist-joins"), "joined.mp4", SearchOption.AllDirectories);
        PublicationFileIdentity? movedIdentity = null;
        if (cut == DownloadRecoveryPoint.ArtifactAdopted)
        {
            Assert.Empty(provisional);
            movedIdentity = PublicationFileIdentity.Read(Assert.Single(stage));
            Assert.NotNull(movedIdentity);
        }
        if (cut == DownloadRecoveryPoint.PlaylistJoinVerified)
        {
            Assert.Single(provisional);
            Assert.Empty(stage);
        }
        if (secondVolume)
            Assert.Equal(Hash(await File.ReadAllBytesAsync(Assert.Single(provisional), token)),
                Hash(await File.ReadAllBytesAsync(Assert.Single(stage), token)));
        var destinationBytes = stage.Sum(file => new FileInfo(file).Length) + (File.Exists(joined) ? new FileInfo(joined).Length : 0);
        var before = await ChildObserveAsync(home, operation, "observe", token);
        Assert.Equal(DownloadStatus.Interrupted, before.After);
        if (cut == DownloadRecoveryPoint.ArtifactAdopted)
        {
            await File.WriteAllTextAsync(joined, "foreign contender", token);
            var collision = await ChildObserveAsync(home, operation, "retry", token);
            Assert.Equal(DownloadStatus.Failed, collision.After);
            Assert.Equal("foreign contender", await File.ReadAllTextAsync(joined, token));
            Assert.True(File.Exists(Assert.Single(stage)));
            File.Move(joined, Path.Combine(destination, "foreign-contender.txt"), overwrite: false);
        }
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
        if (movedIdentity is not null) Assert.Equal(movedIdentity, PublicationFileIdentity.Read(joined));
        if (publishedDigest is not null) Assert.Equal(publishedDigest, digest);
        foreach (var row in again.History.Where(row => !row.IsPlaylistJoin))
            Assert.Equal(Hash(await File.ReadAllBytesAsync(media[row.PlaylistIndex!.Value], token)), Hash(await File.ReadAllBytesAsync(row.FinalPath, token)));
        var count = File.ReadAllLines(Path.Combine(home, "join-starts.txt")).Length;
        Assert.Equal(expectedFfmpegCalls, count);
        Assert.Single(File.ReadAllLines(Path.Combine(home, "join-history.txt")));
        Assert.Empty(Directory.GetFiles(destination, ".mtd-*.partial"));
        Assert.Empty(Directory.GetFiles(Path.Combine(home, "work", "playlist-joins"), "*", SearchOption.AllDirectories));
        output.WriteLine($"{cutName}: FFmpeg joins={count}, media requests={requests.Count}, History writes=1, archive={again.Archive.Length}, work bytes={workspaceBytes}, staged/final bytes={destinationBytes}, result SHA256={digest}");
    }

    [Stage3JMediaFact]
    [Trait("Fixture", "Stage3JProcess")]
    public async Task InterruptedPublicJsonWithACommentAndReplyRecoversExactBytes()
    {
        var evidence = Stage3JQualification.RequireEvidence();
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

    internal static Task WriteChildRequestAsync(string home, Guid id, DownloadRecoveryPoint cut, CancellationToken token) =>
        File.WriteAllTextAsync(Path.Combine(home, "fixture.json"), JsonSerializer.Serialize(new Stage3FProcessHost.Request(id, cut)), token);

    internal static async Task<Stage3FProcessHost.Observation> ChildObserveAsync(string home, Guid id, string operation, CancellationToken token)
    {
        await RunChildAsync(home, id, operation, token);
        return JsonSerializer.Deserialize<Stage3FProcessHost.Observation>(
            await File.ReadAllTextAsync(Path.Combine(home, operation + ".json"), token))!;
    }

    internal static async Task RunChildAsync(string home, Guid id, string operation, CancellationToken token,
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

    internal static async Task<AppPaths> MakeProfileAsync(string home, CancellationToken token, string? outputDirectory = null, int workers = 1)
    {
        var paths = AppPaths.Create(Path.Combine(home, "profile")); paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger()); await settings.LoadAsync(token);
        settings.Current.QueuePaused = true;
        settings.Current.EnableWebRemote = false;
        settings.Current.Updates.AutomaticChecks = false;
        settings.Current.RetryFailedDownloads = false;
        settings.Current.AutoResumeAfterRestart = false;
        settings.Current.MaxSimultaneousDownloads = workers;
        settings.Current.EnableInterDownloadDelay = false;
        settings.Current.TemporaryDirectory = Path.Combine(home, "work");
        settings.Current.FinalOutputDirectory = outputDirectory ?? Path.Combine(home, "output");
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
            if (item?.Status == expected)
            {
                if (expected is DownloadStatus.Failed or DownloadStatus.Cancelled)
                {
                    // A terminal status can precede the durable save and release of admission.
                    // Wait for that boundary under the original timeout, without issuing Retry.
                    var selected = new HashSet<Guid> { id };
                    QueueBatchSkip RetryState() => Assert.Single(queue.PreviewBatch(
                        QueueBatchAction.Retry, item.Priority, selected).Entries).Skip;
                    while (RetryState() == QueueBatchSkip.Active) await Task.Delay(20, token);
                    Assert.Equal(QueueBatchSkip.None, RetryState());
                }
                return item;
            }
            if (item?.Status is DownloadStatus.Failed or DownloadStatus.Completed or DownloadStatus.Cancelled)
                throw new InvalidOperationException($"{item.VideoId}: {item.Status}, {item.FailureMessageKey}, {item.FailureTechnicalSummary}");
            await Task.Delay(20, token);
        }
    }

    internal static async Task<WebApplication> StartServer(Dictionary<int, string> media,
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

    internal static async Task<Dictionary<int, string>> GenerateAsync(string home, CancellationToken token) => new()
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

    internal static string CreateFixture(string root, string name) =>
        Directory.CreateDirectory(Path.Combine(root, $"{name}-{Guid.NewGuid():N}")).FullName;
    private static string ToolPath(string name) => Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_" + name));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private sealed class NoSpace : IQueueStorageProbe
    {
        public Task CheckWritableAsync(IEnumerable<string> folders, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string folder) => 0;
    }
}
