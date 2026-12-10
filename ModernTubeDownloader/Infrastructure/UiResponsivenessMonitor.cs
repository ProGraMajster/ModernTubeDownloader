namespace ModernTubeDownloader.Infrastructure;

/// <summary>One outstanding callback owned by the main dispatcher; polling runs on the sampler thread.</summary>
internal sealed class UiResponsivenessMonitor(Action<Action> post, TimeProvider clock, Action<DiagnosticEvent> report,
    Func<DiagnosticCounters?> performance)
{
    private static readonly double[] Thresholds = [2000, 5000, 10000];
    private readonly object sync = new();
    private Probe? pending;
    private long? lastPoll;
    private double? latest;

    internal double? DelayMs
    {
        get
        {
            lock (sync) return pending is { Ignore: false, Raised: > 0 } active
                ? clock.GetElapsedTime(active.Start).TotalMilliseconds : latest;
        }
    }

    internal void Poll(bool enabled)
    {
        Probe? schedule = null;
        lock (sync)
        {
            var now = clock.GetTimestamp();
            var gap = lastPoll is { } previous ? clock.GetElapsedTime(previous, now) : TimeSpan.Zero;
            lastPoll = now;
            if (!enabled || gap > TimeSpan.FromSeconds(4))
            {
                Suppress();
                return;
            }
            if (pending is null) pending = schedule = new(now);
            else if (!pending.Ignore)
            {
                var elapsed = clock.GetElapsedTime(pending.Start, now).TotalMilliseconds;
                var reached = Thresholds.Count(limit => elapsed >= limit);
                if (reached > pending.Raised)
                {
                    var outcome = pending.Raised == 0 ? DiagnosticOutcome.Started : DiagnosticOutcome.Progress;
                    if (pending.Raised == 0) pending.Id = Guid.NewGuid();
                    pending.Raised = reached;
                    Emit(pending, outcome, elapsed);
                }
            }
        }

        if (schedule is null) return;
        var probe = schedule;
        try { post(() => Acknowledge(probe)); }
        catch (InvalidOperationException) { lock (sync) if (pending == probe) pending = null; }
    }

    internal void Reset()
    {
        lock (sync) Suppress();
    }

    private void Suppress()
    {
        latest = null;
        if (pending is not { Ignore: false } probe) return;
        probe.Ignore = true;
        if (probe.Raised > 0) Emit(probe, DiagnosticOutcome.Interrupted, clock.GetElapsedTime(probe.Start).TotalMilliseconds);
    }

    private void Acknowledge(Probe probe)
    {
        lock (sync)
        {
            if (pending != probe) return;
            pending = null;
            if (probe.Ignore) return;
            latest = clock.GetElapsedTime(probe.Start).TotalMilliseconds;
            if (probe.Raised > 0) Emit(probe, DiagnosticOutcome.Completed, latest.Value);
        }
    }

    private void Emit(Probe probe, DiagnosticOutcome outcome, double elapsed)
    {
        var counts = (performance() ?? new()) with { Code = probe.Raised, WaitMs = (long)elapsed, UiDelayMs = elapsed };
        report(new(DiagnosticModule.Performance, DiagnosticStage.Responsiveness, outcome,
            outcome is DiagnosticOutcome.Started or DiagnosticOutcome.Progress ? DiagnosticLevel.Warn : DiagnosticLevel.Info,
            probe.Id, DurationMs: (long)elapsed, Counts: counts)
        {
            ActiveModule = UiCrashDiagnostics.ActiveModule,
            Reason = outcome is DiagnosticOutcome.Started or DiagnosticOutcome.Progress
                ? probe.Raised == Thresholds.Length ? DiagnosticReason.UI_DISPATCHER_STALLED : DiagnosticReason.UI_DISPATCHER_DELAY
                : null
        });
    }

    private sealed class Probe(long start)
    {
        internal long Start { get; } = start;
        internal Guid Id { get; set; }
        internal int Raised { get; set; }
        internal bool Ignore { get; set; }
    }
}
