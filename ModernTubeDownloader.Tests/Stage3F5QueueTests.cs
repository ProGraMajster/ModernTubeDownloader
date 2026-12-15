using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3F5")]
public sealed class Stage3F5QueueTests(ITestOutputHelper output) : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mtd-stage3f5-" + Guid.NewGuid().ToString("N"));
    private readonly NullAppLogger logger = new();

    internal static string Payload(char generation) =>
        "{\"title\":\"Zażółć 世界\",\n\"fixture\":\"" + new string(generation, 74_000) + "\"}";

    [Fact]
    public async Task LegacyBackupAndWholeStoreRestoreKeepExactMetadataAndSavedOptions()
    {
        var profile = Profile();
        var items = Enumerable.Range(1, 9).Select(schema => new DownloadQueueItem
        {
            RawMetadataJson = schema == 2 ? "{\"small\":true}" : schema == 3 ? "" : Payload((char)('a' + schema)),
            ScheduledStart = new(new DateTimeOffset(2027, 1, 21, 21, 0, 0, TimeSpan.Zero), "Central European Standard Time", 60),
            Status = DownloadStatus.Interrupted,
            AttemptCount = 2,
            YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(new { schemaVersion = schema, unknownOption = new { retained = true } }),
            AdditionalData = new() { ["futureQueueProperty"] = JsonSerializer.SerializeToElement(schema) }
        }).ToArray();
        await AtomicJsonFile.WriteAsync(profile.QueueFile, items);
        var legacy = await File.ReadAllBytesAsync(profile.QueueFile);
        var store = new QueuePersistenceService(profile, logger);
        var readOnly = await store.LoadAsync();
        Assert.Equal(legacy, await File.ReadAllBytesAsync(profile.QueueFile));
        Assert.False(File.Exists(store.LegacyBackup));
        Assert.False(Directory.Exists(BlobDirectory(profile)));
        await store.SaveAsync(readOnly);
        Assert.Equal(legacy, await File.ReadAllBytesAsync(store.LegacyBackup));

        var rollback = Profile("rollback");
        File.Copy(store.LegacyBackup, rollback.QueueFile);
        // The v1.4.1 reader requires a top-level array of queue items.
        var previousReader = (await AtomicJsonFile.ReadAsync<List<DownloadQueueItem>>(rollback.QueueFile))!;
        Assert.Equal(items.Select(i => i.RawMetadataJson), previousReader.Select(i => i.RawMetadataJson));
        Assert.Equal(items.Select(i => i.Id), previousReader.Select(i => i.Id));

        var restore = Profile("restore");
        File.Copy(profile.QueueFile, restore.QueueFile);
        CopyBlobs(profile, restore);
        var restored = new QueuePersistenceService(restore, logger);
        var rows = await restored.LoadAsync();
        Assert.Equal(items.Select(i => i.Id), rows.Select(i => i.Id));
        for (var index = 0; index < items.Length; index++)
        {
            Assert.Equal(items[index].JobSessionId, rows[index].JobSessionId);
            Assert.Equal(items[index].Status, rows[index].Status);
            Assert.Equal(items[index].AttemptCount, rows[index].AttemptCount);
            Assert.Equal(items[index].ScheduledStart, rows[index].ScheduledStart);
            Assert.True(JsonElement.DeepEquals(items[index].YtDlpOptionSnapshot!.Value, rows[index].YtDlpOptionSnapshot!.Value));
            Assert.Equal(index + 1, rows[index].AdditionalData!["futureQueueProperty"].GetInt32());
            Assert.Equal(items[index].RawMetadataJson, await restored.ReadRawMetadataAsync(rows[index]));
        }
    }

    [Fact]
    public async Task StateChangesWriteNoBlobsAndAChangedItemWritesOnlyItsNewGeneration()
    {
        var profile = Profile();
        var initial = new QueuePersistenceService(profile, logger);
        DownloadQueueItem[] items = [new() { RawMetadataJson = Payload('a') }, new() { RawMetadataJson = Payload('b') }];
        await initial.SaveAsync(items);
        var original = new DirectoryInfo(BlobDirectory(profile)).EnumerateFiles().ToDictionary(file => file.Name, file => file.LastWriteTimeUtc);
        var store = new QueuePersistenceService(profile, logger);
        var storeEvents = new ConcurrentQueue<QueueStoreTrace.Sample>();
        var writes = new ConcurrentQueue<(string Name, long Bytes)>();
        QueueStoreTrace.Observer = storeEvents.Enqueue;
        StoreWriteTrace.Observer = (file, bytes) => writes.Enqueue((file, bytes));
        var queue = new DownloadQueueService(store, logger);
        await queue.LoadAsync();
        var unchanged = queue.Snapshot()[1].MetadataContent!.Current.Reference;
        var oldSnapshot = queue.Snapshot()[0].PersistenceCopy();
        queue.Update(items[0].Id, item => item.Status = DownloadStatus.Waiting, persist: true, saveInBackground: false);
        await queue.SaveAsync();
        Assert.Single(writes, row => row.Name == ".queue-tmp");
        Assert.DoesNotContain(writes, row => row.Name == "metadata.pending");
        writes.Clear();

        var saveTasks = new List<Task>();
        for (var revision = 0; revision < 24; revision++)
        {
            var status = revision % 2 == 0 ? DownloadStatus.DownloadingVideo : DownloadStatus.Finalizing;
            queue.Update(items[0].Id, item =>
            {
                item.Status = status;
                if (revision == 0) item.RawMetadataJson = Payload('z');
            }, persist: true, saveInBackground: false);
            saveTasks.Add(queue.SaveAsync());
        }
        await Task.WhenAll(saveTasks);
        Assert.Equal(Encoding.UTF8.GetByteCount(Payload('z')), writes.Where(row => row.Name == "metadata.pending").Sum(row => row.Bytes));
        Assert.DoesNotContain(storeEvents, row => row.Operation == "MetadataOpenAttempt");
        Assert.Equal(3, Directory.GetFiles(BlobDirectory(profile), "*.blob").Length);
        foreach (var (file, stamp) in original)
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(BlobDirectory(profile), file)));
        var reopened = await store.LoadAsync();
        Assert.Equal(DownloadStatus.Finalizing, reopened[0].Status);
        Assert.Equal(unchanged, reopened[1].MetadataContent!.Current.Reference);
        Assert.Equal(Payload('z'), await store.ReadRawMetadataAsync(reopened[0]));
        Assert.Equal(Payload('a'), await store.ReadRawMetadataAsync(oldSnapshot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingOrSameSizeDamagedMetadataFailsOnlyItsJobAndCanBeRestored(bool missing)
    {
        var profile = Profile();
        var store = new QueuePersistenceService(profile, logger);
        await store.SaveAsync([new() { RawMetadataJson = Payload('a') }, new() { RawMetadataJson = "small" }]);
        var blob = Assert.Single(Directory.GetFiles(BlobDirectory(profile), "*.blob"));
        var original = await File.ReadAllBytesAsync(blob);
        if (missing) File.Delete(blob);
        else
        {
            var changed = original.ToArray();
            changed[^2] ^= 1;
            await File.WriteAllBytesAsync(blob, changed);
        }
        var rows = await store.LoadAsync();
        Assert.False(store.LoadFailed);
        Assert.Equal("small", await store.ReadRawMetadataAsync(rows[1]));
        var error = await Assert.ThrowsAsync<QueueMetadataUnavailableException>(() => store.ReadRawMetadataAsync(rows[0]));
        Assert.Equal(QueueMetadataUnavailableException.MessageKey, DownloadFailureClassifier.Classify(error).UserMessageKey);
        Assert.False(DownloadFailureClassifier.Classify(error).Retryable);
        await store.SaveAsync(rows);
        await File.WriteAllBytesAsync(blob, original);
        Assert.Equal(Payload('a'), await store.ReadRawMetadataAsync(rows[0]));
    }

    [Fact]
    public async Task DeniedWriteAndInsufficientSpaceLeaveLegacyDataAndLiveDestinationRecoverable()
    {
        var profile = Profile();
        var vod = new DownloadQueueItem { RawMetadataJson = Payload('v') };
        var live = new DownloadQueueItem { LiveSession = new(), SourceUrl = "https://example.invalid/live" };
        await AtomicJsonFile.WriteAsync(profile.QueueFile, new[] { vod, live });
        var original = await File.ReadAllBytesAsync(profile.QueueFile);
        var store = new QueuePersistenceService(profile, logger, new NoSpace());
        var sessions = new LiveSessionPersistenceService(profile, logger);
        var settings = new SettingsService(profile, logger);
        await settings.LoadAsync();
        await Assert.ThrowsAsync<StorageSpaceException>(async () =>
            await sessions.MigrateLoadedQueueAsync(store, await store.LoadAsync(), settings));
        Assert.Equal(original, await File.ReadAllBytesAsync(profile.QueueFile));
        Assert.False(File.Exists(store.LegacyBackup));
        Assert.Equal(live.LiveSession.Id, Assert.Single(await sessions.LoadAsync()).Id);

        var folder = Directory.CreateDirectory(BlobDirectory(profile));
        var acl = folder.GetAccessControl();
        using var user = WindowsIdentity.GetCurrent();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        folder.SetAccessControl(acl);
        try { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sessions.MigrateLegacyQueueAsync(settings)); }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            folder.SetAccessControl(acl);
        }
        Assert.Equal(original, await File.ReadAllBytesAsync(profile.QueueFile));
        Assert.Equal(original, await File.ReadAllBytesAsync(store.LegacyBackup));
        Assert.Equal(live.LiveSession.Id, Assert.Single(await sessions.LoadAsync()).Id);
        await sessions.MigrateLegacyQueueAsync(settings);
        await sessions.MigrateLegacyQueueAsync(settings);
        var reopened = new QueuePersistenceService(profile, logger);
        var migrated = Assert.Single(await reopened.LoadAsync());
        Assert.Equal(vod.Id, migrated.Id);
        Assert.Equal(vod.RawMetadataJson, await reopened.ReadRawMetadataAsync(migrated));
        Assert.Equal(live.LiveSession.Id, Assert.Single(await sessions.LoadAsync()).Id);
    }

    [Fact]
    public async Task ARedirectedMetadataDirectoryCannotSupplyPayloadsOrAcceptWrites()
    {
        var profile = Profile();
        var store = new QueuePersistenceService(profile, logger);
        await store.SaveAsync([new() { RawMetadataJson = Payload('a') }]);
        var rows = await store.LoadAsync();
        var originalQueue = await File.ReadAllBytesAsync(profile.QueueFile);
        var target = Path.Combine(root, "redirect-target");
        var link = BlobDirectory(profile);
        Directory.Move(link, target);
        var blob = Assert.Single(Directory.GetFiles(target));
        var originalBlob = await File.ReadAllBytesAsync(blob);
        using var shell = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        await shell.WaitForExitAsync();
        Assert.True(shell.ExitCode == 0, await shell.StandardError.ReadToEndAsync());
        try
        {
            await Assert.ThrowsAsync<QueueMetadataUnavailableException>(() => store.ReadRawMetadataAsync(rows[0]));
            rows[0].RawMetadataJson = Payload('z');
            await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(rows));
            Assert.Equal(originalQueue, await File.ReadAllBytesAsync(profile.QueueFile));
            Assert.Equal(blob, Assert.Single(Directory.GetFiles(target)));
            Assert.Equal(originalBlob, await File.ReadAllBytesAsync(blob));
        }
        finally { Directory.Delete(link, recursive: false); }
    }

    [Theory]
    [InlineData("MetadataWriteStarted")]
    [InlineData("MetadataReady")]
    [InlineData("MetadataCommitted")]
    public async Task ProcessDeathLeavesIdenticalRowsAndVerifiedDataOnTwoIndependentReopens(string checkpoint)
    {
        var profile = Profile();
        var store = new QueuePersistenceService(profile, logger);
        var items = new[]
        {
            new DownloadQueueItem { RawMetadataJson = Payload('a'), Status = DownloadStatus.Waiting },
            new DownloadQueueItem { RawMetadataJson = Payload('b') },
            new DownloadQueueItem { RawMetadataJson = "{\"inline\":true}" }
        };
        await AtomicJsonFile.WriteAsync(profile.QueueFile, items);
        var original = await File.ReadAllBytesAsync(profile.QueueFile);
        await File.WriteAllTextAsync(Path.Combine(root, "cut.txt"), checkpoint);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        var pipeName = Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var cutPid = 0;
        await RunChild("cut", pipe);

        var committed = checkpoint == "MetadataCommitted";
        Assert.Equal(original, await File.ReadAllBytesAsync(store.LegacyBackup));
        if (!committed) Assert.Equal(original, await File.ReadAllBytesAsync(profile.QueueFile));
        if (checkpoint == "MetadataWriteStarted")
            Assert.Equal(32 * 1024, new FileInfo(Assert.Single(Directory.GetFiles(BlobDirectory(profile), "*.pending"))).Length);
        if (checkpoint == "MetadataReady")
            Assert.Equal(2, Directory.GetFiles(BlobDirectory(profile), "*.blob").Length);
        var expected = items.Select((item, index) => new Stage3FProcessHost.MetadataRow(item.Id, item.JobSessionId,
            committed && index == 0 ? DownloadStatus.Finalizing : item.Status,
            Hash(committed && index == 0 ? Payload('z') : item.RawMetadataJson))).ToArray();
        var first = JsonSerializer.Deserialize<Stage3FProcessHost.MetadataObservation>(await RunChild("observe", null))!;
        var second = JsonSerializer.Deserialize<Stage3FProcessHost.MetadataObservation>(await RunChild("observe", null))!;
        Assert.NotEqual(first.Pid, second.Pid);
        Assert.Equal(expected, first.Rows);
        Assert.Equal(expected, second.Rows);
        output.WriteLine($"{checkpoint} cut PID {cutPid}. Reopen PIDs {first.Pid}, {second.Pid}. " +
            $"Verified {expected.Length} unique rows. Committed={committed}. Fixture SHA-256={expected[0].Sha256}.");

        // A subsequent checkpoint may reap old, unclaimed staging files only after
        // retaining all committed references and the self-contained legacy backup.
        if (!committed)
        {
            foreach (var path in Directory.GetFiles(BlobDirectory(profile))) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-8));
            var recovered = await store.LoadAsync();
            await store.SaveAsync(recovered);
            Assert.Empty(Directory.GetFiles(BlobDirectory(profile), "*.pending"));
            Assert.Equal(2, Directory.GetFiles(BlobDirectory(profile), "*.blob").Length);
            Assert.Equal(expected[0].Sha256, Hash(await store.ReadRawMetadataAsync(recovered[0], token)));
        }

        async Task<string> RunChild(string operation, NamedPipeServerStream? channel)
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { typeof(Stage3FProcessHost).Assembly.Location, "--stage3f5-child", root, operation, pipeName })
                start.ArgumentList.Add(arg);
            using var child = Process.Start(start)!;
            var errors = child.StandardError.ReadToEndAsync(token);
            var output = child.StandardOutput.ReadToEndAsync(token);
            try
            {
                var exited = child.WaitForExitAsync(token);
                if (channel is not null)
                {
                    var connected = channel.WaitForConnectionAsync(token);
                    await AwaitCheckpoint(connected, exited, errors);
                    using var reader = new StreamReader(channel, leaveOpen: true);
                    var acknowledged = reader.ReadLineAsync(token).AsTask();
                    await AwaitCheckpoint(acknowledged, exited, errors);
                    Assert.Equal($"{child.Id}:{checkpoint}", await acknowledged);
                    cutPid = child.Id;
                    child.Kill();
                    await exited;
                    Assert.NotEqual(0, child.ExitCode);
                }
                else
                {
                    await exited;
                    Assert.True(child.ExitCode == 0, await errors);
                }
                return await output;
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                    await child.WaitForExitAsync();
                }
            }
        }
    }

    private static async Task AwaitCheckpoint(Task checkpoint, Task childExited, Task<string> errors)
    {
        if (await Task.WhenAny(checkpoint, childExited) == childExited)
            throw new InvalidOperationException("The child exited before the checkpoint. " + await errors);
        await checkpoint;
    }

    private AppPaths Profile(string name = "profile")
    {
        var paths = AppPaths.Create(Path.Combine(root, name));
        paths.EnsureCreated();
        return paths;
    }

    private static string BlobDirectory(AppPaths paths) => Path.Combine(paths.RootDirectory, "QueueMetadata");
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void CopyBlobs(AppPaths from, AppPaths to)
    {
        var target = Directory.CreateDirectory(BlobDirectory(to)).FullName;
        foreach (var path in Directory.GetFiles(BlobDirectory(from), "*.blob"))
            File.Copy(path, Path.Combine(target, Path.GetFileName(path)));
    }

    private sealed class NoSpace : IQueueStorageProbe
    {
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
        public long? AvailableBytes(string directory) => 0;
    }

    public void Dispose()
    {
        QueueStoreTrace.Observer = null;
        StoreWriteTrace.Observer = null;
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
