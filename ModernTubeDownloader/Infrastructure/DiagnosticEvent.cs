using System.Reflection;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticEnvironment(object Application, object System, object Storage, object Assemblies);

public sealed record DiagnosticEvent(DiagnosticModule Module, DiagnosticStage Stage, DiagnosticOutcome Outcome,
    DiagnosticLevel Level = DiagnosticLevel.Info, Guid? OperationId = null, Guid? ParentOperationId = null,
    long? DurationMs = null, Exception? Exception = null, DiagnosticCounters? Counts = null)
{
    internal DiagnosticEnvironment? Snapshot { get; init; }
    internal string? TargetVersion { get; init; }
    internal string? DetectedVersion { get; init; }
    internal IReadOnlyList<Guid>? RelatedOperations { get; init; }
    public DiagnosticReason? Reason { get; init; }
    public int? Attempt { get; init; }
    public DiagnosticOutcome? PreviousOutcome { get; init; }
    public DiagnosticCheckpoint? Checkpoint { get; init; }
    internal DiagnosticLayout? Layout { get; init; }
    internal DiagnosticModule? ActiveModule { get; init; }
    internal VodTransferSample? Vod { get; init; }
}

public sealed record DiagnosticCounters(long? Items = null, long? Total = null, long? Files = null, long? Directories = null,
    long? Bytes = null, long? Errors = null, long? Matches = null, long? Missing = null, long? Duplicates = null,
    long? Conflicts = null, long? History = null, long? Queue = null, long? Active = null, long? Live = null,
    long? Code = null, long? Context = null, long? HttpStatus = null, long? ExitCode = null, long? Quality = null, long? Container = null,
    bool? CookieFile = null, bool? SponsorMark = null, double? MediaSeconds = null, long? Dropped = null, long? WorkingSet = null, long? PrivateMemory = null,
    long? ManagedHeap = null, long? Threads = null, double? CpuPercent = null, long? Gc0 = null,
    long? Gc1 = null, long? Gc2 = null, long? WaitMs = null, long? MediaFiles = null, long? MetadataFiles = null, long? PeakWorkingSet = null, long? Loh = null,
    long? Allocated = null, long? AllocationRate = null, double? GcPauseMs = null, int? Handles = null,
    double? UiDelayMs = null, long? ThumbnailBytes = null, long? ThumbnailBudget = null,
    uint? GdiObjects = null, uint? UserObjects = null, int? ChildProcesses = null,
    long? GcCommitted = null, long? Poh = null, long? AvailablePhysicalMemory = null,
    long? Potential = null, long? Unidentified = null, bool? AcknowledgedUncertainty = null,
    bool? ScanComplete = null, bool? HistoryAvailable = null, bool? QueueAvailable = null,
    long? Ready = null, long? AuthenticationRequired = null, long? Unavailable = null, long? Cancelled = null,
    long? ApplicationErrors = null, bool? AutomaticChecks = null, bool? InstallAtStartup = null, bool? IsolatedQaProfile = null,
    long? StdoutRecords = null, long? StderrRecords = null);

internal enum VodMeasurement { Unknown, Baseline, Measured, CounterReset, StreamChanged }
internal enum VodTransport { Native, ManagedHttp }
internal enum VodProcessState { Running, Exited, Drained }
internal enum VodPhase { Preparation, Video, Audio, Processing, Finalization }
internal sealed record VodTransferSample(VodPhase Phase, VodTransport Transport,
    VodMeasurement Measurement = VodMeasurement.Unknown, long? IntervalBytes = null, long TotalObservedBytes = 0,
    long? LastCounterMs = null, long? LastProgressMs = null, bool? TotalKnown = null, int Resets = 0, int StreamChanges = 0,
    VodProcessState? Process = null, long? LastStdoutMs = null, long? LastStderrMs = null,
    bool? StdoutPending = null, bool? StderrPending = null);

internal enum DiagnosticError { Other, IO, InvalidData, InvalidOperation, FileMissing, DirectoryMissing, DriveMissing, AccessDenied, Json, Timeout, Cancelled, Http, Win32, COM, BadImage, Aggregate, StorageFull, SharingViolation }

