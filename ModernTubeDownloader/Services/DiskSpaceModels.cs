using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

internal enum DiskCategory { Thumbnails, Notifications, Tools, Cache, Logs, Diagnostics, Backups, Staging, Unfinished }
internal enum DiskReason { Ready, Protected, OverBudget, Partial, Busy, Changed, Unavailable, Cancelled, Unconfirmed }

internal sealed record DiskSpaceRow(DiskCategory Category, string Owner, string Location, long Bytes, int Count,
    DateTime? OldestUtc, long CandidateBytes, int CandidateCount, int Skipped, DiskReason Reason);

internal sealed record DiskSpaceOutcome(DiskCategory Category, long CandidateBytes, long RemovedBytes,
    int RemovedCount, int Skipped, DiskReason Reason);

internal sealed record DiskSpaceResult(IReadOnlyList<DiskSpaceOutcome> Rows, long? FreeSpaceChangeBytes,
    bool Complete, TimeSpan Elapsed, ThumbnailRetentionStats? ThumbnailStats);

internal sealed class DiskSpacePlan
{
    internal PublicationFileIdentity? Profile;
    internal ThumbnailRetentionReview? Thumbnails;
    internal ToolStorageInventory? Tools;
    internal readonly List<ExpertCache.ClearPlan> Caches = [];
    internal readonly List<ReviewedLog> Logs = [];
    internal readonly List<ProfileBackupEntry> Backups = [];
}

internal sealed class DiskSpaceReview(DiskSpaceService owner, IReadOnlyList<DiskSpaceRow> rows, DiskSpacePlan plan,
    TimeSpan elapsed)
{
    private int consumed;
    internal IReadOnlyList<DiskSpaceRow> Rows { get; } = rows;
    internal long BudgetBytes => ThumbnailStats?.BudgetBytes ?? 0;
    internal ThumbnailRetentionStats? ThumbnailStats { get; } = plan.Thumbnails?.Stats;
    internal TimeSpan Elapsed { get; } = elapsed;
    internal bool Complete => Rows.All(row => row.Reason is DiskReason.Ready or DiskReason.Protected or DiskReason.OverBudget);

    internal DiskSpacePlan? Take(DiskSpaceService caller) =>
        ReferenceEquals(caller, owner) && Interlocked.Exchange(ref consumed, 1) == 0 ? plan : null;
}
