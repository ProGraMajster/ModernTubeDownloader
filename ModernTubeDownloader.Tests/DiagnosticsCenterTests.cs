using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Tests;

public sealed class DiagnosticsCenterTests
{
    [Fact]
    public async Task ReaderFiltersEverySafeFieldAndIgnoresUnsupportedAndPrivateContent()
    {
        using var fixture = new LogFixture();
        var session = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var record = DiagnosticRecord.Create(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Failed,
            DiagnosticLevel.Error, operation, Exception: new UnauthorizedAccessException()), session, "1.4.0-dev.1") with
        { CallSite = "private-sentinel", EventName = "private-sentinel", TargetVersion = "private-sentinel" };
        var old = record with { Timestamp = record.Timestamp.AddHours(-2) };
        var unknown = record with { SchemaVersion = 99 };
        var damagedTimestamp = record with { Timestamp = DateTimeOffset.MinValue.AddMinutes(3), DurationMs = 600000 };
        var other = record with { OperationId = Guid.NewGuid() };
        var path = fixture.Log(session, 1);
        await File.WriteAllTextAsync(path, Wire(old) + "\n" + Wire(unknown) + "\n" + Wire(damagedTimestamp) + "\n{\n" + Wire(other) + "\n" +
            Wire(record) + "\n" + Wire(record));
        var query = new DiagnosticFilter(DiagnosticLevel.Error, DiagnosticModule.Batch, record.Timestamp.AddMinutes(-1),
            record.Timestamp.AddMinutes(1), EventName: "Batch.Recover.Failed", Operation: operation, Session: session,
            Outcome: DiagnosticOutcome.Failed, Exception: DiagnosticError.AccessDenied, HResult: record.HResult, Search: "recover");
        var page = await fixture.Reader.PageAsync(query, 0, 40, default);
        var found = Assert.Single(page.Events);
        Assert.Equal("Batch.Recover.Failed", found.EventName);
        Assert.Null(found.CallSite);
        Assert.Null(found.TargetVersion);
        Assert.Equal(3, page.ReadStats.Malformed);
        Assert.Equal(1, page.ReadStats.Incomplete);
        Assert.Single((await fixture.Reader.PageAsync(query with { EventId = found.EventId }, 0, 2, default)).Events);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Reader.PageAsync(query, 0, 40, new(true)));
        Assert.Contains("private-sentinel", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ReaderKeepsTheCurrentPrefixDuringRotationAndReadsNewSegmentsOnRefresh()
    {
        using var fixture = new LogFixture();
        var session = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var record = DiagnosticRecord.Create(new(DiagnosticModule.Batch, DiagnosticStage.Recover,
            DiagnosticOutcome.Progress, OperationId: operation, Counts: new(Code: 1)), session, "1.4.0-dev.1");
        var file = fixture.Log(session, 1);
        await File.WriteAllTextAsync(file, Wire(record) + "\n" + Wire(record with { Counts = new(Code: 2) }) + "\n");
        var stats = new DiagnosticReadStats();
        await using var reading = DiagnosticLogReader.ReadAsync(new FileInfo(file), stats, default).GetAsyncEnumerator();
        Assert.True(await reading.MoveNextAsync());
        Assert.Equal(2, reading.Current.Counts!.Code);
        var rotated = file + ".old";
        File.Move(file, rotated);
        await File.WriteAllTextAsync(fixture.Log(session, 2), Wire(record with { Counts = new(Code: 3) }) + "\n");
        Assert.True(await reading.MoveNextAsync());
        Assert.Equal(1, reading.Current.Counts!.Code);
        Assert.False(await reading.MoveNextAsync());
        var refreshed = await fixture.Reader.PageAsync(new(), 0, 20, default);
        Assert.Equal(3, Assert.Single(refreshed.Events).Counts!.Code);
        var lost = new DiagnosticReadStats();
        await foreach (var _ in DiagnosticLogReader.ReadAsync(new FileInfo(file), lost, default)) Assert.Fail("A removed file produced an event.");
        Assert.Equal(1, lost.UnavailableFiles);
    }

    [Fact]
    public async Task FollowKeepsThePageAcrossUnchangedFilesAndUnmatchedAppends()
    {
        using var fixture = new LogFixture();
        var session = Guid.NewGuid();
        var path = fixture.Log(session, 1);
        var record = DiagnosticRecord.Create(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Progress),
            session, "1.4.0-dev.1");
        var filter = new DiagnosticFilter(Module: DiagnosticModule.Organizer);
        var line = Wire(record) + "\n";
        await File.WriteAllTextAsync(path, line);
        var before = fixture.Reader.CaptureSnapshot();
        Assert.True(await DiagnosticLogReader.CanKeepPageAsync(before, fixture.Reader.CaptureSnapshot(), filter, default));
        await File.AppendAllTextAsync(path, line);
        var after = fixture.Reader.CaptureSnapshot();
        Assert.True(await DiagnosticLogReader.CanKeepPageAsync(before, after, filter, default));
        var match = Wire(record with { Module = DiagnosticModule.Organizer }) + "\n";
        await File.AppendAllTextAsync(path, match);
        Assert.False(await DiagnosticLogReader.CanKeepPageAsync(after, fixture.Reader.CaptureSnapshot(), filter, default));
        await File.AppendAllTextAsync(path, "{");
        var partial = fixture.Reader.CaptureSnapshot();
        await File.AppendAllTextAsync(path, "}\n");
        Assert.False(await DiagnosticLogReader.CanKeepPageAsync(partial, fixture.Reader.CaptureSnapshot(), filter, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DiagnosticLogReader.CanKeepPageAsync(before, after, filter, new(true)));
        File.Delete(path);
        Assert.False(await DiagnosticLogReader.CanKeepPageAsync(before, fixture.Reader.CaptureSnapshot(), filter, default));
    }

    [Fact]
    public async Task OperationAnalysisUsesTheRootEndAndKeepsChildrenAndMissingTerminals()
    {
        using var fixture = new LogFixture();
        var session = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var startedOnly = Guid.NewGuid();
        var from = DateTimeOffset.UtcNow.AddSeconds(-30);
        var log = new[]
        {
            Entry(parent, null, DiagnosticStage.Plan, DiagnosticOutcome.Requested, 0),
            Entry(parent, null, DiagnosticStage.Plan, DiagnosticOutcome.Started, 1),
            Entry(child, parent, DiagnosticStage.Match, DiagnosticOutcome.Started, 2),
            Entry(parent, null, DiagnosticStage.Scan, DiagnosticOutcome.Completed, 3),
            Entry(child, parent, DiagnosticStage.Match, DiagnosticOutcome.Completed, 4),
            Entry(startedOnly, null, DiagnosticStage.Plan, DiagnosticOutcome.Started, 5),
            Entry(startedOnly, null, DiagnosticStage.Scan, DiagnosticOutcome.Completed, 6),
            Entry(parent, null, DiagnosticStage.Plan, DiagnosticOutcome.Completed, 8)
        };
        await File.WriteAllLinesAsync(fixture.Log(session, 1), log.Select(Wire));
        var analysis = new DiagnosticAnalysis(fixture.Reader);
        var actual = await analysis.OperationsAsync(new(), default);
        var owner = Assert.Single(actual, value => value.Id == parent);
        Assert.Equal(DiagnosticOperationStatus.Completed, owner.Status);
        Assert.Equal(7000, owner.DurationMs);
        Assert.Equal(child, Assert.Single(owner.Children));
        Assert.Equal(parent, Assert.Single(actual, value => value.Id == child).Parent);
        var missing = Assert.Single(actual, value => value.Id == startedOnly);
        Assert.Equal(DiagnosticOperationStatus.Started, missing.Status);
        Assert.Null(missing.End);

        DiagnosticRecord Entry(Guid id, Guid? owner, DiagnosticStage stage, DiagnosticOutcome outcome, int seconds) =>
            DiagnosticRecord.Create(new(DiagnosticModule.Organizer, stage, outcome, OperationId: id, ParentOperationId: owner),
                session, "1.4.0-dev.1") with { Timestamp = from.AddSeconds(seconds) };
    }

    [Fact]
    public async Task UpdaterEvidenceDistinguishesFailedInstallationVerifiedRollbackAndRestart()
    {
        using var fixture = new LogFixture();
        var appSession = Guid.NewGuid();
        var runnerSession = Guid.NewGuid();
        var failed = Guid.NewGuid();
        var restart = Guid.NewGuid();
        var partial = Guid.NewGuid();
        var from = DateTimeOffset.UtcNow.AddMinutes(-1);
        await File.WriteAllLinesAsync(fixture.Log(appSession, 1),
        [
            Line(failed, appSession, DiagnosticStage.WaitForParent, DiagnosticOutcome.Requested, 0),
            Line(failed, runnerSession, DiagnosticStage.Checksum, DiagnosticOutcome.Completed, 1),
            Line(failed, runnerSession, DiagnosticStage.Installation, DiagnosticOutcome.Failed, 2, 2),
            Line(failed, runnerSession, DiagnosticStage.Result, DiagnosticOutcome.Completed, 3),
            Line(restart, runnerSession, DiagnosticStage.Installation, DiagnosticOutcome.Completed, 4),
            Line(restart, runnerSession, DiagnosticStage.Restart, DiagnosticOutcome.Failed, 5),
            Line(partial, runnerSession, DiagnosticStage.Installation, DiagnosticOutcome.Failed, 6, 1)
        ]);
        var rows = await new DiagnosticAnalysis(fixture.Reader).OperationsAsync(new(Module: DiagnosticModule.Updater), default);
        var rolledBack = Assert.Single(rows, item => item.Id == failed);
        Assert.Equal(DiagnosticOperationStatus.Failed, rolledBack.Status);
        Assert.Equal(2, rolledBack.RecoveryContext);
        Assert.Equal("1.4.0-dev.1", rolledBack.TargetVersion);
        Assert.Equal(DiagnosticStage.Restart, Assert.Single(rows, item => item.Id == restart).LastStage);
        Assert.Equal(1, Assert.Single(rows, item => item.Id == partial).RecoveryContext);

        string Line(Guid id, Guid session, DiagnosticStage stage, DiagnosticOutcome outcome, int seconds, long? context = null) =>
            Wire(DiagnosticRecord.Create(new(DiagnosticModule.Updater, stage, outcome,
                OperationId: id, Counts: new(Context: context)) { TargetVersion = "1.4.0-dev.1" }, session, "1.4.0-dev.1")
                with { Timestamp = from.AddSeconds(seconds) });
    }

    [Fact]
    public void DispatcherProbeHasOneCallbackAndPublishesThresholdsRecoveryAndReset()
    {
        var time = new FakeMonotonicClock();
        var dispatch = new Queue<Action>();
        var events = new List<DiagnosticEvent>();
        var monitor = new UiResponsivenessMonitor(dispatch.Enqueue, time, events.Add, () => new(WorkingSet: 8192));
        monitor.Poll(true);
        time.Advance(50);
        dispatch.Dequeue()();
        Assert.Equal(50, monitor.DelayMs);
        Assert.Empty(events);
        monitor.Poll(true);
        for (int i = 0; i < 11; i++)
        {
            time.Advance(1000);
            monitor.Poll(true);
            Assert.Single(dispatch);
        }
        Assert.Equal(new long?[] { 2_000, 5_000, 10_000 }, events.Select(value => value.Counts!.WaitMs));
        Assert.All(events, item => Assert.Equal(DiagnosticLevel.Warn, item.Level));
        dispatch.Dequeue()();
        Assert.Equal(DiagnosticOutcome.Completed, events[^1].Outcome);
        Assert.Equal(11_000, monitor.DelayMs);
        Assert.Single(events.Select(item => item.OperationId).Distinct());
        Assert.All(events, item => Assert.Equal(8192, item.Counts!.WorkingSet));
        monitor.Poll(true);
        monitor.Reset();
        monitor.Poll(true);
        Assert.Single(dispatch);
        dispatch.Dequeue()();
        Assert.Null(monitor.DelayMs);
        time.Advance(30_000);
        monitor.Poll(true);
        Assert.Empty(dispatch);
    }

    [Fact]
    public void PerformanceUsesBoundedWindowsAndRealProcessMetrics()
    {
        var history = new DiagnosticPerformanceHistory();
        var start = DateTimeOffset.UtcNow;
        for (var i = 0; i < 8000; i++) history.Add(new(start.AddSeconds(i), new(WorkingSet: i * 2, CpuPercent: i % 100)));
        var end = start.AddSeconds(7999);
        Assert.Equal(900, history.Read(TimeSpan.FromMinutes(15), end).Count);
        Assert.InRange(history.Read(TimeSpan.FromHours(1), end).Count, 59, 61);
        Assert.Equal(15998, history.Latest!.Counters.WorkingSet);
        using var process = Process.GetCurrentProcess();
        var state = DiagnosticProcessSampler.Read(process);
        Assert.True(state.WorkingSet > 0 && state.PrivateBytes > 0 && state.ManagedHeap > 0);
        Assert.True(state.Cpu >= TimeSpan.Zero);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(10000)]
    [InlineData(100000)]
    [InlineData(1000000)]
    public async Task DiagnosticReaderMeasuresBoundedLargeTimelines(int count)
    {
        using var fixture = new LogFixture();
        var bytes = Encoding.UTF8.GetBytes("""{"timestamp":"2026-11-29T12:00:00Z","logLevel":"Info","module":"Batch","stage":"Recover","outcome":"Progress","applicationSessionId":"36a2065c-1f7a-4327-a68c-3c74c2b10052","operationId":"d45f951d-d922-421f-a5fa-dff2f6c48624","applicationVersion":"1.4.0"}""" + "\n");
        const int PerFile = 100000;
        var block = new byte[bytes.Length * 1000];
        for (var i = 0; i < 1000; i++) bytes.CopyTo(block, i * bytes.Length);
        var run = Guid.NewGuid();
        for (var i = 0; i < count; i += PerFile)
        {
            await using var file = new FileStream(fixture.Log(run, i / PerFile + 1), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            for (var repeats = 0; repeats < Math.Min(count - i, PerFile) / 1000; repeats++) await file.WriteAsync(block);
        }
        Assert.InRange((long)bytes.Length * count, 0, 250L << 20);
        using var process = Process.GetCurrentProcess();
        var first = await MeasureAsync(() => fixture.Reader.PageAsync(new(), 0, 40, default));
        var next = await MeasureAsync(() => fixture.Reader.PageAsync(new(), 40, 40, default));
        var tail = await MeasureAsync(() => fixture.Reader.PageAsync(new(), count - 40, 40, default));
        var search = await MeasureAsync(() => fixture.Reader.PageAsync(new(Search: "not-present-in-fixture"), 0, 40, default));
        var operations = await MeasureAsync(() => new DiagnosticAnalysis(fixture.Reader).OperationsAsync(new(), default));
        Assert.Empty(search.Page.Events);
        Assert.Equal(count, Assert.Single(operations.Page).Events);
        Assert.Equal(40, first.Page.Events.Count);
        Assert.True(first.Page.HasMore);
        Assert.Equal(40, next.Page.Events.Count);
        Assert.Equal(40, tail.Page.Events.Count);
        Assert.False(tail.Page.HasMore);
        var evidence = Environment.GetEnvironmentVariable("MTD_STAGE5_EVIDENCE");
        if (!string.IsNullOrWhiteSpace(evidence))
        {
            Directory.CreateDirectory(evidence);
            var data = JsonSerializer.Serialize(new
            {
                count, fixtureBytes = count * bytes.Length, first = first.Performance, next = next.Performance, deepPage = tail.Performance, search = search.Performance, operations = operations.Performance
            }, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(evidence, $"reader-{count}.json"), data);
        }

        async Task<(T Page, Measure Performance)> MeasureAsync<T>(Func<Task<T>> call)
        {
            process.Refresh();
            var tick = Stopwatch.StartNew();
            var startCpu = process.TotalProcessorTime;
            var before = GC.GetTotalAllocatedBytes();
            var page = await call();
            tick.Stop();
            process.Refresh();
            return (page, new(tick.Elapsed.TotalMilliseconds, (process.TotalProcessorTime - startCpu).TotalMilliseconds,
                GC.GetTotalAllocatedBytes() - before, process.WorkingSet64, process.PrivateMemorySize64, GC.GetTotalMemory(false)));
        }
    }

    private sealed record Measure(double WallMs, double CpuMs, long Allocated, long WorkingSet, long PrivateBytes, long ManagedBytes);
    private static string Wire(DiagnosticRecord row) => JsonSerializer.Serialize(row, DiagnosticRecord.Json);
    private sealed class FakeMonotonicClock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => ticks;
        internal void Advance(long milliseconds) => ticks += milliseconds;
    }

    private sealed class LogFixture : IDisposable
    {
        private readonly AppPaths paths = AppPaths.Create(Path.Combine(Path.GetTempPath(), "mtd-logs-tests-" + Guid.NewGuid().ToString("N")));
        internal LogFixture() { paths.EnsureCreated(); Reader = new(paths); }
        internal DiagnosticLogReader Reader { get; }
        internal string Log(Guid session, int file) => Path.Combine(paths.LogDirectory, $"MTD-events-v1-20261129-{session:N}-{file:D6}.log");
        public void Dispose() => Directory.Delete(paths.RootDirectory, true);
    }
}
