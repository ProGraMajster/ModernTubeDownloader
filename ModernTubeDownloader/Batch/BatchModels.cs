using System.Text.Json.Serialization;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Batch;

public enum BatchEntryStatus { Pending, Validating, Analyzing, Ready, Duplicate, Unsupported, AuthRequired, AddedToQueue, Downloading, Completed, Failed, Skipped, Cancelled, MetadataOnly }
public enum BatchFilter { All, Ready, Errors, Duplicates, Unsupported, AuthRequired, Queued, Completed }
public enum BatchWorkflowPhase { Prepared, Analyzing, Queueing, WaitingForQueue, Downloading, Finalizing, Completed, Paused, Cancelled, Attention }
public sealed class BatchImportEntry
{
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? AdditionalData { get; set; }
    [JsonRequired] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonRequired] public int Ordinal { get; set; }
    [JsonRequired] public string Url { get; set; } = "";
    public string Identity { get; set; } = "";
    public string Source { get; set; } = "";
    public string? ExpectedYoutubeMediaId { get; set; }
    public string Title { get; set; } = "";
    public string Quality { get; set; } = "best";
    public PreferredVideoContainer Container { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasExplicitQuality { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HasExplicitContainer { get; set; }
    public MediaTimeRange Range { get; set; } = MediaTimeRange.Full;
    public BatchEntryStatus Status { get; set; }
    public string? ErrorKey { get; set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal FailureEvidence? FailureEvidence { get; set; }
    public Guid? QueueItemId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? OrganizerSourceEntryId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AdmissionPending { get; set; }
    public bool HasMetadata { get; set; }
    public long? EstimatedSizeBytes { get; set; }
    public double? DurationSeconds { get; set; }
    public bool Removed { get; set; }
    public long Revision { get; set; }
    public BatchImportEntry Copy()
    {
        var copy = (BatchImportEntry)MemberwiseClone();
        copy.AdditionalData = JsonExtensionFields.Copy(AdditionalData);
        copy.Range = Range.PersistenceCopy();
        return copy;
    }
}
public sealed class BatchImportSession
{
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? AdditionalData { get; set; }
    [JsonRequired] public int SchemaVersion { get; set; } = 1;
    [JsonRequired] public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string DefaultQuality { get; set; } = "best";
    public PreferredVideoContainer DefaultContainer { get; set; }
    public int AnalysisWorkers { get; set; } = 1;
    public bool Paused { get; set; } = true;
    [JsonRequired] public int ImportedCount { get; set; }
    public string? SourceFingerprint { get; set; }
    public string? OutputDirectory { get; set; }
    public string? OutputRoot { get; set; }
    public string? ListName { get; set; }
    public bool CreateListSubfolder { get; set; }
    public bool DestinationConfirmed { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? DestinationExplicitlySelected { get; set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal EffectiveDownloadPreset? PreparedPreset { get; set; }
    public bool AutomaticRequested { get; set; }
    public BatchWorkflowPhase WorkflowPhase { get; set; }
    [JsonIgnore] internal object Sync { get; } = new();
    [JsonIgnore] internal SemaphoreSlim ReconciliationGate { get; } = new(1, 1);
    [JsonIgnore] internal SemaphoreSlim MetadataWriteGate { get; } = new(1, 1);
    [JsonIgnore] internal bool LegacyAdmissionIds { get; set; }
    [JsonIgnore] internal bool PendingPhaseCommit { get; set; }
    [JsonIgnore] internal long PresentationRevision;
    internal BatchImportSession MetadataSnapshot()
    {
        lock (Sync)
        {
            var copy = (BatchImportSession)MemberwiseClone();
            copy.AdditionalData = JsonExtensionFields.Copy(AdditionalData);
            return copy;
        }
    }
    [JsonIgnore] internal List<BatchImportEntry> Entries { get; } = [];
    [JsonIgnore] internal Dictionary<Guid, BatchImportEntry> ById { get; } = [];
    public IReadOnlyList<BatchImportEntry> Snapshot() { lock (Sync) return Entries.Where(entry => !entry.Removed).Select(entry => entry.Copy()).ToArray(); }
}
public sealed record BatchPage(IReadOnlyList<BatchImportEntry> Entries, int Total, int Page, int Pages);
public sealed record BatchRawEntry(string Url, string? Quality = null, string? Container = null, string? Start = null, string? End = null, string? ErrorKey = null);
public sealed record BatchOperationProgress(string Phase, int Completed, int? Total = null);
