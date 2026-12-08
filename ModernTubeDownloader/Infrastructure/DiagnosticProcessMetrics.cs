using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticProcessMetrics(long WorkingSet, long PeakWorkingSet, long PrivateBytes, long ManagedHeap,
    long? Loh, long Allocated, int Gen0, int Gen1, int Gen2, TimeSpan GcPause, int Threads, int Handles, TimeSpan Cpu,
    uint? GdiObjects, uint? UserObjects, long? GcCommitted, long? Poh, long? AvailablePhysicalMemory);

internal static class DiagnosticProcessSampler
{
    private static readonly object Sync = new();
    private static long stamp;
    private static DiagnosticProcessMetrics? latest;

    internal static DiagnosticProcessMetrics Read(Process process)
    {
        lock (Sync)
        {
            var now = Stopwatch.GetTimestamp();
            if (latest is not null && Stopwatch.GetElapsedTime(stamp, now) < TimeSpan.FromMilliseconds(500)) return latest;
            process.Refresh();
            var gc = GC.GetGCMemoryInfo();
            latest = new(process.WorkingSet64, process.PeakWorkingSet64, process.PrivateMemorySize64, GC.GetTotalMemory(false),
                gc.Index != 0 && gc.GenerationInfo.Length > 3 ? gc.GenerationInfo[3].SizeAfterBytes : null,
                GC.GetTotalAllocatedBytes(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration(),
                process.Threads.Count, process.HandleCount, process.TotalProcessorTime,
                GuiResources(process, 0), GuiResources(process, 1), gc.Index == 0 ? null : gc.TotalCommittedBytes,
                gc.Index != 0 && gc.GenerationInfo.Length > 4 ? gc.GenerationInfo[4].SizeAfterBytes : null,
                DiagnosticHardware.AvailablePhysicalMemory());
            stamp = now;
            return latest;
        }
    }

    private static uint? GuiResources(Process process, uint flags)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var value = GetGuiResources(process.SafeHandle, flags);
        return value != 0 || Marshal.GetLastPInvokeError() == 0 ? value : null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint flags);
}

internal sealed record DiagnosticSample(DateTimeOffset Time, DiagnosticCounters Counters);

internal sealed class DiagnosticPerformanceHistory
{
    private readonly object sync = new();
    private readonly Queue<DiagnosticSample> fine = new(900);
    private readonly Queue<DiagnosticSample> coarse = new(60);
    private long minute = -1;
    private DiagnosticSample? aggregate;
    private int count;

    internal void Add(DiagnosticSample sample)
    {
        lock (sync)
        {
            if (fine.Count == 900) fine.Dequeue();
            fine.Enqueue(sample);
            var next = sample.Time.UtcTicks / TimeSpan.TicksPerMinute;
            if (minute != next)
            {
                if (aggregate is not null)
                {
                    if (coarse.Count == 60) coarse.Dequeue();
                    coarse.Enqueue(aggregate);
                }
                minute = next;
                aggregate = null;
                count = 0;
            }

            var previous = aggregate?.Counters;
            var values = sample.Counters;
            count++;
            aggregate = new(sample.Time, values with
            {
                WorkingSet = Mean(previous?.WorkingSet, values.WorkingSet),
                PrivateMemory = Mean(previous?.PrivateMemory, values.PrivateMemory),
                ManagedHeap = Mean(previous?.ManagedHeap, values.ManagedHeap),
                CpuPercent = previous?.CpuPercent is { } prior && values.CpuPercent is { } nextCpu ? prior + (nextCpu - prior) / count : values.CpuPercent,
                UiDelayMs = Math.Max(previous?.UiDelayMs ?? -1, values.UiDelayMs ?? -1) is var ui && ui >= 0 ? ui : null,
                GcPauseMs = previous?.GcPauseMs is { } pause && values.GcPauseMs is { } nextPause ? pause + nextPause : values.GcPauseMs
            });

            long? Mean(long? old, long? value) => old is { } a && value is { } b ? a + (b - a) / count : value;
        }
    }

    internal DiagnosticSample? Latest
    {
        get { lock (sync) return fine.Count == 0 ? null : fine.Last(); }
    }

    internal IReadOnlyList<DiagnosticSample> Read(TimeSpan span, DateTimeOffset now)
    {
        lock (sync)
        {
            var since = now - span;
            if (span <= TimeSpan.FromMinutes(15)) return fine.Where(row => row.Time >= since).ToArray();
            return coarse.Append(aggregate).OfType<DiagnosticSample>().Where(row => row.Time >= since).ToArray();
        }
    }
}
