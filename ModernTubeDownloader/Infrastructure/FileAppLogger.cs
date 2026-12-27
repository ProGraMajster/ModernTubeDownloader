using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ModernTubeDownloader.Infrastructure;

public sealed class FileAppLogger : IAppLogger, IDisposable
{
    internal const int MaximumLine = 8192;
    internal static readonly string ApplicationVersion = DiagnosticRecord.ExecutingVersion;
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly Channel<DiagnosticRecord> normal;
    private readonly Channel<DiagnosticRecord> priority;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(1);
    private readonly string directory;
    private readonly DiagnosticLogLimits limits;
    private readonly TimeProvider clock;
    private readonly Func<string, Stream> open;
    private readonly Task writer;
    private readonly Guid session = Guid.NewGuid();
    private int minimum = (int)DiagnosticLevel.Info;
    private int stopped, lastError, segment;
    private long droppedNormal, droppedPriority, totalNormalLoss, totalPriorityLoss, written;
    private int logOpens, lastFailure;
    private long lastWriteTicks;
    private long sequence;
    private SupportCapture? support;
    private readonly Queue<DiagnosticRecord> breadcrumbs = new(64);
    private readonly Dictionary<Guid, (DiagnosticModule Module, DiagnosticStage Stage)> operationContext = [];
    private volatile bool captureContext;
    internal Guid SessionId => session;
    internal string LogDirectory => directory;
    internal void CaptureOperationContext(bool enabled)
    {
        if (captureContext == enabled) return;
        captureContext = enabled;
        if (!enabled) lock (operationContext) operationContext.Clear();
    }

    internal Guid[] ActiveOperationContext()
    {
        lock (operationContext) return operationContext.Keys.TakeLast(8).ToArray();
    }

    private void ObserveOperation(DiagnosticEvent value)
    {
        if (!captureContext || value.OperationId is not { } id || value.Stage == DiagnosticStage.Responsiveness) return;
        lock (operationContext)
        {
            if (value.Outcome is DiagnosticOutcome.Requested or DiagnosticOutcome.Started)
            {
                if (operationContext.Count < 128) operationContext.TryAdd(id, (value.Module, value.Stage));
            }
            else if (value.Outcome is DiagnosticOutcome.Completed or DiagnosticOutcome.Failed or DiagnosticOutcome.Cancelled or DiagnosticOutcome.Interrupted or DiagnosticOutcome.Denied &&
                operationContext.TryGetValue(id, out var root) && root == (value.Module, value.Stage))
                operationContext.Remove(id);
        }
    }
    internal DiagnosticLoggerStatus Status => new((DiagnosticLevel)Volatile.Read(ref minimum), lastError,
        Volatile.Read(ref lastFailure), Interlocked.Read(ref written), Interlocked.Read(ref totalNormalLoss),
        Interlocked.Read(ref totalPriorityLoss), Volatile.Read(ref logOpens), normal.Reader.Count + priority.Reader.Count,
        Interlocked.Read(ref lastWriteTicks) is var ticks && ticks != 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null);

    public FileAppLogger(string logDirectory) : this(logDirectory, new(), TimeProvider.System) { }

