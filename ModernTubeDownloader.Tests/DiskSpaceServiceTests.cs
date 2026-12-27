using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed class DiskSpaceServiceTests(ITestOutputHelper output) : IDisposable
{
    private static readonly byte[] Image = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private const int Items = 2048;
    private static long Cost => ThumbnailRetention.HeaderBytes + Image.Length;
    private readonly AppPaths paths = AppPaths.Create(Directory.CreateTempSubdirectory("mtd-04-disk-").FullName);
    private static string Url(int number) => $"https://fixture.invalid/{number}";
    private static string Key(int number) => ThumbnailRetention.Key(Url(number));
    private string Original(int number) => Path.Combine(paths.ThumbnailCacheDirectory, Key(number) + ".mtd-thumb");
    private static DiskSpaceRow Row(DiskSpaceReview review, DiskCategory category) =>
        Assert.Single(review.Rows, row => row.Category == category);

    [Fact]
    public async Task Data04AccountsFor2048ImagesReadersLocksReplacementAndTwoOfflineRestarts()
    {
        paths.EnsureCreated();
        using var offline = new HttpClient(new Offline());
        var budget = Cost * Items;
        var log = new NullAppLogger();
        var initial = new ThumbnailRetention(paths, log, () => budget);
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var age = DateTime.UtcNow.AddDays(-2);
        for (var index = 0; index < Items; index++)
        {
            initial.Store(Key(index), Image, default);
            File.SetLastWriteTimeUtc(Original(index), age.AddSeconds(index));
        }
        Assert.Equal(1, initial.InventoryCount);
        var fill = Stopwatch.GetElapsedTime(started);
        var before = Directory.GetFiles(paths.ThumbnailCacheDirectory).Sum(file => new FileInfo(file).Length);
        Assert.Equal(budget, before);
        ThumbnailCacheService Open() => new(paths, log, client: offline, diskBudgetBytes: () => budget);
        DiskSpaceReview preview;
        DiskSpaceResult applied;
        using (var firstRestart = Open())
        {
            await Task.WhenAll(Enumerable.Range(0, 16).Select(async _ =>
            {
                using var hit = await firstRestart.GetAsync(Url(Items - 1));
                Assert.NotNull(hit);
            }));
            using var displayed = firstRestart.PinForDisplay(Url(0));
            budget /= 2;
            var service = new DiskSpaceService(paths, firstRestart, null);
            preview = await service.InspectAsync(default);
            var originals = Row(preview, DiskCategory.Thumbnails);
            Assert.Equal(Items, originals.Count);
            Assert.Equal(before, originals.Bytes);
            Assert.Equal(Items / 2, originals.CandidateCount);
            Assert.Equal(budget, originals.CandidateBytes);
            Assert.Equal(1, originals.Skipped);
            var saved = File.ReadAllBytes(Original(1));
            File.Move(Original(1), Path.Combine(paths.RootDirectory, "prior"));
            File.WriteAllBytes(Original(1), saved);
            File.SetLastWriteTimeUtc(Original(1), age.AddSeconds(1));
            using var locked = File.Open(Original(2), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var late = firstRestart.PinForDisplay(Url(3));
            var alias = Path.Combine(paths.RootDirectory, "linked");
            Assert.True(CreateHardLinkW(alias, Original(4), IntPtr.Zero));
            applied = await service.ApplyAsync(preview, [DiskCategory.Thumbnails], true, default);
            var result = Assert.Single(applied.Rows);
            Assert.Equal(DiskReason.Changed, result.Reason);
            Assert.Equal(Items / 2 - 4, result.RemovedCount);
            Assert.Equal((Items / 2 - 4) * Cost, result.RemovedBytes);
            Assert.Equal(4, result.Skipped);
            Assert.Equal(saved, File.ReadAllBytes(Original(1)));
            Assert.All(Enumerable.Range(0, 5), index => Assert.True(File.Exists(Original(index))));
            Assert.True(File.Exists(Original(Items - 1)));
            Assert.False((await service.ApplyAsync(preview, [DiskCategory.Thumbnails], true, default)).Complete);
            await firstRestart.FlushUsageAsync();
        }
        var after = Directory.GetFiles(paths.ThumbnailCacheDirectory).Sum(file => new FileInfo(file).Length);
        Assert.Equal(before - applied.Rows.Single().RemovedBytes, after);
        using var secondRestart = Open();
        using var latest = await secondRestart.GetAsync(Url(Items - 1));
        Assert.NotNull(latest);
        var reopened = await new DiskSpaceService(paths, secondRestart, null).InspectAsync(default);
        Assert.Equal(after, Row(reopened, DiskCategory.Thumbnails).Bytes);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            images = Items, fillMs = fill.TotalMilliseconds, writtenBytes = before, indexScans = initial.InventoryCount,
            reviewMs = preview.Elapsed.TotalMilliseconds, applyMs = applied.Elapsed.TotalMilliseconds,
            logicalBefore = before, planned = applied.Rows.Single().CandidateBytes,
            removed = applied.Rows.Single().RemovedBytes, retained = after, applied.FreeSpaceChangeBytes,
            allocatedProcessBytes = GC.GetTotalAllocatedBytes(precise: true) - allocated
        }));
    }

    [Fact]
    public async Task Data04KeepsRecentMemoryHitAfterOrderlyShutdownAndProtectsDisplayedAndNotificationBytes()
    {
        paths.EnsureCreated();
        var budget = 8192L;
        var log = new NullAppLogger();
        var owner = new ThumbnailRetention(paths, log, () => budget);
        using var offline = new HttpClient(new Offline());
        owner.Store(Key(1), Image, default);
        owner.Store(Key(2), Image, default);
        using (var cache = new ThumbnailCacheService(paths, log, client: offline, diskBudgetBytes: () => budget))
        {
            using var image1 = await cache.GetAsync(Url(1));
            using var image2 = await cache.GetAsync(Url(2));
            using var hot = await cache.GetAsync(Url(1));
            Assert.NotNull(hot);
            // Force a deterministic older fallback so the flush must publish the RAM hit.
            File.SetLastWriteTimeUtc(Original(1), DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(Original(2), DateTime.UtcNow.AddDays(-1));
            await cache.FlushUsageAsync();
            Assert.True(File.GetLastWriteTimeUtc(Original(1)) > File.GetLastWriteTimeUtc(Original(2)));
        }
        budget = Cost;
        using var opened = new ThumbnailCacheService(paths, log, client: offline, diskBudgetBytes: () => budget);
        var service = new DiskSpaceService(paths, opened, null);
        var preview = await service.InspectAsync(default);
        Assert.Equal(Cost, Row(preview, DiskCategory.Thumbnails).CandidateBytes);
        await service.ApplyAsync(preview, [DiskCategory.Thumbnails], true, default);
        Assert.True(File.Exists(Original(1)));
        Assert.False(File.Exists(Original(2)));
        budget = 8192;
        var png = Assert.IsType<string>(opened.GetCachedNotificationPath(Url(1)));
        using var display = opened.PinForDisplay(Url(1));
        budget = 0;
        var protectedView = await service.InspectAsync(default);
        Assert.Equal(DiskReason.OverBudget, Row(protectedView, DiskCategory.Notifications).Reason);
        Assert.Equal(DiskReason.OverBudget, Row(protectedView, DiskCategory.Thumbnails).Reason);
        Assert.Equal(0, protectedView.Rows.Sum(row => row.CandidateBytes));
        Assert.True(File.Exists(png));
    }

    [Fact]
    public async Task Data04ScopesApprovalToOwnersAndKeepsRecoveryMediaJournalsAliasedAndForeignFiles()
    {
        paths.EnsureCreated();
        using var thumbnails = new ThumbnailCacheService(paths, new NullAppLogger());
        var service = new DiskSpaceService(paths, thumbnails, null);
        var cache = new ExpertCache(paths);
        await Stage3MCacheTests.SeedAsync(cache, Stage3MCacheTests.Older, 2);
        using (var logger = new FileAppLogger(paths.LogDirectory))
            logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Run, DiagnosticOutcome.Completed));
        var log = Assert.Single(Directory.GetFiles(paths.LogDirectory));
        var foreign = Path.Combine(paths.LogDirectory, $"MTD-events-v2-20251001-{Guid.NewGuid():N}-000001.log");
        File.WriteAllText(foreign, "other");
        foreach (var item in new[] { log, foreign }) File.SetLastWriteTimeUtc(item, DateTime.UtcNow.AddDays(-2));
        var recovery = new[] { "publications", "JsonRefresh", "Organizer", "Batch", "working-audio",
            "ProfileRestore", "Tools/.staging", "Updates", "expert-cache-work" }
            .Select(name => Path.Combine(Directory.CreateDirectory(Path.Combine(paths.RootDirectory, name)).FullName, "session.json"))
            .ToArray();
        foreach (var file in recovery) File.WriteAllText(file, "retain");
        var movie = Path.Combine(paths.RootDirectory, "movie.mp4");
        File.WriteAllText(movie, "media");
        var trace = Path.Combine(paths.RootDirectory, "performance-523.jsonl");
        File.WriteAllText(trace, "diagnostic");
        Assert.True(CreateHardLinkW(Path.Combine(paths.ToolStagingDirectory, "same"), trace, IntPtr.Zero));
        var denied = await service.InspectAsync(default);
        Assert.Equal(Enum.GetValues<DiskCategory>().Length, denied.Rows.Count);
        Assert.Equal(6 * 5, Row(denied, DiskCategory.Unfinished).Bytes);
        Assert.Equal(6 * 4, Row(denied, DiskCategory.Staging).Bytes);
        Assert.Equal(10, Row(denied, DiskCategory.Diagnostics).Bytes);
        Assert.Equal(2, Row(denied, DiskCategory.Cache).CandidateCount);
        Assert.Equal(new FileInfo(log).Length, Row(denied, DiskCategory.Logs).CandidateBytes);
        var refused = await service.ApplyAsync(denied, [DiskCategory.Logs], false, default);
        Assert.Equal(DiskReason.Unconfirmed, Assert.Single(refused.Rows).Reason);
        Assert.False((await service.ApplyAsync(denied, [DiskCategory.Logs], true, default)).Complete);
        Assert.True(File.Exists(log));
        var chosen = await service.InspectAsync(default);
        var cleaned = await service.ApplyAsync(chosen, [DiskCategory.Logs], true, default);
        Assert.Equal(1, Assert.Single(cleaned.Rows).RemovedCount);
        Assert.False(File.Exists(log));
        var pending = await service.InspectAsync(default);
        using (await cache.BeginUseAsync(Stage3MCacheTests.Older, default))
        {
            var busy = await service.ApplyAsync(pending, [DiskCategory.Cache], true, default);
            Assert.Equal(DiskReason.Busy, Assert.Single(busy.Rows).Reason);
        }
        var remaining = await service.InspectAsync(default);
        var result = await service.ApplyAsync(remaining, [DiskCategory.Cache], true, default);
        Assert.Equal(2, Assert.Single(result.Rows).RemovedCount);
        Assert.Equal(Row(remaining, DiskCategory.Cache).CandidateBytes, result.Rows.Single().RemovedBytes);
        Assert.All(recovery, file => Assert.Equal("retain", File.ReadAllText(file)));
        Assert.Equal("other", File.ReadAllText(foreign));
        Assert.Equal("media", File.ReadAllText(movie));
        Assert.Equal("diagnostic", File.ReadAllText(trace));
    }

    [Fact]
    public async Task Data04BackupOwnerKeepsLastVerifiedCopyWhenNewerBackupChangesAfterReview()
    {
        paths.EnsureCreated();
        using var backups = new ProfileBackupService(paths);
        var options = new ProfileBackupOptions(Path.Combine(paths.RootDirectory, "Backups"), ProfileCategory.Presets);
        var one = await backups.CreateAsync(options);
        var two = await backups.CreateAsync(options);
        using var thumbnails = new ThumbnailCacheService(paths, new NullAppLogger());
        var service = new DiskSpaceService(paths, thumbnails, null);
        var review = await service.InspectAsync(default);
        var row = Row(review, DiskCategory.Backups);
        Assert.Equal(2, row.Count);
        Assert.Equal(one.Bytes + two.Bytes, row.Bytes);
        Assert.Equal(one.Bytes, row.CandidateBytes);
        Assert.Equal(1, row.CandidateCount);
        var held = Path.Combine(paths.RootDirectory, "verified");
        File.Move(two.Path, held);
        var refused = await service.ApplyAsync(review, [DiskCategory.Backups], true, default);
        Assert.Equal(0, Assert.Single(refused.Rows).RemovedBytes);
        Assert.True(File.Exists(one.Path));
        File.Move(held, two.Path);
        var approved = await service.InspectAsync(default);
        var result = await service.ApplyAsync(approved, [DiskCategory.Backups], true, default);
        Assert.Equal(one.Bytes, Assert.Single(result.Rows).RemovedBytes);
        Assert.False(File.Exists(one.Path));
        Assert.True(File.Exists(two.Path));
        var remaining = Row(await service.InspectAsync(default), DiskCategory.Backups);
        Assert.Equal(1, remaining.Count);
        Assert.Equal(0, remaining.CandidateCount);
    }

    [Fact]
    public async Task Data04CancelsBeforeMutationAndRejectsAnUnchangedStoreMovedToAReplacementProfile()
    {
        var profile = AppPaths.Create(Path.Combine(paths.RootDirectory, "profile"));
        profile.EnsureCreated();
        long budget = Cost;
        var owner = new ThumbnailRetention(profile, new NullAppLogger(), () => budget);
        owner.Store(Key(1), Image, default);
        budget = 0;
        using var thumbnails = new ThumbnailCacheService(profile, new NullAppLogger(), diskBudgetBytes: () => budget);
        var service = new DiskSpaceService(profile, thumbnails, null);
        var initial = await service.InspectAsync(default);
        Assert.Equal(Cost, Row(initial, DiskCategory.Thumbnails).CandidateBytes);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.InspectAsync(cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ApplyAsync(initial, [DiskCategory.Thumbnails], true, cancelled.Token));
        Assert.True(File.Exists(owner.OriginalPath(Key(1))));
        var approved = await service.InspectAsync(default);
        var priorRoot = Path.Combine(paths.RootDirectory, "prior");
        Directory.Move(profile.RootDirectory, priorRoot);
        Directory.CreateDirectory(profile.RootDirectory);
        Directory.Move(Path.Combine(priorRoot, "thumbnails"), profile.ThumbnailCacheDirectory);
        var result = await service.ApplyAsync(approved, [DiskCategory.Thumbnails], true, default);
        Assert.Equal(DiskReason.Changed, Assert.Single(result.Rows).Reason);
        Assert.True(File.Exists(owner.OriginalPath(Key(1))));
    }

    [Fact]
    public async Task Data04DoesNotDeleteTouchedCacheOrRewrittenLogWithOriginalLengthAndTime()
    {
        paths.EnsureCreated();
        using var thumbnails = new ThumbnailCacheService(paths, new NullAppLogger());
        var service = new DiskSpaceService(paths, thumbnails, null);
        var cache = new ExpertCache(paths);
        await Stage3MCacheTests.SeedAsync(cache, Stage3MCacheTests.Older, 1);
        var folder = Path.Combine(paths.RootDirectory, "expert-cache", Stage3MCacheTests.Older.RuntimeSha256);
        var entry = Assert.Single(Directory.GetFiles(folder, "*.entry"));
        using (var logger = new FileAppLogger(paths.LogDirectory))
            logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Run, DiagnosticOutcome.Completed));
        var log = Assert.Single(Directory.GetFiles(paths.LogDirectory));
        var age = DateTime.UtcNow.AddDays(-2);
        File.SetLastWriteTimeUtc(log, age);
        var approved = await service.InspectAsync(default);
        Assert.Equal(1, Row(approved, DiskCategory.Logs).CandidateCount);
        Assert.Equal(1, Row(approved, DiskCategory.Cache).CandidateCount);
        File.SetLastWriteTimeUtc(entry, age);
        var prior = File.ReadAllBytes(log);
        prior[0] = (byte)'?';
        File.WriteAllBytes(log, prior);
        File.SetLastWriteTimeUtc(log, age);
        var applied = await service.ApplyAsync(approved, [DiskCategory.Logs, DiskCategory.Cache], true, default);
        Assert.Equal(2, applied.Rows.Count);
        Assert.All(applied.Rows, row =>
        {
            Assert.Equal(0, row.RemovedBytes);
            Assert.Equal(DiskReason.Changed, row.Reason);
        });
        Assert.Equal(prior, File.ReadAllBytes(log));
        Assert.True(File.Exists(entry));
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new InvalidOperationException("No network access");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);
    public void Dispose() => Directory.Delete(paths.RootDirectory, recursive: true);
}
