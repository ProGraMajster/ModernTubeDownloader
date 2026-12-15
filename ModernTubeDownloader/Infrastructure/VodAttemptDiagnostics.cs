using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Infrastructure;

/// <summary>Samples observations from one queue attempt. The queue and runner retain their existing lifetimes.</summary>
internal sealed class VodAttemptDiagnostics : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    private readonly object sync = new();
    private readonly IAppLogger logger;
    private readonly Guid job;
    private readonly Guid operation = Guid.NewGuid();
    private readonly int attempt;
    private readonly TimeProvider clock;
    private readonly ITimer timer;
    private readonly List<Tool> tools = [];
    private VodPhase phase = VodPhase.Preparation;
    private VodTransport transport;
    private VodMeasurement measurement;
    private long total, intervalBytes;
    private long? lastReading, lastProgress;
    private bool? totalKnown;
    private bool intervalMeasured, ended;
    private int resets, streamChanges;

    internal VodAttemptDiagnostics(IAppLogger logger, Guid job, int attempt, TimeProvider? clock = null)
    {
        this.logger = logger;
        this.job = job;
        this.attempt = attempt;
        this.clock = clock ?? TimeProvider.System;
        timer = this.clock.CreateTimer(_ => Tick(), null, Interval, Timeout.InfiniteTimeSpan);
        Emit(DiagnosticOutcome.Started);
    }

    internal void SetPhase(DownloadStatus status)
    {
        // The attempt's terminal event arrives through Finish, with its outcome.
        VodPhase? next = status switch
        {
            DownloadStatus.Waiting => VodPhase.Preparation,
            DownloadStatus.DownloadingVideo => VodPhase.Video,
            DownloadStatus.DownloadingAudio => VodPhase.Audio,
            DownloadStatus.Merging => VodPhase.Processing,
            DownloadStatus.Finalizing => VodPhase.Finalization,
            _ => null
        };
        if (next is not { } current) return;
        lock (sync)
        {
            if (ended || phase == current) return;
            Emit(DiagnosticOutcome.Progress);
            phase = current;
            Emit(DiagnosticOutcome.Started);
        }
    }

    internal void UseManagedHttp()
    {
        lock (sync) transport = VodTransport.ManagedHttp;
    }

    internal void Observe(DownloadProgress progress)
    {
        lock (sync)
        {
            if (ended) return;
            measurement = progress.Measurement;
            if (measurement == VodMeasurement.Unknown) return;
            var now = clock.GetTimestamp();
            lastReading = now;
            totalKnown = progress.TotalBytes is not null;
            if (measurement == VodMeasurement.CounterReset) resets++;
            if (measurement == VodMeasurement.StreamChanged) streamChanges++;
            if (measurement != VodMeasurement.Measured) return;
            intervalMeasured = true;
            var bytes = progress.ObservedBytesDelta;
            intervalBytes += Math.Min(bytes, long.MaxValue - intervalBytes);
            total += Math.Min(bytes, long.MaxValue - total);
            if (bytes > 0) lastProgress = now;
        }
    }

    private void Tick()
    {
        lock (sync)
        {
            if (ended) return;
            Emit(DiagnosticOutcome.Progress);
            foreach (var tool in tools) EmitTool(tool);
            timer.Change(Interval, Timeout.InfiniteTimeSpan);
        }
    }

    private void Emit(DiagnosticOutcome outcome)
    {
        var now = clock.GetTimestamp();
        logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Sample, outcome, DiagnosticLevel.Debug,
            operation, job)
        {
            Attempt = attempt,
            RelatedOperations = tools.Count == 0 ? null : tools.Select(tool => tool.Operation).ToArray(),
            Vod = new(phase, transport, measurement, intervalMeasured ? intervalBytes : null, total,
                Age(lastReading, now), Age(lastProgress, now), measurement == VodMeasurement.Unknown ? null : totalKnown, resets, streamChanges)
        });
        intervalMeasured = false;
        intervalBytes = 0;
        measurement = VodMeasurement.Unknown;
        resets = streamChanges = 0;
    }

    internal void Finish(DiagnosticOutcome outcome)
    {
        lock (sync)
        {
            if (ended) return;
            ended = true;
            Emit(outcome);
        }
        timer.Dispose();
    }

    public void Dispose() => Finish(DiagnosticOutcome.Interrupted);

    private long? Age(long? start, long now) => start is { } time
        ? (long)clock.GetElapsedTime(time, now).TotalMilliseconds : null;

    internal Tool StartTool(Guid id, int context)
    {
        lock (sync)
        {
            var tool = new Tool(this, id, context);
            tools.Add(tool);
            EmitTool(tool);
            return tool;
        }
    }

    private void EmitTool(Tool tool)
    {
        var now = clock.GetTimestamp();
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Sample, DiagnosticOutcome.Progress, DiagnosticLevel.Debug,
            tool.Operation, job, Counts: new(Context: tool.Context))
        {
            Attempt = attempt, RelatedOperations = [operation],
            Vod = new(phase, transport, Process: tool.State, LastStdoutMs: Age(tool.Stdout, now), LastStderrMs: Age(tool.Stderr, now),
                StdoutPending: tool.StdoutPending, StderrPending: tool.StderrPending)
        });
    }

    internal sealed class Tool(VodAttemptDiagnostics owner, Guid operation, int context) : IDisposable
    {
        internal Guid Operation { get; } = operation;
        internal int Context { get; } = context;
        internal VodProcessState State { get; private set; }
        internal long? Stdout { get; private set; }
        internal long? Stderr { get; private set; }
        private Task? stdoutReader, stderrReader;
        internal bool? StdoutPending => stdoutReader is { } reader ? !reader.IsCompleted : null;
        internal bool? StderrPending => stderrReader is { } reader ? !reader.IsCompleted : null;

        internal void ReadStdout() { lock (owner.sync) Stdout = owner.clock.GetTimestamp(); }
        internal void ReadStderr() { lock (owner.sync) Stderr = owner.clock.GetTimestamp(); }

        internal void Exited(Task stdout, Task stderr)
        {
            lock (owner.sync)
            {
                State = VodProcessState.Exited;
                stdoutReader = stdout;
                stderrReader = stderr;
                if (!owner.ended) owner.EmitTool(this);
            }
        }

        internal void Drained()
        {
            lock (owner.sync)
            {
                State = VodProcessState.Drained;
                if (!owner.ended) owner.EmitTool(this);
            }
        }

        public void Dispose() { lock (owner.sync) owner.tools.Remove(this); }
    }
}