// Runtime metadata identities in the exact build. No messages, file paths or captured values.
internal sealed record DiagnosticFrame(int MethodToken, int? IlOffset);
internal sealed record DiagnosticExceptionNode(DiagnosticError Type, int HResult, int? Parent, IReadOnlyList<DiagnosticFrame>? Frames);
internal enum DiagnosticLayoutWindow { CommandPalette }
internal enum DiagnosticLayoutPart { Container, Search, Results, Status, SelectedIcon, Run, Close }
internal sealed record DiagnosticSize(int Width, int Height);
internal sealed record DiagnosticLayoutControl(DiagnosticLayoutPart Part, int X, int Y, int Width, int Height,
    bool Visible, int Dock, int Anchor);
internal sealed record DiagnosticLayout(DiagnosticLayoutWindow Window, int Dpi, DiagnosticSize Logical, DiagnosticSize Client,
    DiagnosticSize? Physical, int Passes, double LayoutMs, IReadOnlyList<DiagnosticLayoutControl> Controls);

internal sealed record DiagnosticRecord(DateTimeOffset Timestamp, DiagnosticLevel LogLevel, ushort EventId, string EventName,
    string ApplicationVersion, Guid ApplicationSessionId, int ProcessId, int ThreadId, DiagnosticModule Module,
    Guid? OperationId, Guid? ParentOperationId, DiagnosticStage Stage, DiagnosticOutcome Outcome,
    long? DurationMs, DiagnosticError? ExceptionType, int? HResult, string? CancellationReason,
    DiagnosticCounters? Counts, string? CallSite = null, DiagnosticEnvironment? Snapshot = null)
{
    public int SchemaVersion { get; init; } = 1;
    public string? TargetVersion { get; init; }
    public string? DetectedVersion { get; init; }
    public IReadOnlyList<Guid>? RelatedOperations { get; init; }
    public DiagnosticReason? Reason { get; init; }
    public long? Sequence { get; init; }
    public long? MonotonicMs { get; init; }
    public string? SourceCommit { get; init; }
    public Guid? BuildId { get; init; }
    public int? Attempt { get; init; }
    public DiagnosticOutcome? PreviousOutcome { get; init; }
    public DiagnosticCheckpoint? Checkpoint { get; init; }
    public DiagnosticLayout? Layout { get; init; }
    public DiagnosticModule? ActiveModule { get; init; }
    public IReadOnlyList<DiagnosticExceptionNode>? Exceptions { get; init; }
    public VodTransferSample? Vod { get; init; }

    [JsonIgnore]
    internal long? StderrRows => Module == DiagnosticModule.Tools && Stage == DiagnosticStage.Run
        ? Counts?.StderrRecords ?? Counts?.Errors : null;

    internal const int CurrentSchema = 2;
    private static readonly long Start = Stopwatch.GetTimestamp();
    private static readonly Module CodeModule = typeof(DiagnosticRecord).Module;
    private static readonly Guid ExecutingBuildId = CodeModule.ModuleVersionId;
    internal static readonly string? ExecutingCommit = ValidCommit(CodeModule.Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "SourceCommit")?.Value);

    internal static readonly string ExecutingVersion =
        typeof(DiagnosticRecord).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(DiagnosticRecord).Assembly.GetName().Version!.ToString();

    private static readonly Regex VersionPattern = new(@"\A[0-9]+(?:\.[0-9]+){1,3}(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static DiagnosticRecord Create(DiagnosticEvent entry, Guid session, string version, string? caller = null, long? sequence = null)
    {
        var error = entry.Exception?.GetBaseException();
        return new(DateTimeOffset.UtcNow, entry.Level, Id(entry.Module, entry.Stage, entry.Outcome),
            Name(entry.Module, entry.Stage, entry.Outcome), version, session, Environment.ProcessId, Environment.CurrentManagedThreadId,
            entry.Module, entry.OperationId, entry.ParentOperationId, entry.Stage, entry.Outcome, entry.DurationMs,
            error is null ? null : Classify(error), error?.HResult,
            entry.Outcome == DiagnosticOutcome.Cancelled ? "CancellationRequested" : null, entry.Counts, caller, entry.Snapshot)
        {
            SchemaVersion = CurrentSchema, Sequence = sequence, MonotonicMs = (long)Stopwatch.GetElapsedTime(Start).TotalMilliseconds,
            BuildId = ExecutingBuildId, SourceCommit = ExecutingCommit, Reason = entry.Reason, Attempt = entry.Attempt,
            PreviousOutcome = entry.PreviousOutcome, Checkpoint = entry.Checkpoint, Layout = entry.Layout, ActiveModule = entry.ActiveModule,
            Exceptions = entry.Exception is { } exception ? CaptureExceptions(exception, entry.Level >= DiagnosticLevel.Warn) : null,
            TargetVersion = ValidVersion(entry.TargetVersion), DetectedVersion = ValidVersion(entry.DetectedVersion),
            RelatedOperations = entry.RelatedOperations, Vod = entry.Vod
        };
    }

    private static DiagnosticError Classify(Exception error) => error switch
        {
            OperationCanceledException => DiagnosticError.Cancelled,
            UnauthorizedAccessException => DiagnosticError.AccessDenied, InvalidDataException => DiagnosticError.InvalidData,
            InvalidOperationException => DiagnosticError.InvalidOperation, FileNotFoundException => DiagnosticError.FileMissing,
            DirectoryNotFoundException => DiagnosticError.DirectoryMissing, DriveNotFoundException => DiagnosticError.DriveMissing,
            IOException when error.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) => DiagnosticError.StorageFull,
            IOException when error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) => DiagnosticError.SharingViolation,
            IOException => DiagnosticError.IO, JsonException => DiagnosticError.Json, TimeoutException => DiagnosticError.Timeout,
            HttpRequestException => DiagnosticError.Http, System.ComponentModel.Win32Exception => DiagnosticError.Win32,
            System.Runtime.InteropServices.COMException => DiagnosticError.COM, BadImageFormatException => DiagnosticError.BadImage,
            AggregateException => DiagnosticError.Aggregate, _ => DiagnosticError.Other
        };

    private const int MaxExceptionNodes = 6, MaxFrames = 6;

    private static DiagnosticExceptionNode[] CaptureExceptions(Exception exception, bool frames)
    {
        var chain = new List<DiagnosticExceptionNode>(MaxExceptionNodes);
        Add(exception, null);
        return chain.ToArray();

        void Add(Exception current, int? parent)
        {
            if (chain.Count == MaxExceptionNodes) return;
            var index = chain.Count;
            chain.Add(new(Classify(current), current.HResult, parent, frames ? CaptureFrames(current) : null));
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions.Take(MaxExceptionNodes)) Add(inner, index);
            else if (current.InnerException is { } inner) Add(inner, index);
        }
    }

    private static DiagnosticFrame[]? CaptureFrames(Exception error)
    {
        var trace = new StackTrace(error, fNeedFileInfo: false);
        var result = new List<DiagnosticFrame>(MaxFrames);
        for (var index = 0; index < Math.Min(trace.FrameCount, 64) && result.Count < MaxFrames; index++)
        {
            var frame = trace.GetFrame(index);
            if (frame?.GetMethod() is not { DeclaringType: not null } method || method.Module != CodeModule) continue;
            var offset = frame.GetILOffset();
            result.Add(new(method.MetadataToken, offset >= 0 ? offset : null));
        }
        return result.Count == 0 ? null : result.ToArray();
    }

    internal static string? ValidVersion(string? version) => version is { Length: > 0 and <= 32 } && VersionPattern.IsMatch(version) ? version : null;

    private static string? ValidCommit(string? commit) => commit is { Length: 40 or 64 } && commit.All(char.IsAsciiHexDigit) ? commit : null;

    internal static ushort Id(DiagnosticModule module, DiagnosticStage stage, DiagnosticOutcome outcome)
    {
        // The last module slot reserves its final combination, which would produce 65536.
        if ((uint)module >= 64 || (uint)stage >= 64 || (uint)outcome >= 16)
            throw new ArgumentOutOfRangeException(nameof(stage), "Diagnostic event ID partition exceeded.");
        return checked((ushort)(1 + ((int)module * 64 + (int)stage) * 16 + (int)outcome));
    }

    private static string Name(DiagnosticModule module, DiagnosticStage stage, DiagnosticOutcome outcome) => $"{module}.{stage}.{outcome}";

    internal static DiagnosticRecord? ReadForExport(string line)
    {
        return ReadForExport(System.Text.Encoding.UTF8.GetBytes(line));
    }

    internal static DiagnosticRecord? ReadForExport(ReadOnlySpan<byte> line)
    {
        try
        {
            var value = JsonSerializer.Deserialize<DiagnosticRecord>(line, Json);
            if (value is not { SchemaVersion: 1 or CurrentSchema } || value.Timestamp.Year < 2000 || !Enum.IsDefined(value.LogLevel) || !Enum.IsDefined(value.Module) ||
                !Enum.IsDefined(value.Stage) || !Enum.IsDefined(value.Outcome) ||
                value.ExceptionType is { } exception && !Enum.IsDefined(exception) ||
                value.ApplicationSessionId == Guid.Empty || value.ApplicationVersion is not { Length: > 0 and <= 32 } version ||
                !VersionPattern.IsMatch(version)) return null;
            var modern = value.SchemaVersion == CurrentSchema;
            return value with
            {
                EventId = Id(value.Module, value.Stage, value.Outcome),
                EventName = Name(value.Module, value.Stage, value.Outcome),
                CancellationReason = value.Outcome == DiagnosticOutcome.Cancelled ? "CancellationRequested" : null,
                DurationMs = value.DurationMs >= 0 ? value.DurationMs : null,
                TargetVersion = ValidVersion(value.TargetVersion),
                DetectedVersion = ValidVersion(value.DetectedVersion),
                RelatedOperations = value.RelatedOperations is { Count: > 0 and <= 8 } ? value.RelatedOperations : null,
                Reason = modern && value.Reason is { } reason && Enum.IsDefined(reason) ? reason : null,
                Sequence = modern && value.Sequence > 0 ? value.Sequence : null,
                MonotonicMs = modern && value.MonotonicMs >= 0 ? value.MonotonicMs : null,
                SourceCommit = modern ? ValidCommit(value.SourceCommit) : null,
                BuildId = modern && value.BuildId != Guid.Empty ? value.BuildId : null,
                Attempt = modern && value.Attempt is > 0 and <= 10000 ? value.Attempt : null,
                PreviousOutcome = modern && value.PreviousOutcome is { } previous && Enum.IsDefined(previous) ? previous : null,
                Checkpoint = modern && value.Checkpoint is { } checkpoint && Enum.IsDefined(checkpoint) ? checkpoint : null,
                Exceptions = modern ? CleanExceptions(value.Exceptions) : null,
                Layout = modern ? CleanLayout(value.Layout) : null,
                ActiveModule = modern && value.ActiveModule is { } active && Enum.IsDefined(active) ? active : null,
                CallSite = null,
                Snapshot = null
            };
        }
        catch (JsonException) { return null; }
    }

    private static IReadOnlyList<DiagnosticExceptionNode>? CleanExceptions(IReadOnlyList<DiagnosticExceptionNode>? values)
    {
        if (values is not { Count: > 0 and <= MaxExceptionNodes }) return null;
        var result = new DiagnosticExceptionNode[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is not { } entry || !Enum.IsDefined(entry.Type) ||
                (index == 0 ? entry.Parent is not null : entry.Parent is not { } parent || parent < 0 || parent >= index))
                return null;
            result[index] = entry with
            {
                Frames = entry.Frames is { Count: > 0 and <= MaxFrames }
                    ? entry.Frames.Where(frame => frame is not null && (frame.MethodToken & unchecked((int)0xff000000)) == 0x06000000 &&
                        (frame.MethodToken & 0x00ffffff) != 0 && frame.IlOffset is null or >= 0).ToArray() : null
            };
        }
        return result;
    }

    private static DiagnosticLayout? CleanLayout(DiagnosticLayout? layout) =>
        layout is { Controls.Count: > 0 and <= 8, Dpi: >= 48 and <= 960, Passes: >= 0,
            LayoutMs: >= 0 and <= 3600000, Logical: not null, Client: not null } &&
        Enum.IsDefined(layout.Window) && layout.Controls.All(control => control is not null && Enum.IsDefined(control.Part))
            ? layout : null;
}
