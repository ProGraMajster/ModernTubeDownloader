using System.Reflection;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticEnvironment(object Application, object System, object Storage, object Assemblies);

public enum DiagnosticLevel { Trace, Debug, Info, Warn, Error, Fatal }
public enum DiagnosticModule { Application, Organizer, Updater, Batch, Downloads, History, Queue, Live, Settings, Appearance, Localization, Notifications, WebRemote, Tools, Storage, Migration, Network, Framework, NativeHost, Performance, Logging }
public enum DiagnosticOutcome { Requested, Started, Progress, Completed, Failed, Cancelled, Denied, Unavailable, Skipped, Interrupted }
public enum DiagnosticStage { None, Startup, Shutdown, Snapshot, Import, Validate, Scan, Match, Plan, Dispatcher, Preview, Controls, Move, Undo, Recover, Initialize, Check, Download, Checksum, Extract, WaitForParent, Journal, Replace, Rollback, Commit, Restart, Result, Load, Save, Run, Export, Retention, Sample, Presentation, Backup, VerifyBackup, VerifyInstallation, Responsiveness, Installation, Verify, Lock }

public sealed record DiagnosticEvent(DiagnosticModule Module, DiagnosticStage Stage, DiagnosticOutcome Outcome,
    DiagnosticLevel Level = DiagnosticLevel.Info, Guid? OperationId = null, Guid? ParentOperationId = null,
    long? DurationMs = null, Exception? Exception = null, DiagnosticCounters? Counts = null)
{
    internal DiagnosticEnvironment? Snapshot { get; init; }
    internal string? TargetVersion { get; init; }
    internal string? DetectedVersion { get; init; }
    internal IReadOnlyList<Guid>? RelatedOperations { get; init; }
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
    uint? GdiObjects = null, uint? UserObjects = null, int? ChildProcesses = null);

internal enum DiagnosticError { Other, IO, InvalidData, InvalidOperation, FileMissing, DirectoryMissing, DriveMissing, AccessDenied, Json, Timeout, Cancelled, Http, Win32, COM, BadImage, Aggregate, StorageFull, SharingViolation }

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

    internal static DiagnosticRecord Create(DiagnosticEvent entry, Guid session, string version, string? caller = null)
    {
        var error = entry.Exception?.GetBaseException();
        var code = error?.HResult;
        DiagnosticError? type = error switch
        {
            null => null, OperationCanceledException => DiagnosticError.Cancelled,
            UnauthorizedAccessException => DiagnosticError.AccessDenied, InvalidDataException => DiagnosticError.InvalidData,
            InvalidOperationException => DiagnosticError.InvalidOperation, FileNotFoundException => DiagnosticError.FileMissing,
            DirectoryNotFoundException => DiagnosticError.DirectoryMissing, DriveNotFoundException => DiagnosticError.DriveMissing,
            IOException when code is unchecked((int)0x80070070) or unchecked((int)0x80070027) => DiagnosticError.StorageFull,
            IOException when code is unchecked((int)0x80070020) or unchecked((int)0x80070021) => DiagnosticError.SharingViolation,
            IOException => DiagnosticError.IO, JsonException => DiagnosticError.Json, TimeoutException => DiagnosticError.Timeout,
            HttpRequestException => DiagnosticError.Http, System.ComponentModel.Win32Exception => DiagnosticError.Win32,
            System.Runtime.InteropServices.COMException => DiagnosticError.COM, BadImageFormatException => DiagnosticError.BadImage,
            AggregateException => DiagnosticError.Aggregate, _ => DiagnosticError.Other
        };
        return new(DateTimeOffset.UtcNow, entry.Level, Id(entry.Module, entry.Stage, entry.Outcome),
            Name(entry.Module, entry.Stage, entry.Outcome), version, session, Environment.ProcessId, Environment.CurrentManagedThreadId,
            entry.Module, entry.OperationId, entry.ParentOperationId, entry.Stage, entry.Outcome, entry.DurationMs, type, code,
            entry.Outcome == DiagnosticOutcome.Cancelled ? "CancellationRequested" : null, entry.Counts, caller, entry.Snapshot)
            { TargetVersion = ValidVersion(entry.TargetVersion), DetectedVersion = ValidVersion(entry.DetectedVersion), RelatedOperations = entry.RelatedOperations };
    }

    private static string? ValidVersion(string? version) => version is { Length: > 0 and <= 32 } && VersionPattern.IsMatch(version) ? version : null;

    private static ushort Id(DiagnosticModule module, DiagnosticStage stage, DiagnosticOutcome outcome) =>
        checked((ushort)(1 + ((int)module * 64 + (int)stage) * 16 + (int)outcome));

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
            if (value is not { SchemaVersion: 1 } || value.Timestamp.Year < 2000 || !Enum.IsDefined(value.LogLevel) || !Enum.IsDefined(value.Module) ||
                !Enum.IsDefined(value.Stage) || !Enum.IsDefined(value.Outcome) ||
                value.ExceptionType is { } exception && !Enum.IsDefined(exception) ||
                value.ApplicationSessionId == Guid.Empty || value.ApplicationVersion is not { Length: > 0 and <= 32 } version ||
                !VersionPattern.IsMatch(version)) return null;
            return value with
            {
                EventId = Id(value.Module, value.Stage, value.Outcome),
                EventName = Name(value.Module, value.Stage, value.Outcome),
                CancellationReason = value.Outcome == DiagnosticOutcome.Cancelled ? "CancellationRequested" : null,
                DurationMs = value.DurationMs >= 0 ? value.DurationMs : null,
                TargetVersion = ValidVersion(value.TargetVersion),
                DetectedVersion = ValidVersion(value.DetectedVersion),
                RelatedOperations = value.RelatedOperations is { Count: > 0 and <= 8 } ? value.RelatedOperations : null,
                CallSite = null,
                Snapshot = null
            };
        }
        catch (JsonException) { return null; }
    }
}
