using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Batch;

public enum BatchRecoveryState
{
    Healthy, ReconciliationRequired, Interrupted, Recoverable, PartiallyRecoverable,
    Corrupted, UnsupportedSchema, AccessDenied, StorageUnavailable, ManualRecoveryRequired
}

public enum BatchRecoveryReason
{
    None, MissingManifest, SchemaVersion, SessionId, WorkflowPhase, MissingEntries, ManifestJson,
    AccessDenied, StorageIo, TerminalImport, InterruptedWork, QueueLinks, MissingJournalSeparator,
    TornJournal, BaseRecord, JournalRecord, RowCount, DuplicateRow, RowIdentity, RowRevision,
    UncertainAdmission, UnsafePath, StorageFull, FileLocked, VolumeUnavailable, MissingUpdates
}

[Flags]
public enum BatchRecoveryActions
{
    None = 0, Continue = 1, Repair = 2, Export = 4, OpenLocation = 8
}

public sealed record BatchRecoveryResult(Guid? SessionId, BatchRecoveryState State, BatchRecoveryReason Reason,
    BatchRecoveryActions Actions, int VerifiedRows = 0, int ExportableRows = 0, int? RowsToReview = null,
    int? SchemaVersion = null, BatchWorkflowPhase? Phase = null, string? DisplayName = null)
{
    internal FailureEvidence? Evidence { get; init; }
    internal bool RequiresAttention => State != BatchRecoveryState.Healthy && Reason != BatchRecoveryReason.TerminalImport;
}

public sealed record BatchRecoveryProgress(int Completed, int Total, BatchRecoveryResult? Session = null);
