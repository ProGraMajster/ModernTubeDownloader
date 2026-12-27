using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    public async Task BatchIncidentTracksMissingFoldersUntilConfirmedRecoveryIncludingRotation()
    {
        var p = AppPaths.Create(Path.Combine(root, "batch-incident"));
        var batchRoot = Path.Combine(p.RootDirectory, "Batch");
        Guid lost;
        using (var seed = BatchServices(p))
        {
            lost = (await seed.Batch.ImportTextAsync("https://example.test/one")).Id;
            await seed.Batch.ImportTextAsync("https://example.test/healthy");
            await seed.ShutdownAsync();
        }
        var header = Path.Combine(Folder(batchRoot, lost), "session.json");
        var retained = Path.Combine(p.RootDirectory, "saved");
        File.Move(header, retained);
        var orphans = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in orphans) Directory.CreateDirectory(Folder(batchRoot, id));
        var stopped = Guid.NewGuid();
        await AtomicJsonFile.WriteAsync(Path.Combine(Folder(batchRoot, stopped), "import-terminal.json"),
            new { SchemaVersion = 1, SessionId = stopped, Outcome = "Cancelled", QueueAdmission = false, RecordedAt = DateTimeOffset.UtcNow });
        var before = Hashes(batchRoot);
        await Verify(4, DiagnosticLevel.Warn);
        await Verify(4, DiagnosticLevel.Info);
        using (var rotate = new FileAppLogger(p.LogDirectory, new(FileBytes: 1500), TimeProvider.System))
            for (int i = 0; i < 15; i++) rotate.Event(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Completed));
        Assert.True(Directory.GetFiles(p.LogDirectory, "*.log").Length > 4);
        await Verify(4, DiagnosticLevel.Info);
        Assert.Equal(before, Hashes(batchRoot));
        File.Move(retained, header);
        await Verify(3, DiagnosticLevel.Info);
        File.Move(header, retained);
        await Verify(4, DiagnosticLevel.Warn);
        File.Move(retained, header);
        foreach (var id in orphans) Directory.Move(Folder(batchRoot, id), Folder(p.RootDirectory, id));
        await Verify(0, null);
        File.Move(header, retained);
        await Verify(1, DiagnosticLevel.Warn);
        await Verify(1, DiagnosticLevel.Info);
        // Same count does not imply the same incident.
        File.Move(retained, header);
        Directory.Move(Folder(p.RootDirectory, orphans[0]), Folder(batchRoot, orphans[0]));
        await Verify(1, DiagnosticLevel.Warn);

        async Task Verify(int count, DiagnosticLevel? level)
        {
            Guid session;
            using (var app = BatchServices(p))
            {
                session = app.Diagnostics.SessionId;
                Assert.Equal(count, app.Batch.LastRecoveryAttention);
                var rows = await app.Batch.ScanRecoveryAsync();
                Assert.Equal(count, rows.Count(r => r.Reason == BatchRecoveryReason.MissingManifest));
                Assert.Equal(BatchRecoveryReason.TerminalImport, rows.Single(r => r.SessionId == stopped).Reason);
                Assert.Empty(app.Queue.Snapshot());
                await app.ShutdownAsync();
            }
            var records = await new DiagnosticLogReader(p).PageAsync(new(Module: DiagnosticModule.Batch, Session: session), 0, 100, default);
            var events = records.Events.Where(e => e.Reason == DiagnosticReason.BATCH_MANIFEST_MISSING).ToArray();
            if (level is null) Assert.Empty(events);
            else
            {
                var cause = Assert.Single(events);
                Assert.Equal(level, cause.LogLevel);
                if (level == DiagnosticLevel.Info)
                    Assert.DoesNotContain(records.Events, e => e.Stage == DiagnosticStage.Recover && e.LogLevel == DiagnosticLevel.Warn);
            }
        }
    }

    [Fact]
    public async Task BatchIncidentManualScanCanCloseButCannotAcknowledgeANewLoss()
    {
        var p = AppPaths.Create(Path.Combine(root, "manual-incident"));
        var orphan = Folder(Path.Combine(p.RootDirectory, "Batch"), Guid.NewGuid());
        var outside = Path.Combine(p.RootDirectory, "saved");
        using (var app = BatchServices(p))
        {
            Directory.CreateDirectory(orphan);
            Assert.Single(await app.Batch.ScanRecoveryAsync());
            await app.ShutdownAsync();
        }
        await Start(DiagnosticLevel.Warn);
        await Start(DiagnosticLevel.Info, close: true);
        Directory.Move(outside, orphan);
        await Start(DiagnosticLevel.Warn);

        async Task Start(DiagnosticLevel expected, bool close = false)
        {
            Guid id;
            using (var app = BatchServices(p))
            {
                id = app.Diagnostics.SessionId;
                Assert.Equal(1, app.Batch.LastRecoveryAttention);
                if (close)
                {
                    Directory.Move(orphan, outside);
                    Assert.Empty(await app.Batch.ScanRecoveryAsync());
                }
                await app.ShutdownAsync();
            }
            var log = await new DiagnosticLogReader(p).PageAsync(new(Module: DiagnosticModule.Batch, Session: id), 0, 100, default);
            Assert.Equal(expected, Assert.Single(log.Events, e => e.Reason == DiagnosticReason.BATCH_MANIFEST_MISSING).LogLevel);
        }
    }

    [Fact]
    public async Task BatchIncidentDoesNotReportAnActiveWriterAndRetainsCrashEvidence()
    {
        var p = AppPaths.Create(Path.Combine(root, "batch-concurrent"));
        p.EnsureCreated();
        var store = new BatchSessionStore(Path.Combine(p.RootDirectory, "Batch"));
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<BatchImportEntry> Rows()
        {
            writing.SetResult();
            await ready.Task;
            yield return new() { Url = "https://example.test/item", Ordinal = 1 };
        }
        var import = store.CreateAsync(new(), Rows(), default);
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var reader = new BatchSessionStore(Path.Combine(p.RootDirectory, "Batch"));
        var scan = reader.ScanAsync(null, default);
        ready.SetResult();
        await import;
        Assert.Equal(BatchRecoveryState.Healthy, Assert.Single(await scan).State);
        var orphan = Directory.CreateDirectory(Path.Combine(p.RootDirectory, "Batch", Guid.NewGuid().ToString("N")));
        var partial = Path.Combine(orphan.FullName, "entries.tmp");
        await File.WriteAllTextAsync(partial, Line(new() { Url = "https://example.test/partial", Ordinal = 1 }) + "\n");
        var rows = await reader.ScanAsync(null, default);
        var left = Assert.Single(rows, r => r.Reason == BatchRecoveryReason.MissingManifest);
        Assert.Equal(BatchRecoveryState.PartiallyRecoverable, left.State);
        Assert.True(File.Exists(partial));
    }
}
