using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed class ThumbnailRetentionTests(ITestOutputHelper output) : IDisposable
{
    private static readonly byte[] Image = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private static readonly long Cost = ThumbnailRetention.HeaderBytes + Image.Length;
    private readonly AppPaths paths = AppPaths.Create(Directory.CreateTempSubdirectory("mtd-thumbnail-retention-").FullName);
    private string Folder => paths.ThumbnailCacheDirectory;
    private static string Url(int number) => $"https://fixture.invalid/{number}?signed=synthetic";
    private static string Key(int number) => ThumbnailRetention.Key(Url(number));
    private string Original(int number) => Path.Combine(Folder, Key(number) + ".mtd-thumb");

    [Theory]
    [InlineData("{}", 256)]
    [InlineData("{\"thumbnailDiskBudgetMiB\":-1}", 0)]
    [InlineData("{\"thumbnailDiskBudgetMiB\":0}", 0)]
    [InlineData("{\"thumbnailDiskBudgetMiB\":37}", 37)]
    [InlineData("{\"thumbnailDiskBudgetMiB\":2147483647}", 4096)]
    public async Task BudgetMigratesAndNormalizesAtLoadAndSaveWithoutRewritingTheInput(string json, int expected)
    {
        await File.WriteAllTextAsync(paths.SettingsFile, json);
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        Assert.False(settings.LoadFailed);
        Assert.Equal(expected, settings.Current.ThumbnailDiskBudgetMiB);
        Assert.Equal(json, await File.ReadAllTextAsync(paths.SettingsFile));
        await settings.SaveAsync();
        await settings.LoadAsync();
        Assert.Equal(expected, settings.Current.ThumbnailDiskBudgetMiB);
        settings.Current.ThumbnailDiskBudgetMiB = int.MaxValue;
        await settings.SaveAsync();
        Assert.Equal(4096, settings.Current.ThumbnailDiskBudgetMiB);
    }

    [Fact]
    public async Task ApplicationUsesLiveBudgetAndRefusesStaleReviewAfterPolicyChange()
    {
        await File.WriteAllTextAsync(paths.SettingsFile, "{\"thumbnailDiskBudgetMiB\":0}");
        using var thumbnails = new HttpClient(new Handler());
        using var app = AppServices.CreateCore(paths, new HttpClient(new Handler { Offline = true }),
            null, null, null, true, "1.5.0", thumbnailClient: thumbnails);
        try
        {
            using var memoryOnly = await app.Thumbnails.GetAsync(Url(1));
            Assert.NotNull(memoryOnly);
            Assert.Empty(Directory.GetFiles(Folder));
            app.Settings.Current.ThumbnailDiskBudgetMiB = 4096;
            await app.Settings.SaveAsync();
            using var persisted = await app.Thumbnails.GetAsync(Url(2));
            Assert.NotNull(persisted);
            Assert.True(File.Exists(Original(2)));
            Assert.Equal(4_294_967_296L, (await app.Thumbnails.InspectDiskAsync()).Stats.BudgetBytes);
            app.Settings.Current.ThumbnailDiskBudgetMiB = 0;
            var zero = await app.Thumbnails.InspectDiskAsync();
            Assert.Equal(Cost, zero.Stats.CandidateBytes);
            app.Settings.Current.ThumbnailDiskBudgetMiB = 1;
            Assert.False((await app.Thumbnails.ApplyRetentionAsync(zero)).Complete);
            Assert.True(File.Exists(Original(2)));
            app.Settings.Current.DownloadThumbnail = false;
            Assert.Null(await app.Thumbnails.GetAsync(Url(2)));
            Assert.Null(app.Thumbnails.GetCachedNotificationPath(Url(2)));
        }
        finally { await app.ShutdownAsync(); }
    }

    [Fact]
    public async Task RecentHitSurvivesAnotherAdmissionAndOfflineRestartWithTwoEntryBudget()
    {
        var source = new Handler();
        using var client = new HttpClient(source);
        ThumbnailCacheService Open() => new(paths, new NullAppLogger(), client: client, diskBudgetBytes: () => 2 * Cost);
        using (var first = Open())
        {
            using var a = await first.GetAsync(Url(1));
            using var b = await first.GetAsync(Url(2));
            Assert.NotNull(a);
            Assert.NotNull(b);
        }
        File.SetLastWriteTimeUtc(Original(1), DateTime.UtcNow.AddDays(-3));
        File.SetLastWriteTimeUtc(Original(2), DateTime.UtcNow.AddDays(-2));
        using (var second = Open())
        {
            using var hit = await second.GetAsync(Url(1));
            using var added = await second.GetAsync(Url(3));
            Assert.NotNull(hit);
            Assert.NotNull(added);
            Assert.Equal(3, source.Calls);
            Assert.False(File.Exists(Original(2)));
            Assert.Equal(2 * Cost, (await second.InspectDiskAsync()).Stats.StoredBytes);
        }
        source.Offline = true;
        using var reopened = Open();
        using var original = await reopened.GetAsync(Url(1));
        using var recent = await reopened.GetAsync(Url(3));
        Assert.NotNull(original);
        Assert.NotNull(recent);
        Assert.Equal(3, source.Calls);
    }

    [Fact]
    public async Task NotificationIsPinnedAcrossRestartAndBudgetReductionAndNeverOverwritesAnExistingFile()
    {
        long budget = 8192;
        var source = new Handler();
        using var client = new HttpClient(source);
        ThumbnailCacheService Open() => new(paths, new NullAppLogger(), client: client, diskBudgetBytes: () => budget);
        string path;
        using (var cache = Open())
        {
            using var image = await cache.GetAsync(Url(1));
            using var image2 = await cache.GetAsync(Url(2));
            using var image3 = await cache.GetAsync(Url(3));
            path = Assert.IsType<string>(cache.GetCachedNotificationPath(Url(1)));
            var collision = Path.Combine(Folder, Key(2) + ".notification.png");
            File.WriteAllText(collision, "foreign");
            Assert.Null(cache.GetCachedNotificationPath(Url(2)));
            Assert.Equal("foreign", File.ReadAllText(collision));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddYears(-1));
        }
        var original = File.ReadAllBytes(path);
        using var reopened = Open();
        budget = 4 * original.Length;
        Assert.Null(reopened.GetCachedNotificationPath(Url(3)));
        budget = 1;
        var plan = await reopened.InspectDiskAsync();
        Assert.Equal(3 * Cost, plan.Stats.CandidateBytes);
        var result = await reopened.ApplyRetentionAsync(plan);
        Assert.Equal(3 * Cost, result.ReclaimedBytes);
        Assert.Equal(result.NotificationBytes, result.StoredBytes);
        Assert.Equal(3 + plan.Stats.NotificationCount, plan.Stats.StoredCount);
        Assert.True(result.NotificationCount > 0);
        Assert.Equal(plan.Stats.NotificationCount, result.NotificationCount);
        Assert.Equal(result.NotificationCount, result.StoredCount);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(path, reopened.GetCachedNotificationPath(Url(1)));
        Assert.Equal(3, source.Calls);
    }

    [Fact]
    public void NotificationRechecksTheReducedPoolImmediatelyBeforeRename()
    {
        paths.EnsureCreated();
        long budget = Image.Length * 4;
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), () => budget)
        {
            BeforePublish = () => budget--
        };
        Assert.False(owner.StoreNotification(Key(1), Image));
        Assert.Equal(Image.Length * 4 - 1, budget);
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task DryRunPreservesLegacyUnknownTemporaryAndCorruptDataAndRechecksReadersIdentityLinksAndContent()
    {
        long budget = 8192;
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), () => budget);
        for (var i = 1; i <= 7; i++) owner.Store(Key(i), Image, default);
        File.WriteAllBytes(Path.Combine(Folder, Key(8) + ".img"), Image);
        File.WriteAllBytes(Original(9), File.ReadAllBytes(Original(2)));
        File.WriteAllText(Path.Combine(Folder, "user.txt"), "mine");
        File.WriteAllText(Path.Combine(Folder, ".active.tmp"), "writing");
        File.WriteAllBytes(Original(7), [1, 2, 3]);
        var nested = Directory.CreateDirectory(Path.Combine(Folder, "subdirectory"));
        File.WriteAllText(Path.Combine(nested.FullName, "private"), "mine");
        budget = 0;
        var review = await owner.InspectAsync(default);
        Assert.Equal(6 * Cost, review.Stats.CandidateBytes);
        Assert.True(review.Stats.UnmanagedBytes > Image.Length);
        Assert.True(review.Stats.UnmanagedCount >= 3);
        Assert.Equal(11, review.Stats.StoredCount + review.Stats.UnmanagedCount);
        Assert.Equal(11, Directory.GetFiles(Folder).Length);

        using var active = File.Open(Original(1), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var replaced = File.ReadAllBytes(Original(2));
        File.Move(Original(2), Path.Combine(paths.RootDirectory, "original"));
        File.WriteAllBytes(Original(2), replaced);
        var changed = File.ReadAllBytes(Original(3));
        changed[^1] ^= 0x7f;
        File.WriteAllBytes(Original(3), changed);
        var alias = Path.Combine(paths.RootDirectory, "alias");
        Assert.True(CreateHardLinkW(alias, Original(4), IntPtr.Zero));
        File.SetLastWriteTimeUtc(Original(5), DateTime.UtcNow.AddDays(1));
        var result = await owner.ApplyAsync(review, default);
        Assert.Equal(Cost, result.ReclaimedBytes);
        Assert.Equal(1, result.ReclaimedCount);
        Assert.False(File.Exists(Original(6)));
        Assert.Equal(10, Directory.GetFiles(Folder).Length);
        Assert.Equal(changed, File.ReadAllBytes(Original(3)));
        Assert.Equal(replaced, File.ReadAllBytes(Original(2)));
        Assert.True(File.Exists(alias));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(nested.FullName, "private")));
        Assert.False((await owner.ApplyAsync(review, default)).Complete);
    }

    [Fact]
    public async Task CorruptReceiptDoesNotAuthorizeOverwriteAndRepairIsReusedOffline()
    {
        var source = new Handler();
        using var client = new HttpClient(source);
        ThumbnailCacheService Open() => new(paths, new NullAppLogger(), client: client);
        using (var first = Open())
        using (var image = await first.GetAsync(Url(1))) Assert.NotNull(image);
        var bytes = File.ReadAllBytes(Original(1));
        bytes[^1] ^= 1;
        File.WriteAllBytes(Original(1), bytes);
        using (var second = Open())
        using (var image = await second.GetAsync(Url(1))) Assert.NotNull(image);
        source.Offline = true;
        using var third = Open();
        using var hit = await third.GetAsync(Url(1));
        Assert.NotNull(hit);
        Assert.Equal(2, source.Calls);
        Assert.Equal(bytes, File.ReadAllBytes(Original(1)));
    }

    [Fact]
    public async Task LateDiskFullAndCancellationRemoveOnlyTheCurrentStagingFile()
    {
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), () => Cost);
        owner.Store(Key(1), Image, default);
        var previous = File.ReadAllBytes(Original(1));
        var scratch = Path.Combine(Folder, "other.tmp");
        File.WriteAllText(scratch, "other");
        using var cancellation = new CancellationTokenSource();
        var full = new ThumbnailRetention(paths, new NullAppLogger(), () => Cost)
        {
            BeforePublish = () => throw new IOException("Synthetic disk full", unchecked((int)0x80070070))
        };
        full.Store(Key(2), Image, default);
        var cancelled = new ThumbnailRetention(paths, new NullAppLogger(), () => Cost)
        {
            BeforePublish = cancellation.Cancel
        };
        Assert.Throws<OperationCanceledException>(() => cancelled.Store(Key(3), Image, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.InspectAsync(cancellation.Token));
        Assert.Equal(previous, File.ReadAllBytes(Original(1)));
        Assert.Equal(scratch, Assert.Single(Directory.GetFiles(Folder, "*.tmp")));
        Assert.Equal(2, Directory.GetFiles(Folder).Length);
    }

    [Fact]
    public async Task ActiveWriterProtectsStagingAndAReviewCannotOutliveItsService()
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), null)
        {
            BeforePublish = () =>
            {
                started.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            }
        };
        var writing = Task.Run(() => owner.Store(Key(1), Image, default));
        using var cache = new ThumbnailCacheService(paths, new NullAppLogger(), diskBudgetBytes: () => 0);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(owner.StoreNotification(Key(1), Image));
            var staged = Assert.Single(Directory.GetFiles(Folder, "*.tmp"));
            var preview = await cache.InspectDiskAsync();
            Assert.Equal(0, preview.Stats.CandidateCount);
            Assert.Equal(0, (await cache.ApplyRetentionAsync(preview)).ReclaimedCount);
            Assert.True(File.Exists(staged));
        }
        finally
        {
            release.Set();
            await writing;
        }
        var after = await cache.InspectDiskAsync();
        Assert.Equal(1, after.Stats.CandidateCount);
        cache.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => cache.ApplyRetentionAsync(after));
        Assert.True(File.Exists(Original(1)));
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
    }

    [Fact]
    public async Task ExpirationHonorsAclDenialAndRetriesWithFreshReview()
    {
        new ThumbnailRetention(paths, new NullAppLogger(), null).Store(Key(1), Image, default);
        File.SetLastWriteTimeUtc(Original(1), DateTime.UtcNow.AddDays(-31));
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), null);
        var plan = await owner.InspectAsync(default);
        Assert.Equal(Cost, plan.Stats.CandidateBytes);
        var file = new FileInfo(Original(1));
        var directory = new DirectoryInfo(Folder);
        using var user = WindowsIdentity.GetCurrent();
        var folderAcl = directory.GetAccessControl();
        var fileAcl = file.GetAccessControl();
        var denyFolder = new FileSystemAccessRule(user.User!, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        var denyFile = new FileSystemAccessRule(user.User!, FileSystemRights.Delete, AccessControlType.Deny);
        try
        {
            folderAcl.AddAccessRule(denyFolder);
            directory.SetAccessControl(folderAcl);
            fileAcl.AddAccessRule(denyFile);
            file.SetAccessControl(fileAcl);
            var denied = await owner.ApplyAsync(plan, default);
            Assert.Equal(0, denied.ReclaimedBytes);
            Assert.True(denied.SkippedCount > 0);
            Assert.True(File.Exists(Original(1)));
        }
        finally
        {
            fileAcl.RemoveAccessRuleSpecific(denyFile);
            file.SetAccessControl(fileAcl);
            folderAcl.RemoveAccessRuleSpecific(denyFolder);
            directory.SetAccessControl(folderAcl);
        }
        Assert.Equal(Cost, (await owner.ApplyAsync(await owner.InspectAsync(default), default)).ReclaimedBytes);
    }

    [Fact]
    public async Task SubstitutedCacheJunctionIsNeitherReadNorWrittenOrCleaned()
    {
        long budget = Cost;
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), () => budget);
        owner.Store(Key(1), Image, default);
        budget = 0;
        var review = await owner.InspectAsync(default);
        var target = Path.Combine(paths.RootDirectory, "unrelated");
        Directory.Move(Folder, target);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c mklink /J \"{Folder}\" \"{target}\"",
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        try
        {
            Assert.False((await owner.ApplyAsync(review, default)).Complete);
            Assert.False((await owner.InspectAsync(default)).Stats.Complete);
            budget = 2 * Cost;
            Assert.Null(owner.Read(Key(1), 1024, default));
            owner.Store(Key(2), Image, default);
            Assert.Equal(Path.GetFileName(Original(1)), Path.GetFileName(Assert.Single(Directory.GetFiles(target))));
        }
        finally { Directory.Delete(Folder); }
    }

    [Fact]
    public async Task LargeSyntheticMaintenanceRecordsMeasuredBytesAndElapsedWithoutRescanningHits()
    {
        const int count = 2048;
        var budget = Cost * count;
        var owner = new ThumbnailRetention(paths, new NullAppLogger(), () => budget);
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < count; i++) owner.Store(Key(i), Image, default);
        var fillTime = Stopwatch.GetElapsedTime(start);
        Assert.Equal(1, owner.InventoryCount);
        for (var i = 0; i < 32; i++) Assert.Equal(Image, owner.Read(Key(i), 1024, default));
        Assert.Equal(1, owner.InventoryCount);
        var before = Directory.GetFiles(Folder).Sum(path => new FileInfo(path).Length);
        Assert.Equal(budget, before);
        budget /= 2;
        var plan = await owner.InspectAsync(default);
        Assert.Equal(budget, plan.Stats.CandidateBytes);
        Assert.Equal(count / 2, plan.Stats.CandidateCount);
        Assert.Equal(count, plan.Stats.StoredCount);
        Assert.NotNull(plan.Stats.OldestCandidateUtc);
        var result = await owner.ApplyAsync(plan, default);
        var after = Directory.GetFiles(Folder).Sum(path => new FileInfo(path).Length);
        Assert.Equal(budget, after);
        Assert.Equal(before - after, result.ReclaimedBytes);
        Assert.Equal(plan.Stats.CandidateCount, result.ReclaimedCount);
        Assert.Equal(count / 2, result.StoredCount);
        Assert.Equal(after, result.StoredBytes);
        Assert.Equal(0, result.SkippedCount);
        output.WriteLine($"Synthetic originals={count} fill_ms={fillTime.TotalMilliseconds:F2} before_bytes={before} " +
            $"inspect_ms={plan.Stats.Elapsed.TotalMilliseconds:F2} apply_ms={result.Elapsed.TotalMilliseconds:F2} " +
            $"retained_bytes={after} reclaimed_bytes={result.ReclaimedBytes}");
    }

    private sealed class Handler : HttpMessageHandler
    {
        internal int Calls;
        internal bool Offline;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            if (Offline) throw new InvalidOperationException("Unexpected network request");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Image) });
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    public void Dispose() => Directory.Delete(paths.RootDirectory, recursive: true);
}
