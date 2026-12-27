using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3MCacheTests(ITestOutputHelper output) : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("mtd-3m-");
    internal static readonly ExpertCacheScope Older = Scope("2026.12.06"), Newer = Scope("2026.12.12");
    private static ExpertCacheScope Scope(string version) =>
        new(version, YtDlpReviewedReleases.Windows.Single(release => release.Version == version).Sha256);

    [Fact]
    [Trait("Fixture", "Stage3M")]
    public async Task ReopenKeepsVerifiedEntriesSeparateFromAnotherRuntimeAndUnknownScratch()
    {
        var (cache, _) = Open();
        using var bounded = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using (var use = await cache.BeginUseAsync(Older, bounded.Token))
        {
            WriteCandidate(use, Older, 1, signal: true);
            WriteCandidate(use, Older, 2, signal: false);
            await use.CommitAsync(bounded.Token);
        }
        var persisted = Open().Cache;
        var preview = await persisted.InspectAsync(Older, bounded.Token);
        Assert.Single(preview.Plan!.Approved);
        var other = await persisted.InspectAsync(Newer, bounded.Token);
        Assert.Empty(other.Rows);
        using (var use = await persisted.BeginUseAsync(Older, bounded.Token))
        {
            Assert.EndsWith("sample1.json", Assert.Single(Directory.GetFiles(use.DirectoryPath, "*.json", SearchOption.AllDirectories)));
        }
        using var fresh = await persisted.BeginUseAsync(Newer, bounded.Token);
        Assert.Empty(Directory.GetFileSystemEntries(fresh.DirectoryPath));
    }

    [Fact]
    [Trait("Fixture", "Stage3M")]
    public async Task PlanRemovesOnlyTwoUnchangedEntriesAndRejectsItsSecondUse()
    {
        var (cache, profile) = Open();
        await SeedAsync(cache, Older, 3);
        var bucket = Bucket(profile, Older);
        var old = Path.Combine(bucket, "foreign.keep");
        var late = Path.Combine(bucket, "new.keep");
        var outside = Path.Combine(root.FullName, "outside.keep");
        await File.WriteAllTextAsync(old, "foreign");
        var snapshot = await cache.InspectAsync(Older, default);
        Assert.Equal(3, snapshot.Plan!.Approved.Count);
        Assert.Single(snapshot.Rows, row => row.State == ExpertCacheEntryState.Unowned);
        var replaced = FileFor(profile, Older, snapshot.Plan.Approved[0].Entry.Key);
        var oldLength = checked((int)new FileInfo(replaced).Length);
        var movedOriginal = Path.Combine(root.FullName, "moved-original");
        File.Move(replaced, movedOriginal);
        await File.WriteAllBytesAsync(replaced, Enumerable.Repeat((byte)0x3f, oldLength).ToArray());
        await File.WriteAllTextAsync(late, "created after preview");
        await File.WriteAllTextAsync(outside, "unrelated");
        var controls = new[] { replaced, old, late, outside, movedOriginal };
        var hashes = controls.Select(Digest).ToArray();
        var result = await cache.ClearAsync(snapshot.Plan, default);
        Assert.Equal(ExpertCacheState.Ready, result.State);
        Assert.Equal(2, result.Rows.Count(row => row.State == ExpertCacheEntryState.Removed));
        Assert.Single(result.Rows, row => row.State == ExpertCacheEntryState.Changed);
        Assert.Equal(hashes, controls.Select(Digest));
        Assert.Equal(ExpertCacheState.Unsafe, (await cache.ClearAsync(snapshot.Plan, default)).State);
        var after = await cache.InspectAsync(Older, default);
        Assert.Null(after.Plan);
        Assert.Single(after.Rows, row => row.State == ExpertCacheEntryState.Changed);
        Assert.Equal(2, after.Rows.Count(row => row.State == ExpertCacheEntryState.Unowned));
        output.WriteLine($"before={snapshot.Plan.Approved.Count} files, {snapshot.Plan.Approved.Sum(row => row.Entry.Bytes)} bytes; removed={result.Rows.Count(row => row.State == ExpertCacheEntryState.Removed)} files, {result.Rows.Where(row => row.State == ExpertCacheEntryState.Removed).Sum(row => row.Bytes)} bytes; after=0 verified files; retained={Directory.GetFiles(bucket).Length} files, {Directory.GetFiles(bucket).Sum(path => new FileInfo(path).Length)} bytes");
        using var use = await cache.BeginUseAsync(Older, default);
        Assert.Empty(Directory.GetFiles(use.DirectoryPath, "*", SearchOption.AllDirectories));
        WriteCandidate(use, Older, 4, signal: true);
        await use.CommitAsync(default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Fixture", "Stage3M")]
    public async Task FolderReplacementOrBadManifestVetoesCleanup(bool replaceFolder)
    {
        var (cache, profile) = Open();
        await SeedAsync(cache, Older, 2);
        var before = (await cache.InspectAsync(Older, default)).Plan!;
        var bucket = Bucket(profile, Older);
        var original = Directory.GetFiles(bucket).Select(Digest).Order().ToArray();
        string actual;
        if (replaceFolder)
        {
            actual = Path.Combine(root.FullName, "old-cache");
            Directory.Move(bucket, actual);
            Directory.CreateDirectory(bucket);
            foreach (var file in Directory.GetFiles(actual)) File.Copy(file, Path.Combine(bucket, Path.GetFileName(file)));
        }
        else
        {
            actual = bucket;
            await File.WriteAllTextAsync(Path.Combine(profile.RootDirectory, "expert-cache-state", Older.RuntimeSha256 + ".json"), "{broken");
        }
        Assert.Equal(ExpertCacheState.Unsafe, (await cache.ClearAsync(before, default)).State);
        Assert.Equal(original, Directory.GetFiles(actual).Select(Digest).Order());
        Assert.Equal(original, Directory.GetFiles(bucket).Select(Digest).Order());
        Assert.Equal(ExpertCacheState.Unsafe, (await Open().Cache.InspectAsync(Older, default)).State);
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.BeginUseAsync(Older, default));
    }

    [Fact]
    [Trait("Fixture", "Stage3M")]
    public async Task HardLinkCreationAfterReviewPreventsRemoval()
    {
        var (cache, profile) = Open();
        await SeedAsync(cache, Older, 1);
        var plan = (await cache.InspectAsync(Older, default)).Plan!;
        var original = FileFor(profile, Older, plan.Approved[0].Entry.Key);
        var alias = Path.Combine(root.FullName, "hardlink.keep");
        Assert.True(CreateHardLinkW(alias, original, IntPtr.Zero), $"Win32 {Marshal.GetLastWin32Error()}");
        var originalHash = Digest(original);
        var result = await cache.ClearAsync(plan, default);
        Assert.Equal(ExpertCacheEntryState.Changed, Assert.Single(result.Rows).State);
        Assert.Equal(originalHash, Digest(original));
        Assert.Equal(originalHash, Digest(alias));
    }

    [Fact]
    [Trait("Fixture", "Stage3M")]
    public async Task LowSpaceCancellationAndDeniedDeletePreserveVerifiedFiles()
    {
        var limit = new SpaceProbe();
        var (cache, profile) = Open(limit);
        await SeedAsync(cache, Older, 2);
        limit.Bytes = 0;
        Assert.Equal("Storage.LowSpace", (await Assert.ThrowsAsync<IOException>(() => cache.BeginUseAsync(Older, default))).Message);
        limit.Bytes = long.MaxValue;
        var snapshot = await cache.InspectAsync(Older, default);
        var contents = Directory.GetFiles(Bucket(profile, Older)).Select(Digest).Order().ToArray();
        Assert.All((await cache.ClearAsync(snapshot.Plan!, new CancellationToken(true))).Rows,
            row => Assert.Equal(ExpertCacheEntryState.Cancelled, row.State));
        Assert.Equal(contents, Directory.GetFiles(Bucket(profile, Older)).Select(Digest).Order());

        var directory = new DirectoryInfo(Bucket(profile, Older));
        var file = new FileInfo(FileFor(profile, Older, snapshot.Plan!.Approved[0].Entry.Key));
        using var user = WindowsIdentity.GetCurrent();
        var folderAcl = directory.GetAccessControl();
        var fileAcl = file.GetAccessControl();
        var denyFolder = new FileSystemAccessRule(user.User!, FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.CreateFiles,
            AccessControlType.Deny);
        var denyFile = new FileSystemAccessRule(user.User!, FileSystemRights.Delete, AccessControlType.Deny);
        folderAcl.AddAccessRule(denyFolder);
        directory.SetAccessControl(folderAcl);
        fileAcl.AddAccessRule(denyFile);
        file.SetAccessControl(fileAcl);
        try
        {
            var second = (await cache.InspectAsync(Older, default)).Plan!;
            var results = await cache.ClearAsync(second, default);
            Assert.Equal(ExpertCacheEntryState.Unavailable, results.Rows[0].State);
            Assert.Equal(ExpertCacheEntryState.Removed, results.Rows[1].State);
            Assert.True(file.Exists);
        }
        finally
        {
            fileAcl.RemoveAccessRuleSpecific(denyFile);
            file.SetAccessControl(fileAcl);
            folderAcl.RemoveAccessRuleSpecific(denyFolder);
            directory.SetAccessControl(folderAcl);
        }
        var retry = (await cache.InspectAsync(Older, default)).Plan!;
        Assert.Equal(ExpertCacheEntryState.Removed, Assert.Single((await cache.ClearAsync(retry, default)).Rows).State);
        using (var use = await cache.BeginUseAsync(Older, default))
        {
            WriteCandidate(use, Older, 3, signal: true);
            folderAcl.AddAccessRule(denyFolder);
            directory.SetAccessControl(folderAcl);
            try { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => use.CommitAsync(default)); }
            finally
            {
                folderAcl.RemoveAccessRuleSpecific(denyFolder);
                directory.SetAccessControl(folderAcl);
            }
        }
        Assert.Empty((await cache.InspectAsync(Older, default)).Rows);
    }

    [Theory]
    [InlineData("--cache-dir folder")]
    [InlineData("--cache-dir=folder")]
    [InlineData("--cache-di=folder")]
    [InlineData("--rm-cache-dir")]
    [InlineData("--rm-cache-di")]
    [Trait("Fixture", "Stage3M")]
    public async Task RejectsRawCacheControlInCliConfigAndOrdinaryExtraArguments(string arguments)
    {
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(arguments));
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(arguments));
        var config = Path.Combine(root.FullName, "blocked.conf");
        await File.WriteAllTextAsync(config, arguments);
        await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, "--help", default));
    }

    [Fact]
    [Trait("Fixture", "Stage3M")]
    public async Task ExplicitOptOutAndConfigAliasRemainAuthoritative()
    {
        const string command = "--print id -- https://example.test/clip.mp4";
        var routine = YtDlpExpertService.Prepare(command);
        Assert.False(routine.UsesPrivateCache(false));
        Assert.True(routine.UsesPrivateCache(true));
        Assert.False(YtDlpExpertService.Prepare("--help").UsesPrivateCache(true));
        Assert.False(YtDlpExpertService.Prepare("--no-cache-dir " + command).UsesPrivateCache(true));
        var config = Path.Combine(root.FullName, "optout.conf");
        await File.WriteAllTextAsync(config, "--alias --mtd-no-cache --no-cache-dir\n--mtd-no-cache");
        var reviewed = await YtDlpExpertConfiguration.PrepareAsync(config, command, default);
        Assert.False(reviewed.Command.UsesPrivateCache(true));
        Assert.Single(reviewed.Command.Arguments, argument => argument == "--no-cache-dir");
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare("--no-cache-dir=yes " + command));
    }

    [Theory]
    [InlineData("hold")]
    [InlineData("cut")]
    [Trait("Fixture", "Stage3MProcess")]
    public async Task AnotherProcessOwnsTheGateAndInterruptedCleanupRequiresFreshConsent(string scenario)
    {
        var (cache, profile) = Open();
        await SeedAsync(cache, Older, 3);
        var approved = RequireProcessPlan(await cache.InspectAsync(Older, default), interrupted: false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ModernTubeDownloader.Tests.exe"))
        {
            ArgumentList = { "--stage3m-cache-child", profile.RootDirectory, scenario },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true
        })!;
        try
        {
            Assert.Equal(scenario, await child.StandardOutput.ReadLineAsync(deadline.Token));
            Assert.Equal(ExpertCacheState.Busy, (await cache.InspectAsync(Older, default)).State);
            Assert.Equal(ExpertCacheState.Busy, (await cache.ClearAsync(approved, default)).State);
            await Assert.ThrowsAnyAsync<IOException>(() => cache.BeginUseAsync(Older, default));
            // Observe the existing exclusive gate while the child still owns it.
            // Process exit alone does not establish that the gate is available.
            var released = WaitForGateReleaseAsync(profile, deadline.Token);
            Assert.False(released.IsCompleted);
            if (scenario == "hold") await child.StandardInput.WriteLineAsync("end");
            else child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(deadline.Token);
            await released;
            if (scenario == "hold") Assert.Equal(0, child.ExitCode);
            else Assert.NotEqual(4, child.ExitCode); // Normal completion of ClearAsync.

            var first = await Open().Cache.InspectAsync(Older, default);
            RequireProcessPlan(first, scenario == "cut");
            Assert.Equal(approved.Approved.Select(pair => (Guid?)pair.Entry.Key), first.Rows.Select(row => row.Receipt));
            var second = await Open().Cache.InspectAsync(Older, default);
            var fresh = RequireProcessPlan(second, scenario == "cut");
            Assert.Equal(first.Rows, second.Rows);
            Assert.Equal(ExpertCacheState.Unsafe, (await cache.ClearAsync(approved, default)).State);
            var result = await cache.ClearAsync(fresh, default);
            Assert.Equal(ExpertCacheState.Ready, result.State);
            Assert.Equal(fresh.Approved.Count, result.Rows.Count);
            Assert.All(result.Rows, row => Assert.Equal(ExpertCacheEntryState.Removed, row.State));
        }
        finally { if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); } }
    }

    private static ExpertCache.ClearPlan RequireProcessPlan(ExpertCacheReview review, bool interrupted)
    {
        Assert.Equal(ExpertCacheState.Ready, review.State);
        Assert.Equal(3, review.Rows.Count);
        Assert.Equal(interrupted ? ExpertCacheEntryState.Missing : ExpertCacheEntryState.Approved, review.Rows[0].State);
        Assert.All(review.Rows.Skip(1), row => Assert.Equal(ExpertCacheEntryState.Approved, row.State));
        Assert.NotNull(review.Plan);
        Assert.Equal(interrupted ? 2 : 3, review.Plan.Approved.Count);
        return review.Plan;
    }

    private static async Task WaitForGateReleaseAsync(AppPaths profile, CancellationToken token)
    {
        var path = Path.Combine(profile.RootDirectory, ".expert-operation.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var gate = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return;
            }
            catch (IOException error) when (error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021))
            {
                // Only a sharing/lock violation is a wait condition. Never repeat a review or a deletion.
                await Task.Delay(10, token);
            }
        }
    }

    internal static async Task<int> ChildAsync(string profile, string mode)
    {
        if (mode is not ("hold" or "cut")) return 2;
        var cache = new ExpertCache(AppPaths.Create(profile));
        if (mode == "hold")
        {
            using var storage = await cache.BeginUseAsync(Older, default);
            Console.WriteLine(mode);
            Console.Out.Flush();
            return await Console.In.ReadLineAsync() == "end" ? 0 : 3;
        }
        var plan = RequireProcessPlan(await cache.InspectAsync(Older, default), interrupted: false);
        ExpertCache.CacheEntryRemoved = () =>
        {
            Console.WriteLine(mode);
            Console.Out.Flush();
            Console.In.ReadLine();
        };
        await cache.ClearAsync(plan, default);
        return 4;
    }

    internal static async Task SeedAsync(ExpertCache cache, ExpertCacheScope scope, int entries)
    {
        using var use = await cache.BeginUseAsync(scope, default);
        for (var index = 1; index <= entries; index++) WriteCandidate(use, scope, index, signal: true);
        await use.CommitAsync(default);
    }

    private static void WriteCandidate(ExpertCache.Use use, ExpertCacheScope scope, int index, bool signal)
    {
        var folder = Directory.CreateDirectory(Path.Combine(use.DirectoryPath, "youtube-sigfuncs")).FullName;
        File.WriteAllText(Path.Combine(folder, $"sample{index}.json"),
            JsonSerializer.Serialize(new Dictionary<string, object> { ["yt-dlp_version"] = scope.Version, ["data"] = new[] { index, 0 } }));
        if (signal) use.Observe($"[debug] Saving youtube-sigfuncs.sample{index} to cache");
    }

    private (ExpertCache Cache, AppPaths Profile) Open(IQueueStorageProbe? space = null)
    {
        var profile = AppPaths.Create(Path.Combine(root.FullName, "profile"));
        profile.EnsureCreated();
        return (new ExpertCache(profile, space), profile);
    }

    private static string Bucket(AppPaths profile, ExpertCacheScope scope) =>
        Path.Combine(profile.RootDirectory, "expert-cache", scope.RuntimeSha256);

    private static string FileFor(AppPaths profile, ExpertCacheScope scope, Guid receipt) =>
        Path.Combine(Bucket(profile, scope), receipt.ToString("N") + ".entry");

    private static string Digest(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
    public void Dispose() => root.Delete(recursive: true);

    private sealed class SpaceProbe : IQueueStorageProbe
    {
        internal long Bytes = long.MaxValue;
        public long? AvailableBytes(string directory) => Bytes;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);
}
