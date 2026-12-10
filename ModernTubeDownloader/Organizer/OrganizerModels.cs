using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Organizer;

public enum OrganizerMatchStatus { Found, Missing, Ambiguous, Conflict, AlreadyOrganized, Attention, Invalid, Duplicate }
public enum OrganizerJournalState { Prepared, Moving, UpdatingReferences, Completed, RecoveryRequired, Undoing, Undone }
public enum OrganizerFileState { Pending, Published, SourceRemoved }

internal sealed record UnidentifiedRecording(string Path, string ReasonKey, long Length, DateTime LastWriteUtc);

public sealed record OrganizerSourceList(string Name, string DestinationDirectory, string? SourceFile = null,
    IReadOnlyList<BatchImportEntry>? Entries = null)
{
    internal bool RetryDestinationSuggestion { get; init; }
    internal bool LoadedFromFile { get; init; }
    internal EffectiveDownloadPreset? PreparedPreset { get; init; }
    internal string DefaultQuality { get; init; } = "best";
    internal PreferredVideoContainer DefaultContainer { get; init; }
}

public sealed class OrganizerFile
{
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    public long Length { get; set; }
    public string Sha256 { get; set; } = "";
    public DateTime LastWriteUtc { get; set; }
    public DateTime CreationUtc { get; set; }
    public bool CopyOnly { get; set; }
    public OrganizerFileState State { get; set; }
    public bool TransferStarted { get; set; }
    public bool UndoCompleted { get; set; }

    internal OrganizerFile Retarget(string directory)
    {
        var copy = (OrganizerFile)MemberwiseClone();
        copy.Destination = Path.Combine(directory, Path.GetFileName(Destination));
        return copy;
    }
}

public sealed class OrganizerMatch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ListName { get; set; } = "";
    public string Url { get; set; } = "";
    public string Identity { get; set; } = "";
    public string? VerifiedVideoId { get; set; }
    public MediaTimeRange RequestedRange { get; set; } = MediaTimeRange.Full;
    public string RequestedQuality { get; set; } = "best";
    public string? MediaPath { get; set; }
    public string DestinationDirectory { get; set; } = "";
    public OrganizerMatchStatus Status { get; set; }
    public string ReasonKey { get; set; } = "";
    public string[] Candidates { get; set; } = [];
    public List<OrganizerFile> Files { get; set; } = [];
    public long Bytes => Files.Sum(file => file.Length);
    internal int ListIndex { get; set; }
    internal Guid SourceEntryId { get; set; }
    internal BatchImportEntry? InputEntry { get; set; }
    internal string[] IdentityCandidates { get; set; } = [];
    internal PreferredVideoContainer RequestedContainer { get; set; }
    internal (OrganizerMatchStatus Status, string Reason)? SourceOutcome { get; set; }

    internal OrganizerMatch Retarget(string directory)
    {
        var copy = (OrganizerMatch)MemberwiseClone();
        copy.DestinationDirectory = directory;
        copy.Files = Files.Select(file => file.Retarget(directory)).ToList();
        if (SourceOutcome is { } source) (copy.Status, copy.ReasonKey) = source;
        return copy;
    }
}

public sealed class OrganizerPlan
{
    private int destinationsRevoked;
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string ScanRoot { get; set; } = "";
    public bool Recursive { get; set; }
    public bool RequireJson { get; set; } = true;
    public List<OrganizerMatch> Matches { get; set; } = [];
    internal List<string> ResolvedDestinations { get; } = [];
    internal List<OrganizerSourceList> SourceLists { get; } = [];
    internal bool IncompleteSourceCoverage { get; set; }
    internal IReadOnlyList<UnidentifiedRecording> UnidentifiedRecordings { get; set; } = [];
    internal bool DestinationsCurrent => Volatile.Read(ref destinationsRevoked) == 0;
    internal void RevokeDestinations() => Interlocked.Exchange(ref destinationsRevoked, 1);
    public int ScannedFiles { get; set; }
    public int SkippedFiles { get; set; }
    public int ScannedMediaFiles { get; set; }
    /// <summary>Files indexed by source identity; this is not move authorization.</summary>
    public int IdentifiedMediaFiles { get; set; }
    public int UnmatchedIdentifiedMediaFiles { get; set; }
    public int UnidentifiedMediaFiles => ScannedMediaFiles - IdentifiedMediaFiles;

    internal OrganizerPlan Retarget(Guid operation, IReadOnlyList<string> directories)
    {
        var copy = new OrganizerPlan
        {
            Id = operation, ScanRoot = ScanRoot, Recursive = Recursive, RequireJson = RequireJson,
            ScannedFiles = ScannedFiles, SkippedFiles = SkippedFiles, ScannedMediaFiles = ScannedMediaFiles,
            IdentifiedMediaFiles = IdentifiedMediaFiles, UnmatchedIdentifiedMediaFiles = UnmatchedIdentifiedMediaFiles,
            IncompleteSourceCoverage = IncompleteSourceCoverage, UnidentifiedRecordings = UnidentifiedRecordings
        };
        copy.ResolvedDestinations.AddRange(directories);
        for (var index = 0; index < SourceLists.Count; index++)
            copy.SourceLists.Add(SourceLists[index] with { DestinationDirectory = directories[index] });
        return copy;
    }
}

public sealed class OrganizerJournal
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public OrganizerJournalState State { get; set; } = OrganizerJournalState.Prepared;
    public string ScanRoot { get; set; } = "";
    public List<OrganizerMatch> Matches { get; set; } = [];
    public string? ErrorCode { get; set; }
    public bool UndoRequested { get; set; }
    [System.Text.Json.Serialization.JsonInclude]
    internal HistoryRelinkIntent? Relink { get; set; }
    public bool IsRelink => Relink is not null;
    public int EntryCount => IsRelink ? 1 : Matches.Count;
    public int CompletedFiles => Matches.SelectMany(match => match.Files).Count(file => file.State == OrganizerFileState.SourceRemoved);
}

public sealed record OrganizerJournalSummary(Guid Id, DateTimeOffset CreatedAt, OrganizerJournalState State, int EntryCount, string? ErrorCode,
    bool IsRelink = false)
{
    internal bool Readable { get; init; } = true;
}

public sealed record OrganizerProgress(string Phase, int CompletedFiles, int TotalFiles, long CompletedBytes, long TotalBytes, string? CurrentName = null)
{
    public Guid? OperationId { get; init; }
}

/// <summary>Test seam at durable boundaries; never used to suppress an I/O error.</summary>
public interface IOrganizerFaultObserver
{
    void Checkpoint(string step, int completedFiles);
    bool ForceVerifiedCopy => false;
}
