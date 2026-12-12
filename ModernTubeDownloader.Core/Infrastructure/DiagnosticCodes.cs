namespace ModernTubeDownloader.Infrastructure;

public enum DiagnosticLevel { Trace, Debug, Info, Warn, Error, Fatal }
public enum DiagnosticModule { Application, Organizer, Updater, Batch, Downloads, History, Queue, Live, Settings, Appearance, Localization, Notifications, WebRemote, Tools, Storage, Migration, Network, Framework, NativeHost, Performance, Logging }
public enum DiagnosticOutcome { Requested, Started, Progress, Completed, Failed, Cancelled, Denied, Unavailable, Skipped, Interrupted }
public enum DiagnosticStage { None, Startup, Shutdown, Snapshot, Import, Validate, Scan, Match, Plan, Dispatcher, Preview, Controls, Move, Undo, Recover, Initialize, Check, Download, Checksum, Extract, WaitForParent, Journal, Replace, Rollback, Commit, Restart, Result, Load, Save, Run, Export, Retention, Sample, Presentation, Backup, VerifyBackup, VerifyInstallation, Responsiveness, Installation, Verify, Lock, Support, Checkpoint, Layout, Metadata, Admission }

public enum DiagnosticReason
{
    UPDATE_PARENT_IDENTITY_MISMATCH, UPDATE_PARENT_EXIT_TIMEOUT, UPDATE_PACKAGE_CHECKSUM_MISMATCH,
    UPDATE_PACKAGE_VERSION_MISMATCH, UPDATE_JOURNAL_INCOMPLETE, UPDATE_JOURNAL_SCHEMA_UNSUPPORTED,
    UPDATE_JOURNAL_UNREADABLE, UPDATE_ROLLBACK_VERIFICATION_FAILED,
    BATCH_MANIFEST_MISSING, BATCH_MANIFEST_CORRUPTED, BATCH_MANIFEST_SCHEMA_UNSUPPORTED,
    BATCH_ANALYSIS_TIMEOUT, BATCH_STORAGE_UNAVAILABLE, BATCH_QUEUE_ADMISSION_FAILED,
    ORGANIZER_SOURCE_DRIVE_UNAVAILABLE, ORGANIZER_SOURCE_DIRECTORY_MISSING, ORGANIZER_DESTINATION_CONFLICT,
    UI_INITIAL_LAYOUT_INVALID, UI_DISPATCHER_DELAY, UI_DISPATCHER_STALLED,
    TOOL_PROCESS_START_FAILED, TOOL_PROCESS_FAILED, TOOL_PROCESS_TIMEOUT, TOOL_OUTPUT_LIMIT,
    TOOL_DNS, TOOL_NETWORK, TOOL_HTTP_FORBIDDEN, TOOL_HTTP_THROTTLED, TOOL_HTTP_SERVER_ERROR,
    TOOL_AUTHENTICATION_REQUIRED, TOOL_MEDIA_UNAVAILABLE, TOOL_FORMAT_UNAVAILABLE, TOOL_INVALID_DATA, TOOL_DISK_FULL,
    UPDATE_STAGING_STATE_UNAVAILABLE,
    ORGANIZER_MISSING_EVIDENCE_UNAVAILABLE, ORGANIZER_MISSING_IDENTITY_UNCERTAIN, ORGANIZER_MISSING_REVIEW_CHANGED,
    ORGANIZER_MISSING_SELECTION_INVALID,
    YTDLP_REVIEWED_RUNTIME, YTDLP_COMPATIBILITY_RUNTIME
}

public enum DiagnosticCheckpoint { ReproductionStarted, ProblemObserved, MemoryBaseline, MemoryAfter }
