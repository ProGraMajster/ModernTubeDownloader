using System.Diagnostics;
using Microsoft.Win32;
using ModernFormsNext.WindowKit.Threading;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

internal sealed partial class DiagnosticsService
{
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private int observers;
    private volatile UiResponsivenessMonitor? responsiveness;
    private volatile bool minimized, locked, suspended;
    private bool systemHooks;
    private IReadOnlyList<ProcessActivity.Resource> childProcesses = [];
    internal DiagnosticPerformanceHistory Performance { get; } = new();
    internal DiagnosticAnalysis Analysis { get; }
    internal DiagnosticLoggerStatus LoggerState => logger.Status;
    internal Guid SessionId => logger.SessionId;
    internal TimeSpan Uptime => uptime.Elapsed + TimeSpan.FromMilliseconds(startupMs);
    internal IReadOnlyList<ProcessActivity.Resource> ChildProcesses => Volatile.Read(ref childProcesses);
    internal double? ResponsivenessDelay => responsiveness?.DelayMs;
    private bool MonitorEnabled => services.Settings.Current.Diagnostics.MonitorResponsiveness ||
        logger.IsSupportEnabled(DiagnosticModule.Application) || logger.IsSupportEnabled(DiagnosticModule.Performance);
    internal string ResponsivenessState => !MonitorEnabled ? "Off"
        : minimized || locked || suspended ? "Paused"
        : ResponsivenessDelay is null ? "Waiting" : "Active";

    internal IDisposable Observe()
    {
        Interlocked.Increment(ref observers);
        return new Observation(this);
    }

    private sealed class Observation(DiagnosticsService owner) : IDisposable
    {
        private DiagnosticsService? reference = owner;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref reference, null) is { } value) Interlocked.Decrement(ref value.observers);
        }
    }

    internal void AttachDispatcher(bool watchWindows = true)
    {
        if (responsiveness is not null) return;
        var dispatcher = Dispatcher.UIThread;
        responsiveness = new(action => dispatcher.Post(action), TimeProvider.System, value => logger.Event(value with { RelatedOperations = logger.ActiveOperationContext() }), () => Performance.Latest?.Counters);
        if (!watchWindows || !OperatingSystem.IsWindows()) return;
        try
        {
            SystemEvents.SessionSwitch += WindowsSession;
            SystemEvents.PowerModeChanged += WindowsPower;
            systemHooks = true;
        }
        catch (InvalidOperationException)
        {
            SystemEvents.SessionSwitch -= WindowsSession;
        }
    }

    internal void WindowVisibility(bool background)
    {
        minimized = background;
        if (background) responsiveness?.Reset();
    }

    internal void PresentationChanged() => responsiveness?.Reset();

    internal void DetachDispatcher()
    {
        if (systemHooks)
        {
            SystemEvents.SessionSwitch -= WindowsSession;
            SystemEvents.PowerModeChanged -= WindowsPower;
            systemHooks = false;
        }
        responsiveness?.Reset();
        responsiveness = null;
    }

    private void WindowsSession(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        locked = args.Reason == SessionSwitchReason.SessionLock;
        responsiveness?.Reset();
    }

    private void WindowsPower(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode is not (PowerModes.Suspend or PowerModes.Resume)) return;
        suspended = args.Mode == PowerModes.Suspend;
        responsiveness?.Reset();
    }

    private async Task SampleAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        using var process = Process.GetCurrentProcess();
        long tick = 0, lastWritten = 0;
        DiagnosticProcessMetrics? previous = null;
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
            {
                logger.EndExpiredSupport();
                var monitor = MonitorEnabled;
                logger.CaptureOperationContext(monitor);
                responsiveness?.Poll(monitor && !locked && !suspended && !minimized);
                var now = Stopwatch.GetTimestamp();
                var canWrite = logger.IsEnabled(DiagnosticLevel.Debug) || logger.IsSupportEnabled(DiagnosticModule.Performance);
                var write = canWrite && (lastWritten == 0 || Stopwatch.GetElapsedTime(lastWritten, now) >= TimeSpan.FromSeconds(10));
                var active = Volatile.Read(ref observers) > 0;
                var watchSample = monitor && (previous is null || Stopwatch.GetElapsedTime(tick, now) >= TimeSpan.FromSeconds(10) ||
                    ResponsivenessDelay >= 2000);
                if (!active && !write && !watchSample) continue;
                try
                {
                    var current = DiagnosticProcessSampler.Read(process);
                    var elapsed = tick == 0 ? 0 : Stopwatch.GetElapsedTime(tick, now).TotalSeconds;
                    var deltas = previous is not null && elapsed is > 0 and <= 15 ? previous : null;
                    var counters = CollectionState() with
                    {
                        CpuPercent = deltas is null ? null : Math.Clamp((current.Cpu - deltas.Cpu).TotalSeconds * 100 / elapsed / Environment.ProcessorCount, 0, 100),
                        WorkingSet = current.WorkingSet, PeakWorkingSet = current.PeakWorkingSet, PrivateMemory = current.PrivateBytes,
                        ManagedHeap = current.ManagedHeap, Loh = current.Loh, Allocated = current.Allocated,
                        AllocationRate = deltas is null ? null : Math.Max(0, (long)((current.Allocated - deltas.Allocated) / elapsed)),
                        GcPauseMs = deltas is null ? null : (current.GcPause - deltas.GcPause).TotalMilliseconds,
                        Gc0 = current.Gen0, Gc1 = current.Gen1, Gc2 = current.Gen2, Threads = current.Threads, Handles = current.Handles,
                        UiDelayMs = monitor ? ResponsivenessDelay : null, ThumbnailBytes = services.Thumbnails.CachedBytes,
                        ThumbnailBudget = services.Thumbnails.MemoryBudget,
                        GdiObjects = current.GdiObjects, UserObjects = current.UserObjects, ChildProcesses = ProcessActivity.Count,
                        GcCommitted = current.GcCommitted, Poh = current.Poh, AvailablePhysicalMemory = current.AvailablePhysicalMemory
                    };
                    tick = now;
                    previous = current;
                    Performance.Add(new(DateTimeOffset.UtcNow, counters));
                    if (active) Volatile.Write(ref childProcesses, ProcessActivity.Sample());
                    else if (ChildProcesses.Count > 0) Volatile.Write(ref childProcesses, []);
                    if (!write) continue;
                    lastWritten = now;
                    logger.Event(new(DiagnosticModule.Performance, DiagnosticStage.Sample, DiagnosticOutcome.Completed, DiagnosticLevel.Debug, Counts: counters));
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    if (!write) continue;
                    lastWritten = now;
                    logger.Event(new(DiagnosticModule.Performance, DiagnosticStage.Sample, DiagnosticOutcome.Unavailable, DiagnosticLevel.Debug, Exception: error));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
