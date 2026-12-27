using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Services;

internal enum SavedListStatus { Pending, Baseline, Complete, Partial, Offline, TimedOut, Cancelled, RateLimited, Unavailable, Failed }

[Flags]
internal enum SavedListChange
{
    None = 0, Added = 1, Removed = 2, Moved = 4, Renamed = 8, Unavailable = 16, Ambiguous = 32, Returned = 64
}

[Flags]
internal enum SavedListLocal
{
    None = 0, Queued = 1, History = 2, Archived = 4, Present = 8, Missing = 16, Unconfirmed = 32
}

internal sealed record SavedListApproval(string Quality, string Directory, string Container, string Preset, string Archive,
    string Digest, Guid? Revision);
internal sealed record SavedListOptions(int IntervalMinutes = 60, int MaxItems = 5000, int TimeoutSeconds = 120,
    string Archive = "default", Guid? PresetId = null, bool Enabled = false, bool Paused = false,
    bool AutoAdd = false, int AutoLimit = 5, [property: JsonIgnore] SavedListApproval? Approval = null);

internal sealed record SavedListItem(string MediaId, string Title, bool Unavailable = false, bool PublicVod = false);
internal sealed record SavedListDocument(int SchemaVersion, SavedListSource[] Sources);
internal sealed record SavedListSource(Guid Id, string Url, string Title, SavedListOptions Options)
{
    public Guid Revision { get; init; }
    public SavedListStatus Status { get; init; }
    public DateTimeOffset? LastAttempt { get; init; }
    public DateTimeOffset? NextAttempt { get; init; }
    public DateTimeOffset? RetryAfter { get; init; }
    public int Failures { get; init; }
    public string? ApprovalDigest { get; init; }
    public SavedListItem[]? Previous { get; init; }
    public SavedListItem[]? Current { get; init; }
    public SavedListItem[]? Pending { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedListItem? Lookahead { get; init; }
    public int? ExpectedCount { get; init; }
    // ID history includes entries absent from the last two snapshots. If exhausted,
    // a never-before-seen ID becomes ambiguous, never an automatic candidate.
    public string[] Seen { get; init; } = [];
    public string[] Returned { get; init; } = [];
    [JsonIgnore] public bool HasBaseline => Current is not null;
    [JsonIgnore] public int Progress => Pending?.Length ?? Current?.Length ?? 0;
    [JsonIgnore] public bool IsWatching => Options is { Enabled: true, Paused: false };
}

internal sealed record SavedListReview(SavedListSource Source, IReadOnlyList<SavedListRow> Rows)
{
    internal SavedListApproval? Approval { get; init; }
}

internal sealed record SavedListRow(int Position, string Title, string MediaId, int Occurrence,
    int? PreviousPosition, SavedListChange Change, SavedListLocal Local)
{
    public bool CanPrepare =>
        (Change & (SavedListChange.Removed | SavedListChange.Unavailable | SavedListChange.Ambiguous)) == 0 &&
        (Local & (SavedListLocal.Queued | SavedListLocal.Archived | SavedListLocal.Present | SavedListLocal.Unconfirmed)) == 0;
}
