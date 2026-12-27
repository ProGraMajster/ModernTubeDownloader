using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed partial class ProfileBackupTests(ITestOutputHelper output) : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("mtd-profile-04-").FullName;
    private const string Secret = "SYNTHETIC_SECRET_MARKER";
    private const string Source = "https://www.youtube.com/watch?v=AbC12345789";
    private static readonly NullAppLogger Log = new();
    public void Dispose() => Directory.Delete(root, true);

    private AppPaths Profile(string name)
    {
        var p = AppPaths.Create(Path.Combine(root, name));
        p.EnsureCreated();
        return p;
    }

    private async Task<ProfileBackupResult> Export(AppPaths source, ProfileCategory categories = ProfileCategory.All)
    {
        using var owner = new ProfileBackupService(source);
        return await owner.CreateAsync(new(Path.Combine(root, "store"), categories));
    }

    private static async Task Seed(AppPaths p, string language = "pl", Guid? shared = null)
    {
        var extension = new Dictionary<string, JsonElement>
        {
            ["nested"] = JsonSerializer.SerializeToElement(new { metadata = new { headers = new { Authorization = Secret } } })
        };
        var settings = new AppSettings
        {
            Language = language, MaxSimultaneousDownloads = 3, CookieFilePath = Secret, AdditionalSettings = extension,
            CustomYtDlpArguments = "--add-header X-Test:" + Secret, AutoResumeAfterRestart = true,
            AutoResumeLiveAfterRestart = true, CustomYtDlpPath = Secret, SubtitleDefaults = new() { AdditionalData = extension }
        };
        await AtomicJsonFile.WriteAsync(p.SettingsFile, settings);
        var preset = await new DownloadPresetLibrary(p).SaveAsync(null, "4K", new("2160"));
        var item = new DownloadQueueItem
        {
            Id = shared ?? Guid.NewGuid(),
            SourceUrl = Source + "&token=" + Secret, RawMetadataJson = Secret, AdditionalData = extension,
            YtDlpOptionSnapshot = extension["nested"], RequestedRange = new() { AdditionalData = extension },
            Title = "one", QualityPresetId = "720", FailureTechnicalSummary = Secret
        };
        await new QueuePersistenceService(p, Log).SaveAsync([item,
            new DownloadQueueItem { SourceUrl = "https://example.test/stream?signature=" + Secret }]);
        await new LiveSessionPersistenceService(p, Log).SaveAsync([
            new LiveSession { SourceUrl = Source, LegacyQueueAdditionalData = extension, State = LiveSessionState.Pending }]);
        await AtomicJsonFile.WriteAsync(p.HistoryFile, new[]
        {
            new DownloadHistoryEntry(item.Id, "video", Source, "", "channel", "720", Path.Combine(p.RootDirectory, "missing.mp4"),
                DateTimeOffset.UtcNow, "Completed") { AdditionalData = extension }
        });
        var group = new BatchImportSession { AdditionalData = extension, AutomaticRequested = true };
        await new BatchSessionStore(Path.Combine(p.RootDirectory, "Batch")).CreateAsync(group, Rows(), default);
        async IAsyncEnumerable<BatchImportEntry> Rows()
        {
            yield return new() { Ordinal = 1, Url = Source, Title = Secret, QueueItemId = item.Id,
                AdditionalData = extension, Status = BatchEntryStatus.AddedToQueue };
            await Task.CompletedTask;
        }
        var list = new SavedListSource(Guid.NewGuid(), "https://www.youtube.com/playlist?list=PL9876543210", Secret,
            new(Enabled: true, PresetId: preset.Id, AutoAdd: true))
        {
            Revision = Guid.NewGuid(), NextAttempt = DateTimeOffset.UtcNow, ApprovalDigest = new string('A', 64),
            Current = [new("AbC12345789", Secret)], Seen = ["AbC12345789"]
        };
        await SavedListService.WriteDocumentAsync(p, new(1, [list]));
        await File.WriteAllTextAsync(Path.Combine(p.RootDirectory, "movie.mp4"), Secret);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProfileBackupRestoresAllOwnersWithoutSecretsOrAutomaticWork(bool exists)
    {
        var source = Profile("source");
        var target = Profile("target");
        var shared = Guid.NewGuid();
        await Seed(source, shared: shared);
        if (exists) await Seed(target, "en", shared);
        var start = System.Diagnostics.Stopwatch.StartNew();
        var alloc = GC.GetTotalAllocatedBytes();
        var backup = await Export(source);
        output.WriteLine($"Create {start.Elapsed.TotalMilliseconds:F2}ms {backup.Bytes}B {GC.GetTotalAllocatedBytes() - alloc} allocated");
        Assert.Equal(1, backup.Excluded);
        using (var zip = ZipFile.OpenRead(backup.Path))
        {
            Assert.Equal(8, zip.Entries.Count);
            foreach (var e in zip.Entries)
            {
                using var reader = new StreamReader(e.Open());
                Assert.DoesNotContain(Secret, await reader.ReadToEndAsync());
            }
        }
        using var owner = new ProfileBackupService(target);
        var preview = await owner.PreviewAsync(backup.Path, ProfileCategory.All);
        Assert.True(preview.CanRestore);
        Assert.Equal(1, preview.StalePaths);
        Assert.Equal(exists, preview.Conflicts > 0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.PrepareAsync(preview, false));
        Assert.False(File.Exists(Path.Combine(target.RootDirectory, "ProfileRestore", "transaction.json")));
        await owner.PrepareAsync(preview, true);
        Assert.Equal(ProfileRestoreStatus.Prepared, owner.Restore.Status);
        Assert.Equal(exists, File.Exists(target.QueueFile));
        var result = ProfileBackupService.RecoverAtStartup(target);
        Assert.Equal(ProfileRestoreStatus.Restored, result.Status);
        Assert.Equal(preview.After, result.After);
        Assert.Equal(result, ProfileBackupService.RecoverAtStartup(target));
        var settings = new SettingsService(target, Log);
        await settings.LoadAsync();
        Assert.Equal("pl", settings.Current.Language);
        Assert.Equal(exists, settings.Current.CookieFilePath == Secret);
        var queue = new DownloadQueueService(new QueuePersistenceService(target, Log), Log, settings);
        await queue.LoadAsync();
        var job = Assert.Single(queue.Snapshot());
        Assert.Equal(DownloadStatus.Cancelled, job.Status);
        Assert.Equal(Source, job.SourceUrl);
        var history = new HistoryService(target, Log);
        await history.LoadAsync();
        Assert.Equal(job.Id, Assert.Single(history.Snapshot()).QueueItemId);
        var batch = new BatchSessionStore(Path.Combine(target.RootDirectory, "Batch"));
        var group = await batch.LoadAsync(Assert.Single(await batch.RecentAsync()).Id);
        Assert.Equal(job.Id, Assert.Single(group.Snapshot()).QueueItemId);
        Assert.True(group.Paused);
        Assert.False(group.AutomaticRequested);
        var live = new LiveSessionService(new(target, Log), settings, Log);
        await live.LoadAsync();
        Assert.Equal(LiveSessionState.Cancelled, Assert.Single(live.Snapshot()).State);
        var saved = Assert.Single((await SavedListService.ReadDocumentAsync(target)).Sources);
        Assert.Equal(Assert.Single(await new DownloadPresetLibrary(target).ReadAsync()).Id, saved.Options.PresetId);
        Assert.False(saved.Options.Enabled);
        Assert.False(saved.Options.AutoAdd);
        Assert.Equal(exists, File.Exists(Path.Combine(target.RootDirectory, "movie.mp4")));
        output.WriteLine($"Total {start.Elapsed.TotalMilliseconds:F2}ms {GC.GetTotalAllocatedBytes() - alloc} allocated");
    }

    [Theory]
    [InlineData("older")]
    [InlineData("newer")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("path")]
    [InlineData("too-large")]
    [InlineData("tamper")]
    [InlineData("unknown-field")]
    [InlineData("unsafe-reference")]
    public async Task ProfileBackupRejectsMalformedArchivesBeforePreparation(string problem)
    {
        var source = Profile("source");
        var target = Profile("target");
        await Seed(source);
        await Seed(target, "en");
        var original = await File.ReadAllBytesAsync(target.SettingsFile);
        var backup = await Export(source);
        using var owner = new ProfileBackupService(target);
        var altered = Path.Combine(root, "import.mtdbackup");
        Rewrite(backup.Path, altered, problem);
        await Assert.ThrowsAsync<InvalidDataException>(() => owner.PreviewAsync(altered, ProfileCategory.All));
        Assert.False(Directory.Exists(Path.Combine(target.RootDirectory, "ProfileRestore")));
        Assert.Equal(original, await File.ReadAllBytesAsync(target.SettingsFile));
    }

    private static void Rewrite(string source, string destination, string problem)
    {
        using var input = ZipFile.OpenRead(source);
        using var file = File.Create(destination);
        using var output = new ZipArchive(file, ZipArchiveMode.Create);
        string? digest = null;
        long bytes = 0;
        foreach (var entry in input.Entries)
        {
            var name = entry.FullName;
            if (name == "history.json" && problem == "missing") continue;
            if (name == "history.json" && problem == "path") name = "../history.json";
            if (name == "history.json" && problem == "duplicate") name = "settings.json";
            if (name == "history.json" && problem == "too-large")
            {
                using var bomb = output.CreateEntry(name, CompressionLevel.Fastest).Open();
                var block = new byte[65536];
                for (int i = 0; i <= ProfileBackupService.EntryLimit / block.Length; i++) bomb.Write(block);
                continue;
            }
            using var reader = new StreamReader(entry.Open());
            var json = JsonNode.Parse(reader.ReadToEnd())!;
            if (name == "history.json")
            {
                if (problem == "tamper") json[0]!["info"]!["title"] = "changed";
                if (problem == "source") json[0]!["info"]!["source"] = "https://www.youtube.com/watch?v=Other123456";
                if (problem == "unsafe-reference") json[0]!["finalPath"] = @"C:\..\something.mp4";
                if (problem == "unknown-field") json[0]!["info"]!["accessToken"] = "x";
            }
            if (name == "manifest.json")
            {
                if (problem == "older") json["schemaVersion"] = 0;
                if (problem == "newer") json["schemaVersion"] = 2;
                if (problem == "computer") json["computer"] = new string('F', 64);
                if (problem is "unsafe-reference" or "unknown-field" or "source")
                {
                    var history = json["entries"]!.AsArray().Single(e => (string?)e!["name"] == "history.json")!;
                    history["size"] = bytes;
                    history["sha256"] = digest;
                }
            }
            var buffer = Encoding.UTF8.GetBytes(json.ToJsonString());
            if (name == "history.json") { digest = Convert.ToHexString(SHA256.HashData(buffer)); bytes = buffer.Length; }
            using var stream = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(buffer);
        }
    }

    [Fact]
    public async Task ProfileBackupPartialSelectionReportsDependenciesComputerAndConflicts()
    {
        var source = Profile("source");
        var target = Profile("target");
        await Seed(source);
        await Seed(target, "en");
        var backup = await Export(source, ProfileCategory.Settings);
        using var owner = new ProfileBackupService(target);
        var originalQueue = File.ReadAllBytes(target.QueueFile);
        var altered = Path.Combine(root, "import.mtdbackup");
        Rewrite(backup.Path, altered, "computer");
        var preview = await owner.PreviewAsync(altered, ProfileCategory.All);
        Assert.Equal(ProfileCategory.Settings, preview.Available);
        Assert.True(preview.DifferentComputer);
        var all = await Export(source);
        var batch = await owner.PreviewAsync(all.Path, ProfileCategory.Batch);
        Assert.False(batch.CanRestore);
        Assert.Equal(ProfileCategory.Queue, batch.MissingDependencies);
        var lists = await owner.PreviewAsync(all.Path, ProfileCategory.Lists | ProfileCategory.Watches);
        Assert.Equal(ProfileCategory.Presets, lists.MissingDependencies);
        Assert.True((await owner.PreviewAsync(all.Path, ProfileCategory.Lists)).CanRestore);
        var watches = await owner.PreviewAsync(all.Path, ProfileCategory.Watches);
        Assert.Equal(ProfileCategory.Lists, watches.MissingDependencies);
        await owner.PrepareAsync(preview, true);
        Assert.Equal(ProfileRestoreStatus.Restored, ProfileBackupService.RecoverAtStartup(target).Status);
        Assert.Equal(originalQueue, File.ReadAllBytes(target.QueueFile));
        Assert.Equal("pl", (await AtomicJsonFile.ReadAsync<AppSettings>(target.SettingsFile))!.Language);
    }

    [Fact]
    public async Task ProfileBackupSchedulePersistsAndRetentionRequiresSameFileAndNewerGoodCopy()
    {
        var p = Profile("schedule");
        var settings = new ProfileBackupOptions(Path.Combine(root, "store"), ProfileCategory.Settings, 2, 2);
        var now = DateTimeOffset.UtcNow;
        using (var first = new ProfileBackupService(p))
        {
            Assert.False(await first.RunDueAsync(now));
            await first.ConfigureAsync(settings);
            Assert.True(await first.RunDueAsync(now));
        }
        using var owner = new ProfileBackupService(p);
        Assert.Equal(settings, owner.Options);
        Assert.False(await owner.RunDueAsync(now.AddDays(1)));
        Assert.True(await owner.RunDueAsync(now.AddDays(3)));
        var entries = ProfileBackupService.Inspect(p);
        Assert.Equal(2, entries.Count);
        Assert.True(entries[0].Protected);
        Assert.False(entries[1].Protected);
        Assert.False(ProfileBackupService.TryRemove(p, entries[0] with { Protected = false }));
        var previous = entries[1].Path;
        File.Move(previous, previous + ".original");
        File.Copy(previous + ".original", previous);
        Assert.False(ProfileBackupService.TryRemove(p, entries[1]));
        Assert.True(File.Exists(previous));
        var lastGood = entries[0].Path;
        var newer = await owner.CreateAsync(settings);
        var latest = await owner.CreateAsync(settings);
        Assert.True(File.Exists(previous));
        Assert.False(File.Exists(lastGood));
        var kept = Assert.Single(ProfileBackupService.Inspect(p), item => item.Path == newer.Path);
        File.WriteAllText(latest.Path, "changed");
        Assert.False(ProfileBackupService.TryRemove(p, kept));
        Assert.True(Assert.Single(ProfileBackupService.Inspect(p)).Protected);
        Assert.True(File.Exists(newer.Path));
    }

    [Fact]
    public async Task ProfileBackupDeclinesConcurrentWritesActiveJobsAndInsufficientSpace()
    {
        var p = Profile("export");
        await Seed(p);
        using var racing = new ProfileBackupService(p)
        {
            Observe = point =>
            {
                if (point == "Captured") File.AppendAllText(p.SettingsFile, "\n");
            }
        };
        var options = new ProfileBackupOptions(Path.Combine(root, "store"), ProfileCategory.All);
        await Assert.ThrowsAsync<InvalidDataException>(() => racing.CreateAsync(options));
        using var full = new ProfileBackupService(p) { Available = _ => 0 };
        await Assert.ThrowsAsync<IOException>(() => full.CreateAsync(options));
        Assert.Empty(Directory.GetFiles(options.Directory));
        var backup = await Export(p);
        var preview = await full.PreviewAsync(backup.Path, ProfileCategory.All);
        await Assert.ThrowsAsync<IOException>(() => full.PrepareAsync(preview, true));
        await new QueuePersistenceService(p, Log).SaveAsync([
            new DownloadQueueItem { SourceUrl = Source, Status = DownloadStatus.DownloadingVideo }]);
        var active = await full.PreviewAsync(backup.Path, ProfileCategory.All);
        Assert.True(active.Active);
        Assert.False(active.CanRestore);
        await Assert.ThrowsAsync<InvalidOperationException>(() => full.PrepareAsync(active, true));
        Assert.Equal(ProfileRestoreStatus.None, ProfileBackupService.RecoverAtStartup(p).Status);
    }

    [Fact]
    public async Task ProfileBackupRefusesChangedArchiveAndTargetBeforeOrAfterApproval()
    {
        var p = Profile("source");
        var target = Profile("target");
        var backup = await Export(p, ProfileCategory.Settings);
        using var owner = new ProfileBackupService(target);
        var preview = await owner.PreviewAsync(backup.Path, ProfileCategory.All);
        var original = File.ReadAllBytes(backup.Path);
        File.WriteAllText(backup.Path, "unexpected");
        await Assert.ThrowsAsync<InvalidDataException>(() => owner.PrepareAsync(preview, true));
        File.WriteAllBytes(backup.Path, original);
        await AtomicJsonFile.WriteAsync(target.SettingsFile, new AppSettings { Language = "pl" });
        await Assert.ThrowsAsync<InvalidDataException>(() => owner.PrepareAsync(preview, true));
        await owner.PrepareAsync(await owner.PreviewAsync(backup.Path, ProfileCategory.All), true);
        File.AppendAllText(target.SettingsFile, "\n");
        var changed = File.ReadAllBytes(target.SettingsFile);
        Assert.Equal(ProfileRestoreStatus.Cancelled, ProfileBackupService.RecoverAtStartup(target).Status);
        Assert.Equal(changed, File.ReadAllBytes(target.SettingsFile));
    }

    private sealed class Interrupted : Exception;

    [Fact]
    public async Task ProfileBackupReplayRestoresExactBytesAtEveryRenameAndSecondInterruption()
    {
        var source = Profile("source");
        await Seed(source);
        var archive = await Export(source);
        var stores = new[] { "Settings", "Presets", "Queue", "History", "Batch", "Live", "Lists" };
        var boundaries = new[] { "Applying" }.Concat(stores.SelectMany(s => new[] { "Original." + s, "Replacement." + s }))
            .Append("Checked");
        foreach (var boundary in boundaries)
        {
            var target = Profile("target-" + boundary);
            await Seed(target, "en");
            using var owner = new ProfileBackupService(target);
            var prior = Files(target);
            await owner.PrepareAsync(await owner.PreviewAsync(archive.Path, ProfileCategory.All), true);
            Assert.Throws<Interrupted>(() => ProfileBackupService.RecoverAtStartup(target, point =>
            {
                if (point == boundary) throw new Interrupted();
            }));
            if (boundary == "Checked")
            {
                foreach (var store in stores.Reverse())
                    foreach (var phase in new[] { "Withdraw.", "Rollback." })
                        Assert.Throws<Interrupted>(() => ProfileBackupService.RecoverAtStartup(target, point =>
                        {
                            if (point == phase + store) throw new Interrupted();
                        }));
            }
            Assert.Equal(ProfileRestoreStatus.RolledBack, ProfileBackupService.RecoverAtStartup(target).Status);
            Assert.Equal(prior, Files(target));
            Assert.Equal(ProfileRestoreStatus.RolledBack, ProfileBackupService.RecoverAtStartup(target).Status);
            Assert.Equal(prior, Files(target));
            output.WriteLine(boundary);
        }

        static string[] Files(AppPaths p) => Directory.EnumerateFiles(p.RootDirectory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(p.RootDirectory, f)).Where(f => !f.StartsWith("ProfileRestore", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(f => f + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(p.RootDirectory, f))))).ToArray();
    }

    [Fact]
    public async Task ProfileBackupWriteFailureRollsBackNewProfileAndAllowsSecondOpen()
    {
        var p = Profile("source");
        var target = Profile("target");
        await Seed(p);
        var backup = await Export(p);
        using var owner = new ProfileBackupService(target);
        await owner.PrepareAsync(await owner.PreviewAsync(backup.Path, ProfileCategory.All), true);
        var result = ProfileBackupService.RecoverAtStartup(target, point =>
        {
            if (point == "Checked") throw new IOException("Synthetic fault");
        });
        Assert.Equal(ProfileRestoreStatus.RolledBack, result.Status);
        Assert.Equal(result, ProfileBackupService.RecoverAtStartup(target));
        Assert.False(File.Exists(target.HistoryFile));
        Assert.False(File.Exists(target.QueueFile));
        Assert.False(File.Exists(target.SettingsFile));
        Assert.False(Directory.Exists(Path.Combine(target.RootDirectory, "Batch")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProfileBackupKeepsLegacyBytesAndLocalAdmissionLedger(bool versionTwo)
    {
        var source = Profile("source");
        var target = Profile("target");
        var original = new DownloadQueueItem { SourceUrl = Source, VideoId = "old" };
        var local = new QueuePersistenceService(target, Log);
        await local.SaveAsync([original]);
        var old = File.ReadAllBytes(target.QueueFile);
        var receipt = new QueueAdmissionReceipt(Guid.CreateVersion7(), new string('B', 64), 1, 0, false);
        if (versionTwo) await local.SaveAdmissionAsync([original],
            QueueAdmissions.Empty.Append(receipt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), () => { }, default);
        else
        {
            original.RawMetadataJson = new string('X', 2 * 1024 * 1024);
            await local.SaveAsync([original]);
        }
        Assert.Equal(old, File.ReadAllBytes(local.LegacyBackup));
        await new QueuePersistenceService(source, Log).SaveAsync([new DownloadQueueItem { SourceUrl = Source, VideoId = "new" }]);
        var backup = await Export(source, ProfileCategory.Queue);
        using var owner = new ProfileBackupService(target);
        await owner.PrepareAsync(await owner.PreviewAsync(backup.Path, ProfileCategory.All), true);
        Assert.Equal(ProfileRestoreStatus.Restored, ProfileBackupService.RecoverAtStartup(target).Status);
        var reopened = new QueuePersistenceService(target, Log);
        var restored = await reopened.LoadAsync();
        Assert.Equal("new", Assert.Single(restored).VideoId);
        if (versionTwo) Assert.Equal(receipt, Assert.Single(reopened.Admissions.Entries));
        else Assert.Equal(QueueAdmissions.Empty, reopened.Admissions);
        await reopened.SaveAsync(restored);
        Assert.Equal(old, File.ReadAllBytes(local.LegacyBackup));
        using var json = JsonDocument.Parse(File.ReadAllBytes(target.QueueFile));
        Assert.Equal(versionTwo ? 2 : 1, json.RootElement.GetProperty("storeVersion").GetInt32());
    }

    [Theory]
    [InlineData("EntryWritten")]
    [InlineData("Verified")]
    [InlineData("Staged")]
    public async Task ProfileBackupCancellationNeverPublishesPartialData(string point)
    {
        var p = Profile("cancelled");
        var target = Profile("target");
        var folder = Path.Combine(root, "store");
        using var cancellation = new CancellationTokenSource();
        using var owner = new ProfileBackupService(p) { Observe = phase => { if (phase == point) cancellation.Cancel(); } };
        if (point == "Staged")
        {
            var archive = await Export(target);
            var preview = await owner.PreviewAsync(archive.Path, ProfileCategory.All);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner.PrepareAsync(preview, true, cancellation.Token));
            Assert.Equal(ProfileRestoreStatus.None, ProfileBackupService.RecoverAtStartup(p).Status);
            Assert.False(File.Exists(p.SettingsFile));
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                owner.CreateAsync(new(folder, ProfileCategory.All), cancellation.Token));
            Assert.Empty(Directory.GetFiles(folder));
            Assert.Empty(ProfileBackupService.Inspect(p));
        }
    }

    [Fact]
    public async Task ProfileBackupNeverAppliesModifiedStagingOrUnconfirmedReplacements()
    {
        var p = Profile("source");
        var target = Profile("target");
        var archive = await Export(p);
        using var owner = new ProfileBackupService(target);
        await owner.PrepareAsync(await owner.PreviewAsync(archive.Path, ProfileCategory.All), true);
        var work = Assert.Single(Directory.GetDirectories(Path.Combine(target.RootDirectory, "ProfileRestore")));
        File.AppendAllText(Path.Combine(work, "next", "history.json"), " ");
        Assert.Equal(ProfileRestoreStatus.Cancelled, ProfileBackupService.RecoverAtStartup(target).Status);
        Assert.False(File.Exists(target.HistoryFile));
        Assert.False(File.Exists(target.QueueFile));
    }

    [Fact]
    public async Task ProfileBackupAllowsOnlyKnownMediaRoutesAndExcludesSensitiveLabels()
    {
        var p = Profile("privacy");
        var urls = new[]
        {
            "https://example.test/s/abc123",
            "https://vimeo.com/private/confidential",
            "https://www.youtube.com/user/password/hidden",
            "https://www.youtube.com/watch?v=canary00000",
            "https://youtu.be/AbC12345789?si=unknown-link",
            "https://vimeo.com/123456789?token=CANARY"
        };
        var labels = new[] { "Basic YWJjZDEyMzQ=", "Authorization: XYZ", "CANA\u200BRY",
            "https://unknown.example", "X-Internal: unknown", "CANARY" };
        foreach (var label in labels) Assert.Equal("empty", ProfileBackupService.PublicLabel(label, "empty"));
        await new QueuePersistenceService(p, Log).SaveAsync(urls.Select((url, i) =>
            new DownloadQueueItem { SourceUrl = url, Title = labels[i], Channel = "CANARY" }).ToArray());
        var archive = await Export(p, ProfileCategory.Queue);
        Assert.Equal(4, archive.Excluded);
        using var zip = ZipFile.OpenRead(archive.Path);
        using var reader = new StreamReader(zip.GetEntry("queue.json")!.Open());
        var json = await reader.ReadToEndAsync();
        Assert.Contains(Source, json);
        Assert.Contains("https://vimeo.com/123456789", json);
        foreach (var text in new[] { "CANARY", "X-Internal", "unknown", "abc123", "password", "confidential" })
            Assert.DoesNotContain(text, json);
    }

    [Fact]
    public async Task ProfileBackupRetentionWillNotTrustAChangedScopeInTheLocalIndex()
    {
        var p = Profile("index");
        var full = await Export(p);
        var partial = await Export(p, ProfileCategory.Settings);
        var indexPath = Path.Combine(p.RootDirectory, "profile-backup-index.json");
        var index = JsonNode.Parse(await File.ReadAllTextAsync(indexPath))!;
        index["items"]![0]!["categories"] = (int)ProfileCategory.All;
        await File.WriteAllTextAsync(indexPath, index.ToJsonString());
        var entry = Assert.Single(ProfileBackupService.Inspect(p), item => item.Path == full.Path);
        Assert.False(ProfileBackupService.TryRemove(p, entry));
        Assert.True(File.Exists(full.Path));
        Assert.True(File.Exists(partial.Path));
    }

    [Theory]
    [InlineData("preset")]
    [InlineData("missing")]
    [InlineData("pending")]
    [InlineData("source")]
    public async Task ProfileBackupRefusesOrphansBeforePublicationAndPreservesTheLastFullArchive(string problem)
    {
        var p = Profile("origin");
        await Seed(p);
        var target = Profile("empty");
        using var owner = new ProfileBackupService(p);
        using var restore = new ProfileBackupService(target);
        var options = new ProfileBackupOptions(Path.Combine(root, "store"), ProfileCategory.All, Keep: 1);
        var good = await owner.CreateAsync(options);
        var before = File.ReadAllBytes(good.Path);
        var index = Path.Combine(p.RootDirectory, "profile-backup-index.json");
        var oldIndex = File.ReadAllBytes(index);
        if (problem == "preset")
        {
            var library = new DownloadPresetLibrary(p);
            await library.RemoveAsync(Assert.Single(await library.ReadAsync()).Id);
        }
        else
        {
            var queue = new QueuePersistenceService(p, Log);
            var original = (await queue.LoadAsync())[0];
            if (problem == "source")
            {
                original.SourceUrl = "https://www.youtube.com/watch?v=Other123456";
                await queue.SaveAsync([original]);
            }
            else
            {
                await queue.SaveAsync([]);
                await AtomicJsonFile.WriteAsync(p.HistoryFile, Array.Empty<DownloadHistoryEntry>());
                var store = new BatchSessionStore(Path.Combine(p.RootDirectory, "Batch"));
                var session = await store.LoadAsync(Assert.Single(await store.RecentAsync()).Id);
                var row = Assert.Single(session.Snapshot());
                row.Status = BatchEntryStatus.Failed;
                row.ErrorKey = "Batch.Error.QueueMissing";
                row.AdmissionPending = true;
                if (problem == "pending") row.QueueItemId = null;
                row.Revision++;
                await store.SaveEntryAsync(session, row);
            }
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => owner.CreateAsync(options));
        Assert.Equal(oldIndex, File.ReadAllBytes(index));
        Assert.Equal(good.Path, Assert.Single(Directory.GetFiles(options.Directory)));
        Assert.Equal(before, File.ReadAllBytes(good.Path));
        Assert.True(Assert.Single(ProfileBackupService.Inspect(p)).Protected);

        var subset = problem == "preset" ? ProfileCategory.Lists | ProfileCategory.Watches : ProfileCategory.Batch;
        var partial = await owner.CreateAsync(options with { Categories = subset });
        var unresolved = await restore.PreviewAsync(partial.Path, ProfileCategory.All);
        Assert.Equal(problem == "preset" ? ProfileCategory.Presets : ProfileCategory.Queue, unresolved.MissingDependencies);
        Assert.False(unresolved.CanRestore);
        var review = await restore.PreviewAsync(good.Path, ProfileCategory.All);
        Assert.True(review.CanRestore);
        await restore.PrepareAsync(review, true);
        Assert.Equal(ProfileRestoreStatus.Restored, ProfileBackupService.RecoverAtStartup(target).Status);
    }

    [Fact]
    public async Task ProfileBackupCompletedHistoryCanStillSatisfyBatchAfterQueueWasCleared()
    {
        var p = Profile("origin");
        await Seed(p);
        await new QueuePersistenceService(p, Log).SaveAsync([]);
        var archive = await Export(p);
        var target = Profile("target");
        using var owner = new ProfileBackupService(target);
        var review = await owner.PreviewAsync(archive.Path, ProfileCategory.All);
        Assert.True(review.CanRestore);
        await owner.PrepareAsync(review, true);
        Assert.Equal(ProfileRestoreStatus.Restored, ProfileBackupService.RecoverAtStartup(target).Status);
        Assert.Empty(await new QueuePersistenceService(target, Log).LoadAsync());
        var history = new HistoryService(target, Log);
        await history.LoadAsync();
        var store = new BatchSessionStore(Path.Combine(target.RootDirectory, "Batch"));
        var session = await store.LoadAsync(Assert.Single(await store.RecentAsync()).Id);
        Assert.Equal(Assert.Single(history.Snapshot()).QueueItemId, Assert.Single(session.Snapshot()).QueueItemId);
    }

    [Fact]
    public async Task ProfileBackupRejectsInconsistentNewerArchiveEvenWithMatchingManifestAndIndex()
    {
        var origin = Profile("origin");
        await Seed(origin);
        var older = await Export(origin);
        var newer = await Export(origin);
        using var owner = new ProfileBackupService(origin);
        var plan = Assert.Single(ProfileBackupService.Inspect(origin), e => e.Path == older.Path);
        Assert.False(plan.Protected);
        var altered = Path.Combine(root, "inconsistent.mtdbackup");
        Rewrite(newer.Path, altered, "source");
        var replacement = await File.ReadAllBytesAsync(altered);
        var stamp = File.GetLastWriteTimeUtc(newer.Path);
        var identity = PublicationFileIdentity.Read(newer.Path);
        await File.WriteAllBytesAsync(newer.Path, replacement);
        File.SetLastWriteTimeUtc(newer.Path, stamp);
        Assert.Equal(identity, PublicationFileIdentity.Read(newer.Path));
        var index = Path.Combine(origin.RootDirectory, "profile-backup-index.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(index))!;
        var item = json["items"]!.AsArray().Single(row => (string?)row!["path"] == newer.Path)!;
        item["sha256"] = Convert.ToHexString(SHA256.HashData(replacement));
        item["bytes"] = replacement.Length;
        await File.WriteAllTextAsync(index, json.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => owner.PreviewAsync(newer.Path, ProfileCategory.Settings));
        Assert.False(ProfileBackupService.TryRemove(origin, plan));
        Assert.True(File.Exists(older.Path));
        Assert.True(Assert.Single(ProfileBackupService.Inspect(origin)).Protected);
    }

    [Fact]
    public async Task ProfileBackupChecksCurrentIdsEvenIfSeenReachedItsLimit()
    {
        var origin = Profile("origin");
        var source = new SavedListSource(Guid.NewGuid(), "https://www.youtube.com/playlist?list=PLabcdefghij", "test", new())
        {
            Revision = Guid.NewGuid(), Seen = Enumerable.Range(1, 100000).Select(i => i.ToString("D11")).ToArray(),
            Current = [new("CANARY12345", "test")]
        };
        await SavedListService.WriteDocumentAsync(origin, new(1, [source]));
        await Assert.ThrowsAsync<InvalidDataException>(() => Export(origin, ProfileCategory.Lists));
        Assert.Empty(ProfileBackupService.Inspect(origin));
    }
}
