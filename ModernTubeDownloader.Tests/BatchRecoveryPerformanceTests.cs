using System.Diagnostics;
using System.Text.Json;
using ModernTubeDownloader.Batch;

namespace ModernTubeDownloader.Tests;

public sealed partial class BatchImportTests
{
    [Theory]
    [Trait("Scenario", "BATCH-RECOVERY-PERF")]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(10000)]
    [InlineData(50000)]
    public async Task BatchRecoveryScansAndRepairsSyntheticLibraries(int count)
    {
        var evidence = Environment.GetEnvironmentVariable("MTD_STAGE4_EVIDENCE");
        await using var f = new Fixture(); using var service = f.Service();
        _ = await service.ImportTextAsync("https://example.test/healthy");
        var damaged = await service.ImportTextAsync("https://example.test/missing-marker");
        File.Delete(Path.Combine(RecoveryFolder(f, damaged), "session.json"));
        var input = string.Join('\n', Enumerable.Range(0, count).Select(index => $"https://example.test/media/{index}"));
        var session = await service.ImportAsync(await f.File(".txt", input));
        var journal = Path.Combine(RecoveryFolder(f, session), "updates.jsonl");
        var row = session.Snapshot()[0]; row.Revision++;
        await f.Store.SaveEntryAsync(session, row);
        await File.WriteAllTextAsync(journal, (await File.ReadAllTextAsync(journal)).TrimEnd('\r', '\n'));
        using var process = Process.GetCurrentProcess();
        var (scan, scanStats) = await MeasureAsync(() => service.ScanRecoveryAsync());
        Assert.Equal(3, scan.Count);
        var candidate = scan.Single(value => value.SessionId == session.Id);
        Assert.Equal(BatchRecoveryState.Recoverable, candidate.State);
        Assert.Equal(count, candidate.VerifiedRows);
        var (repair, repairStats) = await MeasureAsync(() => service.RepairAsync(session.Id));
        Assert.Equal(BatchRecoveryState.Healthy, repair.State);
        Assert.Equal(count, repair.VerifiedRows);
        var measurement = JsonSerializer.Serialize(new { count, scan = scanStats, repair = repairStats }, new JsonSerializerOptions { WriteIndented = true });
        output.WriteLine(measurement);
        if (!string.IsNullOrWhiteSpace(evidence))
        {
            Directory.CreateDirectory(evidence);
            await File.WriteAllTextAsync(Path.Combine(evidence, $"performance-{count}.json"), measurement);
        }

        async Task<(T Value, PerformanceMeasure Stats)> MeasureAsync<T>(Func<Task<T>> work)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            var allocations = GC.GetTotalAllocatedBytes(true);
            var workingSet = process.WorkingSet64;
            var cpu = process.TotalProcessorTime;
            var elapsed = Stopwatch.StartNew();
            var result = await work();
            elapsed.Stop();
            process.Refresh();
            return (result, new PerformanceMeasure(elapsed.Elapsed.TotalMilliseconds, (process.TotalProcessorTime - cpu).TotalMilliseconds,
                GC.GetTotalAllocatedBytes(true) - allocations, workingSet, process.WorkingSet64,
                GC.GetTotalMemory(forceFullCollection: false)));
        }
    }

    private sealed record PerformanceMeasure(double WallMilliseconds, double CpuMilliseconds,
        long ManagedAllocatedBytes, long WorkingSetBefore, long WorkingSetAfter, long ManagedBytesAfter);
}
