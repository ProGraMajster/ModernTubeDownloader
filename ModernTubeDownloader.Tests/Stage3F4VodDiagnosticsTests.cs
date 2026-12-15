using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3F4Vod")]
    public async Task AdvancedVodLogsSeparateSlowProgressStallsUnknownCountersNewStreamsAndAttempts()
    {
        var profile = AppPaths.Create(Path.Combine(root, "vod-diagnostics"));
        profile.EnsureCreated();
        var settings = new SettingsService(profile, new NullAppLogger());
        await settings.LoadAsync();
        settings.Current.Diagnostics.Advanced = true;
        await settings.SaveAsync();
        var clock = new DeadlineTestClock();
        var file = new FileAppLogger(profile.LogDirectory, new(), clock);
        var logger = new VodRecordingLogger(file);
        using var services = AppServices.CreateCore(profile, new HttpClient(new QueueFixtureOffline()), null, null, null,
            true, "1.5.0", startupLogger: file);
        file.SetSupport(DiagnosticModule.Downloads, TimeSpan.FromSeconds(1));
        var job = Guid.NewGuid();
        var otherJob = Guid.NewGuid();
        using (var attempt = new VodAttemptDiagnostics(logger, job, 1, clock))
        using (var other = new VodAttemptDiagnostics(logger, otherJob, 1, clock))
        {
            attempt.SetPhase(DownloadStatus.DownloadingVideo);
            other.SetPhase(DownloadStatus.DownloadingVideo);
            using var correlation = ProcessLogContext.Begin(job, 1, "download", attempt);
            var item = new DownloadQueueItem();
            var progress = DownloadJobExecutor.CreateDownloadProgress((mutate, persist) =>
            {
                Assert.False(persist);
                mutate(item);
            }, DownloadStatus.DownloadingVideo, "Synthetic");
            var estimator = new DownloadTransferEstimator(clock);
            void Report(long? bytes, string identity = "fixture-video") =>
                progress.Report(estimator.Observe(new(0, bytes, null, null, null, "downloading") { TransferStream = identity }));
            Report(16_777_216);
            clock.Advance(TimeSpan.FromSeconds(15));
            Assert.Null(file.Support);
            file.EndExpiredSupport();
            Report(16_777_224);
            clock.Advance(TimeSpan.FromSeconds(15));
            Report(16_777_224);
            clock.Advance(TimeSpan.FromSeconds(15));
            clock.Advance(TimeSpan.FromSeconds(15));
            Report(30);
            clock.Advance(TimeSpan.FromSeconds(15));
            Report(40, "fixture-audio");
            clock.Advance(TimeSpan.FromSeconds(15));
            Report(null, "fixture-audio");
            attempt.SetPhase(DownloadStatus.DownloadingAudio);
            clock.Advance(TimeSpan.FromSeconds(15));
            Assert.Equal(8, item.ObservedTransferBytes);
            attempt.Finish(DiagnosticOutcome.Failed);
            other.Finish(DiagnosticOutcome.Cancelled);
        }
        using (var retry = new VodAttemptDiagnostics(logger, job, 2, clock))
        {
            retry.SetPhase(DownloadStatus.DownloadingAudio);
            retry.Observe(new(0, 1000, null, null, null, "downloading") { Measurement = VodMeasurement.Baseline });
            clock.Advance(TimeSpan.FromSeconds(15));
            retry.Finish(DiagnosticOutcome.Completed);
        }
        var ended = logger.Events.Count;
        clock.Advance(TimeSpan.FromMinutes(40));
        Assert.Equal(ended, logger.Events.Count);
        var progressRows = logger.Events.Where(entry => entry.Outcome == DiagnosticOutcome.Progress && entry.ParentOperationId == job &&
            entry.Vod is not null && entry.Attempt == 1).Select(entry => entry.Vod!).ToArray();
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.Baseline, IntervalBytes: null, TotalKnown: false });
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.Measured, IntervalBytes: 8, TotalKnown: false });
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.Measured, IntervalBytes: 0 });
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.Unknown, IntervalBytes: null, LastProgressMs: >= 30_000 });
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.CounterReset, Resets: 1 });
        Assert.Contains(progressRows, row => row is { Measurement: VodMeasurement.StreamChanged, StreamChanges: 1 });
        Assert.Contains(progressRows, row => row is { Phase: VodPhase.Audio, TotalObservedBytes: 8 });
        Assert.All(logger.Events.Where(entry => entry.ParentOperationId == otherJob || entry.Attempt == 2),
            entry => Assert.Equal(0, entry.Vod!.TotalObservedBytes));
        Assert.Contains(logger.Events, entry => entry is { Attempt: 2, Outcome: DiagnosticOutcome.Completed });

        var old = DiagnosticRecord.Create(new(DiagnosticModule.Tools, DiagnosticStage.Run, DiagnosticOutcome.Completed,
            Counts: new(Errors: 40, ExitCode: 0)), Guid.NewGuid(), "1.4.1") with { SchemaVersion = 1 };
        var oldFile = Path.Combine(profile.RootDirectory, "legacy-stdout.jsonl");
        var partialOperation = Guid.NewGuid();
        var tail = DiagnosticRecord.Create(new(DiagnosticModule.Downloads, DiagnosticStage.Sample, DiagnosticOutcome.Progress,
            OperationId: partialOperation, ParentOperationId: job) { Vod = progressRows[2] }, file.SessionId, "1.5.0");
        await File.WriteAllLinesAsync(oldFile, new[] { old, old with { SchemaVersion = 2 }, tail }
            .Select(record => JsonSerializer.Serialize(record, DiagnosticRecord.Json)));
        await File.AppendAllTextAsync(oldFile, "{");
        var stats = new DiagnosticReadStats();
        var parsed = new List<DiagnosticRecord>();
        await foreach (var record in DiagnosticLogReader.ReadAsync(new FileInfo(oldFile), stats, default)) parsed.Add(record);
        Assert.All(parsed.Where(record => record.Module == DiagnosticModule.Tools), record =>
        {
            Assert.Equal(40, record.StderrRows);
            Assert.Equal(0, record.Counts?.ExitCode);
        });
        Assert.Equal(2, parsed.Count(record => record.Module == DiagnosticModule.Tools));
        var partial = Assert.Single(parsed, record => record.OperationId == partialOperation);
        var operation = new DiagnosticAnalysis.OperationBuilder(partial);
        operation.Add(partial);
        var incomplete = operation.Build(partialOperation, []);
        Assert.Equal(DiagnosticOperationStatus.EndUnconfirmed, incomplete.Status);
        Assert.Null(incomplete.End);
        Assert.Equal(1, stats.Incomplete);
        // Flush the writer before exercising the real redacted export from these logs.
        file.Dispose();
        var archivePath = Path.Combine(profile.RootDirectory, "vod-diagnostics.zip");
        await services.Diagnostics.ExportAsync(archivePath, new DiagnosticFilter(Module: DiagnosticModule.Downloads), default);
        using var archive = ZipFile.OpenRead(archivePath);
        var exported = new List<DiagnosticRecord>();
        foreach (var entry in archive.Entries.Where(entry => entry.Name.EndsWith(".jsonl", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            while (await reader.ReadLineAsync() is { } line) exported.Add(JsonSerializer.Deserialize<DiagnosticRecord>(line, DiagnosticRecord.Json)!);
        }
        Assert.Contains(exported, entry => entry.SchemaVersion == 2 && entry.ParentOperationId == job && entry.Vod?.IntervalBytes == 8);
        Assert.DoesNotContain("fixture-video", JsonSerializer.Serialize(exported));
        SaveSamples("vod-sampling", progressRows);
        if (Environment.GetEnvironmentVariable("MTD_STAGE3F4_EVIDENCE") is { Length: > 0 } evidence)
            await File.WriteAllTextAsync(Path.Combine(evidence, "vod-incomplete.json"),
                JsonSerializer.Serialize(new { incomplete.Status, incomplete.End, stats.Incomplete }, DiagnosticRecord.Json));
        await services.Tools.StopAsync();
    }

    [Fact]
    [Trait("Fixture", "Stage3F4Vod")]
    public async Task RunnerRecordsActualProcessExitBeforeStdoutDrainAndTreatsSuccessfulStderrAsLines()
    {
        Directory.CreateDirectory(root);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        using var releaseReader = new ManualResetEventSlim();
        var logger = new VodRecordingLogger();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        logger.Observed = entry =>
        {
            if (entry.Vod?.Process == VodProcessState.Running) running.TrySetResult();
            if (entry.Vod is { Process: VodProcessState.Exited, StdoutPending: true }) draining.TrySetResult();
        };
        var clock = new DeadlineTestClock();
        var job = Guid.NewGuid();
        using var attempt = new VodAttemptDiagnostics(logger, job, 1, clock);
        using var context = ProcessLogContext.Begin(job, 1, "download", attempt);
        attempt.SetPhase(DownloadStatus.Merging);
        var marker = Path.Combine(root, "release-diagnostic-fixture");
        var run = Task.Run(() => new AsyncProcessRunner(logger).RunAsync(new(CoreTests.FakeToolPath(),
            ["--vod-diagnostics-fixture", marker, "complete"],
            StandardOutputLine: _ => releaseReader.Wait(limit.Token)), limit.Token));
        try
        {
            await running.Task.WaitAsync(limit.Token);
            await File.WriteAllTextAsync(marker, "", limit.Token);
            await draining.Task.WaitAsync(limit.Token);
            Assert.False(run.IsCompleted);
            clock.Advance(TimeSpan.FromSeconds(15));
            Assert.Contains(logger.Events, row => row.Vod is { Process: VodProcessState.Exited, StdoutPending: true, LastStdoutMs: >= 15000 });
        }
        finally { releaseReader.Set(); }
        var result = await run.WaitAsync(limit.Token);
        Assert.True(result.IsSuccess);
        var completed = Assert.Single(logger.Events, row => row.Module == DiagnosticModule.Tools &&
            row.Stage == DiagnosticStage.Run && row.Outcome == DiagnosticOutcome.Completed);
        Assert.Null(completed.Counts!.Errors);
        Assert.Equal(40, completed.Counts.StderrRecords);
        Assert.Equal(0, completed.Counts.ExitCode);
        Assert.Contains(logger.Events, row => row.Vod is { Process: VodProcessState.Drained, StdoutPending: false, StderrPending: false });
        SaveSamples("vod-tool-drain", logger.Events.Where(row => row.Vod?.Process is not null).Select(row => row.Vod!));

        var cancelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        logger.Observed = entry => { if (entry.Vod?.Process == VodProcessState.Running) cancelStarted.TrySetResult(); };
        var cancelled = new AsyncProcessRunner(logger).RunAsync(new(CoreTests.FakeToolPath(),
            ["--vod-diagnostics-fixture", marker, "cancel"]), cancel.Token);
        await cancelStarted.Task.WaitAsync(limit.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(limit.Token));
        Assert.Contains(logger.Events, row => row.Module == DiagnosticModule.Tools && row.Outcome == DiagnosticOutcome.Cancelled);
        attempt.Finish(DiagnosticOutcome.Cancelled);
        Assert.DoesNotContain("SECRET-FIXTURE", JsonSerializer.Serialize(logger.Events));
    }

    private static void SaveSamples(string name, IEnumerable<VodTransferSample> samples)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3F4_EVIDENCE") is not { Length: > 0 } evidence) return;
        Directory.CreateDirectory(evidence);
        File.WriteAllLines(Path.Combine(evidence, name + ".jsonl"), samples.Select(sample => JsonSerializer.Serialize(sample, DiagnosticRecord.Json)));
    }

    private sealed class VodRecordingLogger(FileAppLogger? output = null) : IAppLogger
    {
        internal ConcurrentQueue<DiagnosticEvent> Events { get; } = new();
        internal Action<DiagnosticEvent>? Observed { get; set; }
        public bool IsEnabled(DiagnosticLevel level) => true;
        public void Event(DiagnosticEvent entry) { Events.Enqueue(entry); output?.Event(entry); Observed?.Invoke(entry); }
        public void Info(string message, string file = "", string member = "") { }
        public void Warning(string message, string file = "", string member = "") { }
        public void Error(string message, Exception? exception = null, string file = "", string member = "") { }
    }
}
