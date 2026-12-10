using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class BatchImportTests
{
    [Theory]
    [InlineData("missing-manifest", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.MissingManifest)]
    [InlineData("manifest-temp", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.MissingManifest)]
    [InlineData("missing-entries", BatchRecoveryState.Corrupted, BatchRecoveryReason.MissingEntries)]
    [InlineData("empty", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.ManifestJson)]
    [InlineData("invalid-json", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.ManifestJson)]
    [InlineData("schema", BatchRecoveryState.UnsupportedSchema, BatchRecoveryReason.SchemaVersion)]
    [InlineData("session-id", BatchRecoveryState.Corrupted, BatchRecoveryReason.SessionId)]
    [InlineData("phase", BatchRecoveryState.Corrupted, BatchRecoveryReason.WorkflowPhase)]
    [InlineData("duplicates", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.DuplicateRow)]
    [InlineData("revision", BatchRecoveryState.PartiallyRecoverable, BatchRecoveryReason.RowRevision)]
    [InlineData("analysis", BatchRecoveryState.Interrupted, BatchRecoveryReason.InterruptedWork)]
    public async Task BatchRecoveryClassifiesAndPreservesTheSessionAndItsHealthyNeighbor(string scenario, BatchRecoveryState state, BatchRecoveryReason reason)
    {
        await using var f = new Fixture(); using var service = f.Service();
        var healthy = await service.ImportTextAsync("https://example.test/healthy");
        var damaged = await service.ImportTextAsync("https://example.test/damaged\nhttps://example.test/two");
        var dir = RecoveryFolder(f, damaged);
        var manifest = Path.Combine(dir, "session.json");
        var entries = Path.Combine(dir, "entries.jsonl");
        var journal = Path.Combine(dir, "updates.jsonl");
        var metadata = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
        switch (scenario)
        {
            case "missing-manifest": File.Delete(manifest); break;
            case "manifest-temp": File.Move(manifest, manifest + ".tmp"); break;
            case "missing-entries": File.Delete(entries); break;
            case "empty": await File.WriteAllTextAsync(manifest, ""); break;
            case "invalid-json": await File.WriteAllTextAsync(manifest, "{\"schemaVersion\":"); break;
            case "schema": await File.WriteAllTextAsync(manifest, "{\"schemaVersion\":7,\"futureFormat\":true}"); break;
            case "session-id": metadata["id"] = Guid.NewGuid(); await File.WriteAllTextAsync(manifest, metadata.ToJsonString()); break;
            case "phase": metadata["workflowPhase"] = 99; await File.WriteAllTextAsync(manifest, metadata.ToJsonString()); break;
            case "duplicates":
                var line = (await File.ReadAllLinesAsync(entries))[0];
                await File.WriteAllLinesAsync(entries, [line, line]);
                break;
            case "revision":
                var row = damaged.Snapshot()[0];
                row.Revision = 2;
                await f.Store.SaveEntryAsync(damaged, row);
                row.Revision = 1;
                await f.Store.SaveEntryAsync(damaged, row);
                break;
            case "analysis":
                metadata["workflowPhase"] = (int)BatchWorkflowPhase.Analyzing;
                await File.WriteAllTextAsync(manifest, metadata.ToJsonString());
                var analyzing = damaged.Snapshot()[0];
                analyzing.Status = BatchEntryStatus.Analyzing;
                analyzing.Revision = 1;
                await f.Store.SaveEntryAsync(damaged, analyzing);
                break;
        }
        var original = Directory.GetFiles(dir).ToDictionary(path => path, File.ReadAllBytes);
        var progress = new RecoveryProgress();
        var scanned = await service.ScanRecoveryAsync(progress);
        Assert.Equal(new[] {0, 1, 2}, progress.Values.Select(value => value.Completed));
        var healthyResult = scanned.Single(value => value.SessionId == healthy.Id);
        Assert.Equal(BatchRecoveryState.Healthy, healthyResult.State);
        Assert.Null(healthyResult.Evidence);
        var result = scanned.Single(value => value.SessionId == damaged.Id);
        Assert.Equal((state, reason), (result.State, result.Reason));
        var evidence = Assert.IsType<FailureEvidence>(result.Evidence);
        Assert.NotNull(evidence.Correlation);
        Assert.NotEqual(damaged.Id, evidence.Correlation);
        Assert.Equal(DiagnosticStage.Scan, evidence.Stage);
        Assert.Equal("Batch.Recovery.Reason." + reason, evidence.MessageKey);
        Assert.Equal(state == BatchRecoveryState.Interrupted, result.Actions.HasFlag(BatchRecoveryActions.Continue));
        Assert.False(result.Actions.HasFlag(BatchRecoveryActions.Repair));
        Assert.Contains(await service.RecentAsync(), value => value.Id == healthy.Id);
        await service.InitializeAsync();
        Assert.True(await service.HasUnfinishedSessionsAsync());
        if (state == BatchRecoveryState.Interrupted)
            Assert.Equal(BatchEntryStatus.Pending, (await f.Store.LoadAsync(damaged.Id)).Snapshot()[0].Status);
        Assert.Equal(original.Keys.Order(), Directory.GetFiles(dir).Order());
        foreach (var (path, bytes) in original) Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task BatchRecoveryStopsBeforeReplacementWhenCancelledFullOrBackupDoesNotMatch()
    {
        await using var f = new Fixture(); using var service = f.Service();
        var session = await service.ImportTextAsync("https://example.test/recovery");
        var journal = Path.Combine(RecoveryFolder(f, session), "updates.jsonl");
        var row = Assert.Single(session.Snapshot()); row.Revision++;
        await f.Store.SaveEntryAsync(session, row);
        await File.WriteAllTextAsync(journal, (await File.ReadAllTextAsync(journal)).TrimEnd('\r', '\n'));
        var original = await File.ReadAllBytesAsync(journal);
        var backup = journal + ".backup-" + Convert.ToHexString(SHA256.HashData(original));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Store.RepairAsync(session.Id,
            stage => { if (stage == DiagnosticStage.Replace) cancellation.Cancel(); }, cancellation.Token));
        Assert.Equal(original, await File.ReadAllBytesAsync(journal));
        Assert.Equal(original, await File.ReadAllBytesAsync(backup));
        var full = await Assert.ThrowsAsync<IOException>(() => f.Store.RepairAsync(session.Id,
            stage => { if (stage == DiagnosticStage.Replace) throw new IOException("simulated", unchecked((int)0x80070070)); }, default));
        Assert.Equal(BatchRecoveryReason.StorageFull, BatchSessionStore.ErrorReason(full));
        Assert.Equal(original, await File.ReadAllBytesAsync(journal));
        await File.WriteAllTextAsync(backup, "unverified");
        await Assert.ThrowsAsync<IOException>(() => service.RepairAsync(session.Id));
        Assert.Equal(original, await File.ReadAllBytesAsync(journal));
        Assert.Equal("unverified", await File.ReadAllTextAsync(backup));
    }

    [Fact]
    public async Task BatchRecoveryDistinguishesSharingAndKeepsUpdateAdmissionClosedForCompletedCorruption()
    {
        await using var f = new Fixture(); using var service = f.Service();
        var session = await service.ImportTextAsync("https://example.test/locked");
        var header = Path.Combine(RecoveryFolder(f, session), "session.json");
        await using (var handle = File.Open(header, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(BatchRecoveryReason.FileLocked, (await f.Store.InspectAsync(session.Id)).Reason);
            Assert.True(await service.HasUnfinishedSessionsAsync());
        }
        var row = Assert.Single(session.Snapshot()); row.Status = BatchEntryStatus.Completed; row.Revision++;
        await f.Store.SaveEntryAsync(session, row);
        session.WorkflowPhase = BatchWorkflowPhase.Completed;
        await f.Store.SaveSessionAsync(session);
        Assert.False(await service.HasUnfinishedSessionsAsync());
        File.Delete(Path.Combine(RecoveryFolder(f, session), "updates.jsonl"));
        Assert.Equal(BatchRecoveryReason.MissingUpdates, (await f.Store.InspectAsync(session.Id)).Reason);
        Assert.True(await service.HasUnfinishedSessionsAsync());
        Assert.Equal(BatchRecoveryReason.AccessDenied, BatchSessionStore.ErrorReason(new UnauthorizedAccessException()));
        Assert.Equal(BatchRecoveryReason.VolumeUnavailable, BatchSessionStore.ErrorReason(new DriveNotFoundException()));
    }

    [Theory]
    [InlineData("queue")]
    [InlineData("history")]
    [InlineData("unknown")]
    public async Task BatchRecoveryRestoresCheckpointedIdentityAndNeverRepeatsAnUncertainAdmission(string evidence)
    {
        await using var f = new Fixture();
        using var previous = new BatchImportService(f.Store, (_, _) => throw new InvalidOperationException(), f.Queue, f.Settings, new NullAppLogger());
        var session = await previous.ImportTextAsync("https://example.test/handoff");
        var row = Assert.Single(session.Snapshot());
        row.Status = BatchEntryStatus.Validating;
        row.AdmissionPending = true;
        row.Revision++;
        await f.Store.SaveEntriesAsync(session, [row], durable: true);
        previous.Dispose();
        if (evidence == "queue")
        {
            var metadata = Metadata(row.Url);
            var preset = QualityPreset.Find(row.Quality);
            var job = DownloadQueueItem.FromMetadata(metadata, preset, FormatSelector.Select(metadata, preset, row.Container),
                row.Container, row.Range, f.Settings.Current.SubtitleDefaults.Copy(), f.Settings.Current.SponsorBlockDefaults.Copy());
            job.Id = row.Id;
            f.Queue.AddRangeSkippingDuplicates([job]);
            await f.Queue.CheckpointBeforeStartAsync(default);
        }
        var canonical = new DownloadQueueService(new QueuePersistenceService(f.Paths, new NullAppLogger()), new NullAppLogger(), f.Settings);
        await canonical.LoadAsync();
        using var next = new BatchImportService(f.Store, (_, _) => throw new InvalidOperationException("Do not re-analyze uncertain rows."),
            canonical, f.Settings, new NullAppLogger(), () => evidence == "history" ? new HashSet<Guid> { row.Id } : new HashSet<Guid>());
        await next.InitializeAsync();
        var reopened = await next.OpenAsync(session.Id);
        var result = Assert.Single(reopened.Snapshot());
        if (evidence == "unknown")
        {
            Assert.True(result.AdmissionPending);
            Assert.Equal(BatchEntryStatus.Failed, result.Status);
            Assert.Equal(BatchRecoveryState.ManualRecoveryRequired, (await f.Store.InspectAsync(session.Id)).State);
        }
        else
        {
            Assert.False(result.AdmissionPending);
            Assert.Equal(row.Id, result.QueueItemId);
            Assert.Equal(evidence == "queue" ? BatchEntryStatus.AddedToQueue : BatchEntryStatus.Completed, result.Status);
        }
        var journal = Path.Combine(RecoveryFolder(f, session), "updates.jsonl");
        var stable = await File.ReadAllBytesAsync(journal);
        Assert.Equal(0, await next.AddReadyAsync(reopened));
        await next.RefreshQueueAsync(reopened);
        Assert.Equal(stable, await File.ReadAllBytesAsync(journal));
        Assert.Equal(evidence == "queue" ? 1 : 0, canonical.Snapshot().Count);
        await next.StopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchRecoveryReadsHistoricalSchemaOneBeforeAndAfterWorkflowWasIntroduced(bool candidate)
    {
        await using var f = new Fixture(); using var service = f.Service();
        var id = Guid.NewGuid();
        var folder = Path.Combine(f.Root, "Batch", id.ToString("N"));
        Directory.CreateDirectory(folder);
        var phase = candidate ? "" : ",\"workflowPhase\":0";
        await File.WriteAllTextAsync(Path.Combine(folder, "session.json"),
            $"{{\"schemaVersion\":1,\"id\":\"{id}\",\"fileName\":\"v1.3.txt\",\"analysisWorkers\":3,\"importedCount\":1{phase}}}");
        var rowId = Guid.NewGuid();
        await File.WriteAllLinesAsync(Path.Combine(folder, "entries.jsonl"),
            [$"{{\"id\":\"{rowId}\",\"ordinal\":1,\"url\":\"https://example.test/legacy\",\"identity\":\"https://example.test/legacy\",\"status\":0,\"revision\":0}}"]);
        var loaded = await f.Store.LoadAsync(id);
        Assert.Equal((id, rowId), (loaded.Id, Assert.Single(loaded.Snapshot()).Id));
        Assert.Equal(candidate, loaded.LegacyAdmissionIds);
        Assert.Equal(BatchRecoveryState.Healthy, (await f.Store.InspectAsync(id)).State);
    }

    [Fact]
    public async Task BatchRecoveryCorrelatesJsonLinesWithoutWritingSessionOrUserData()
    {
        await using var f = new Fixture();
        var logDirectory = Path.Combine(f.Root, "recovery-diagnostics");
        var privateUrl = "https://example.test/private-recovery-sentinel";
        Guid id;
        using (var logger = new FileAppLogger(logDirectory))
        using (var service = new BatchImportService(f.Store, (_, _) => throw new InvalidOperationException(), f.Queue, f.Settings, logger))
        {
            var session = await service.ImportTextAsync(privateUrl);
            id = session.Id;
            var row = Assert.Single(session.Snapshot()); row.Revision++;
            await f.Store.SaveEntryAsync(session, row);
            var journal = Path.Combine(RecoveryFolder(f, session), "updates.jsonl");
            await File.WriteAllTextAsync(journal, (await File.ReadAllTextAsync(journal)).TrimEnd('\r', '\n'));
            Assert.Equal(BatchRecoveryState.Recoverable, Assert.Single(await service.ScanRecoveryAsync()).State);
            Assert.Equal(BatchRecoveryState.Healthy, (await service.RepairAsync(id)).State);
            using var stopped = new CancellationTokenSource();
            stopped.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ScanRecoveryAsync(token: stopped.Token));
            await service.StopAsync();
        }
        var lines = Directory.GetFiles(logDirectory, "MTD-events-v?-*.log").SelectMany(File.ReadLines).ToArray();
        var all = string.Join("\n", lines);
        Assert.DoesNotContain(privateUrl, all);
        Assert.DoesNotContain("private-recovery-sentinel", all);
        Assert.DoesNotContain("mtd-batch-test", all);
        Assert.DoesNotContain(id.ToString("N"), all, StringComparison.OrdinalIgnoreCase);
        var events = lines.Select(DiagnosticRecord.ReadForExport).OfType<DiagnosticRecord>().ToArray();
        var repair = Assert.Single(events, item => item.Stage == DiagnosticStage.Recover && item.Outcome == DiagnosticOutcome.Started);
        Assert.NotNull(repair.OperationId);
        var correlated = events.Where(item => item.OperationId == repair.OperationId).ToArray();
        Assert.Contains(correlated, item => item.Stage == DiagnosticStage.VerifyBackup);
        Assert.Contains(correlated, item => item.Stage == DiagnosticStage.VerifyInstallation);
        Assert.Contains(correlated, item => item.Stage == DiagnosticStage.Recover && item.Outcome == DiagnosticOutcome.Completed);
        Assert.Contains(events, item => item.Stage == DiagnosticStage.Scan && item.Outcome == DiagnosticOutcome.Cancelled);
    }

    [Fact]
    public async Task BatchRecoveryKeepsSixSettledSessionsAndTheQueueByteIdenticalOnSecondStartup()
    {
        await using var f = new Fixture();
        var sessions = new List<BatchImportSession>();
        var completed = new HashSet<Guid>();
        using (var previous = new BatchImportService(f.Store, (_, _) => throw new InvalidOperationException(), f.Queue, f.Settings, new NullAppLogger()))
        {
            for (var index = 0; index < 6; index++)
            {
                var url = $"https://example.test/group/{index}";
                var session = await previous.ImportTextAsync($"{url}/one\n{url}/two");
                sessions.Add(session);
                var rows = session.Snapshot();
                foreach (var row in rows)
                {
                    row.Status = BatchEntryStatus.Duplicate;
                    row.QueueItemId = row.Id;
                    completed.Add(row.Id);
                }
                var baseFile = Path.Combine(RecoveryFolder(f, session), "entries.jsonl");
                await File.WriteAllLinesAsync(baseFile, rows.Select(row => JsonSerializer.Serialize(row, new JsonSerializerOptions(JsonDefaults.Options) { WriteIndented = false })));
            }
        }
        await f.Queue.SaveAsync();
        var files = sessions.SelectMany(session => Directory.GetFiles(RecoveryFolder(f, session))).ToArray();
        var originals = files.ToDictionary(path => path, File.ReadAllBytes);
        var initial = sessions.ToDictionary(session => session.Id, session => session.Snapshot());
        var queueFile = f.Paths.QueueFile;
        var queueBytes = File.Exists(queueFile) ? await File.ReadAllBytesAsync(queueFile) : null;
        await Initialize();
        foreach (var session in sessions)
        {
            var actual = await f.Store.LoadAsync(session.Id);
            Assert.Equal(BatchWorkflowPhase.Completed, actual.WorkflowPhase);
            Assert.All(actual.Snapshot(), row =>
            {
                Assert.Equal(row.Id, row.QueueItemId);
                Assert.Equal(1, row.Revision);
                Assert.Equal(BatchEntryStatus.Completed, row.Status);
                Assert.Equal(initial[session.Id].Single(original => original.Id == row.Id).Url, row.Url);
            });
        }
        var settled = sessions.SelectMany(session => Directory.GetFiles(RecoveryFolder(f, session))).ToDictionary(path => path, File.ReadAllBytes);
        Assert.Equal(18, settled.Count);
        await Initialize();
        foreach (var (path, bytes) in settled) Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        foreach (var (path, bytes) in originals.Where(pair => Path.GetFileName(pair.Key) == "entries.jsonl"))
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(queueBytes, File.Exists(queueFile) ? await File.ReadAllBytesAsync(queueFile) : null);

        async Task Initialize()
        {
            using var service = new BatchImportService(f.Store, (_, _) => throw new InvalidOperationException(), f.Queue, f.Settings,
                new NullAppLogger(), () => completed);
            await service.InitializeAsync();
            Assert.False(await service.HasUnfinishedSessionsAsync());
            await service.StopAsync();
        }
    }

    private static string RecoveryFolder(Fixture fixture, BatchImportSession session)
        => Path.Combine(fixture.Root, "Batch", session.Id.ToString("N"));

    private sealed class RecoveryProgress : IProgress<BatchRecoveryProgress>
    {
        public List<BatchRecoveryProgress> Values { get; } = [];
        public void Report(BatchRecoveryProgress value) => Values.Add(value);
    }
}