    internal FileAppLogger(string logDirectory, DiagnosticLogLimits limits, TimeProvider clock, Func<string, Stream>? open = null)
    {
        directory = logDirectory;
        this.limits = limits;
        this.clock = clock;
        this.open = open ?? (path => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 32768));
        normal = Channel.CreateBounded<DiagnosticRecord>(limits.NormalCapacity);
        priority = Channel.CreateBounded<DiagnosticRecord>(limits.PriorityCapacity);
        writer = Task.Run(WriteLoopAsync);
    }

    internal int LastError => Volatile.Read(ref lastError);
    internal void SetDetail(bool advanced, bool trace) =>
        Volatile.Write(ref minimum, (int)(advanced ? trace ? DiagnosticLevel.Trace : DiagnosticLevel.Debug : DiagnosticLevel.Info));
    public bool IsEnabled(DiagnosticLevel level) => (int)level >= Volatile.Read(ref minimum);
    internal sealed record SupportCapture(DiagnosticModule? Module, long Started, TimeSpan? Duration);

    internal SupportCapture? Support
    {
        get
        {
            var value = Volatile.Read(ref support);
            return value?.Duration is { } duration && clock.GetElapsedTime(value.Started) >= duration ? null : value;
        }
    }

    internal bool IsSupportEnabled(DiagnosticModule module) =>
        Support is { } capture && (capture.Module is null || capture.Module == module ||
            capture.Module == DiagnosticModule.Downloads && module is DiagnosticModule.Queue or DiagnosticModule.Tools);

    internal void SetSupport(DiagnosticModule? module, TimeSpan? duration)
    {
        Volatile.Write(ref support, new(module, clock.GetTimestamp(), duration));
        Event(new(DiagnosticModule.Logging, DiagnosticStage.Support, DiagnosticOutcome.Started,
            Counts: new(Code: module is { } value ? (int)value : null, WaitMs: (long?)duration?.TotalMilliseconds)));
    }

    internal void StopSupport()
    {
        if (Interlocked.Exchange(ref support, null) is not null)
            Event(new(DiagnosticModule.Logging, DiagnosticStage.Support, DiagnosticOutcome.Completed));
    }

    internal void EndExpiredSupport()
    {
        var current = Volatile.Read(ref support);
        if (current?.Duration is { } duration && clock.GetElapsedTime(current.Started) >= duration &&
            Interlocked.CompareExchange(ref support, null, current) == current)
            Event(new(DiagnosticModule.Logging, DiagnosticStage.Support, DiagnosticOutcome.Completed));
    }

    public void Event(DiagnosticEvent entry)
    {
        if (Volatile.Read(ref stopped) != 0) return;
        ObserveOperation(entry);
        if (!IsEnabled(entry.Level) && !IsSupportEnabled(entry.Module))
        {
            // These fixed, low-volume markers carry no snapshots, errors or arbitrary strings.
            if (entry.Level == DiagnosticLevel.Debug && entry.Stage is DiagnosticStage.Controls or DiagnosticStage.Presentation or DiagnosticStage.Admission &&
                entry.Exception is null && entry.Layout is null && entry.Snapshot is null)
            {
                var row = Create(entry, null);
                lock (breadcrumbs)
                {
                    if (breadcrumbs.Count == 64) breadcrumbs.Dequeue();
                    breadcrumbs.Enqueue(row);
                }
            }
            return;
        }
        if (entry.Level >= DiagnosticLevel.Error || entry.Reason == DiagnosticReason.UI_DISPATCHER_STALLED)
            lock (breadcrumbs)
            {
                var cutoff = DateTimeOffset.UtcNow.AddSeconds(-60);
                while (breadcrumbs.TryDequeue(out var row))
                    if (row.Timestamp >= cutoff) Enqueue(row, important: false);
            }
        Publish(entry, null);
    }

    public void Info(string message, [CallerFilePath] string file = "", [CallerMemberName] string member = "") =>
        Legacy(DiagnosticLevel.Info, message, null, file, member);
    public void Warning(string message, [CallerFilePath] string file = "", [CallerMemberName] string member = "") =>
        Legacy(DiagnosticLevel.Warn, message, null, file, member);
    public void Error(string message, Exception? exception = null, [CallerFilePath] string file = "", [CallerMemberName] string member = "") =>
        Legacy(DiagnosticLevel.Error, message, exception, file, member);

    private void Legacy(DiagnosticLevel level, string message, Exception? error, string file, string member)
    {
        var (module, callSite) = DiagnosticCallSite.Classify(file, member);
        var status = DiagnosticCallSite.HttpStatus(message);
        var outcome = level == DiagnosticLevel.Error ? DiagnosticOutcome.Failed :
            level == DiagnosticLevel.Warn ? DiagnosticOutcome.Unavailable : DiagnosticOutcome.Progress;
        Publish(new(module, DiagnosticStage.None, outcome, level, Exception: error,
            Counts: status is { } code ? new(Code: code) : null), callSite);
    }

    private void Publish(DiagnosticEvent entry, string? callSite)
    {
        if (Volatile.Read(ref stopped) != 0) return;
        Enqueue(Create(entry, callSite), entry.Level >= DiagnosticLevel.Warn);
    }

    private DiagnosticRecord Create(DiagnosticEvent entry, string? callSite) =>
        DiagnosticRecord.Create(entry, session, ApplicationVersion, callSite, Interlocked.Increment(ref sequence));

    private void Enqueue(DiagnosticRecord value, bool important)
    {
        if (!(important ? priority : normal).Writer.TryWrite(value))
        {
            if (important)
            {
                Interlocked.Increment(ref droppedPriority);
                Interlocked.Increment(ref totalPriorityLoss);
            }
            else
            {
                Interlocked.Increment(ref droppedNormal);
                Interlocked.Increment(ref totalNormalLoss);
            }
        }
        wake.Writer.TryWrite(true);
    }

    private async Task WriteLoopAsync()
    {
        Stream? stream = null;
        long bytes = 0;
        var opened = DateOnly.MinValue;
        DiagnosticRecord? pending = null;
        try
        {
            while (await wake.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (wake.Reader.TryRead(out _)) { }
                try
                {
                    do
                    {
                        for (var i = 0; i < 256; i++)
                        {
                            pending ??= Read();
                            if (pending is null) break;
                            Write(pending);
                            pending = null;
                        }
                        var low = Interlocked.Exchange(ref droppedNormal, 0);
                        var high = Interlocked.Exchange(ref droppedPriority, 0);
                        try
                        {
                            if (low != 0 || high != 0)
                                Write(Create(new(DiagnosticModule.Logging, DiagnosticStage.Run, DiagnosticOutcome.Skipped,
                                    DiagnosticLevel.Warn, Counts: new(Dropped: low, Errors: high)), null));
                            stream?.Flush();
                            Volatile.Write(ref lastError, 0);
                        }
                        catch
                        {
                            Interlocked.Add(ref droppedNormal, low);
                            Interlocked.Add(ref droppedPriority, high);
                            throw;
                        }
                    } while (Volatile.Read(ref stopped) != 0 && HasWork());
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    Volatile.Write(ref lastError, error.HResult);
                    Volatile.Write(ref lastFailure, error.HResult);
                    Close(stream);
                    stream = null;
                    if (Volatile.Read(ref stopped) != 0) break;
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
                if (pending is not null || HasWork()) wake.Writer.TryWrite(true);
            }
        }
        finally { Close(stream); }

        DiagnosticRecord? Read() => priority.Reader.TryRead(out var value) || normal.Reader.TryRead(out value) ? value : null;
        bool HasWork() => priority.Reader.TryPeek(out _) || normal.Reader.TryPeek(out _);

        void Write(DiagnosticRecord value)
        {
            var data = Utf8.GetBytes(JsonSerializer.Serialize(value, DiagnosticRecord.Json) + "\n");
            if (data.Length > MaximumLine && value.Snapshot is not null)
                data = Utf8.GetBytes(JsonSerializer.Serialize(value with { Snapshot = null }, DiagnosticRecord.Json) + "\n");
            if (data.Length > MaximumLine)
            {
                if (value.LogLevel >= DiagnosticLevel.Warn)
                {
                    Interlocked.Increment(ref droppedPriority);
                    Interlocked.Increment(ref totalPriorityLoss);
                }
                else
                {
                    Interlocked.Increment(ref droppedNormal);
                    Interlocked.Increment(ref totalNormalLoss);
                }
                return;
            }
            var now = clock.GetUtcNow();
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            if (stream is null || opened != today || bytes + data.Length > limits.FileBytes)
            {
                Close(stream);
                stream = null;
                Directory.CreateDirectory(directory);
                DiagnosticLogFiles.Prune(directory, limits, now, reserve: limits.FileBytes);
                var file = Path.Combine(directory, $"MTD-events-v{DiagnosticRecord.CurrentSchema}-{today:yyyyMMdd}-{session:N}-{++segment:D6}.log");
                stream = open(file);
                Interlocked.Increment(ref logOpens);
                opened = today;
                bytes = 0;
            }
            stream.Write(data);
            Interlocked.Increment(ref written);
            Interlocked.Exchange(ref lastWriteTicks, now.UtcTicks);
            bytes += data.Length;
        }
    }

    internal static void Emergency(string directory, Exception error, FileAppLogger? logger = null)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var id = Guid.NewGuid();
            var failure = new DiagnosticEvent(DiagnosticModule.Application, DiagnosticStage.Run, DiagnosticOutcome.Failed,
                DiagnosticLevel.Fatal, Exception: error, Counts: UiCrashDiagnostics.CrashCounts()) { ActiveModule = UiCrashDiagnostics.ActiveModule };
            var record = logger?.Create(failure, null) ?? DiagnosticRecord.Create(failure, id, ApplicationVersion);
            DiagnosticLogFiles.Prune(directory, new(), DateTimeOffset.UtcNow, 64 * MaximumLine);
            var file = Path.Combine(directory, $"MTD-events-v{DiagnosticRecord.CurrentSchema}-{DateTime.UtcNow:yyyyMMdd}-{id:N}-000001.log");
            using var output = new StreamWriter(file, append: false, Utf8);
            output.WriteLine(JsonSerializer.Serialize(record, DiagnosticRecord.Json));
            output.Flush();
            if (logger is not null && Monitor.TryEnter(logger.breadcrumbs))
            {
                DiagnosticRecord[] recent;
                try { recent = logger.breadcrumbs.ToArray(); }
                finally { Monitor.Exit(logger.breadcrumbs); }
                foreach (var row in recent)
                    if (row.Timestamp >= record.Timestamp.AddSeconds(-60))
                        output.WriteLine(JsonSerializer.Serialize(row, DiagnosticRecord.Json));
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private static void Close(Stream? stream)
    {
        try { stream?.Dispose(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        priority.Writer.TryComplete();
        normal.Writer.TryComplete();
        wake.Writer.TryWrite(true);
        wake.Writer.TryComplete();
        try { writer.Wait(TimeSpan.FromSeconds(3)); } catch (AggregateException) { }
    }
}
