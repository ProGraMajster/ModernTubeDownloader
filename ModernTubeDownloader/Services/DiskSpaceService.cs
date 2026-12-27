using System.Diagnostics;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

/// <summary>One worker per service, no network requests. Enumerating bytes and authorizing
/// removal are separate operations. Each approval is bound to the existing store owner.</summary>
internal sealed class DiskSpaceService(AppPaths paths, ThumbnailCacheService thumbnails, ToolManager? tools,
    AppServices? app = null)
{
    internal DiskSpaceService(AppServices services) : this(services.Paths, services.Thumbnails, services.Tools, services) { }
    private readonly ExpertCache cache = new(paths);
    private readonly SemaphoreSlim gate = new(1, 1);
    internal static bool IsStorageError(Exception error) => error is IOException or InvalidDataException or
        UnauthorizedAccessException or ArgumentException or JsonException or OverflowException or
        InvalidOperationException or NotSupportedException or System.Security.SecurityException;

    internal Task<DiskSpaceReview> InspectAsync(CancellationToken token) => Task.Run(async () =>
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        var started = Stopwatch.GetTimestamp();
        var inventory = new DiskSpaceInventory(paths, app, token);
        var plan = new DiskSpacePlan();
        try
        {
            using var profile = HoldProfile(out var identity);
            plan.Profile = identity;
            // A user-selected backup directory may overlap a profile store. Attribute
            // indexed archives to their owner before accounting for other directories.
            await Inspect(DiskCategory.Backups, InspectBackups);
            inventory.Scan();
            await Inspect(DiskCategory.Thumbnails, async counter =>
            {
                plan.Thumbnails = await thumbnails.InspectDiskAsync(token).ConfigureAwait(false);
                var stats = plan.Thumbnails.Stats;
                counter.Offer(stats.CandidateBytes, stats.CandidateCount);
                counter.Skipped += stats.SkippedCount;
                if (!stats.Complete) counter.Reason = DiskReason.Partial;
                else if (stats.StoredBytes - stats.CandidateBytes > stats.BudgetBytes) counter.Reason = DiskReason.OverBudget;
                if (stats.NotificationBytes > stats.BudgetBytes) inventory[DiskCategory.Notifications].Reason = DiskReason.OverBudget;
            });
            if (tools is not null)
                await Inspect(DiskCategory.Tools, async counter =>
                {
                    if (!tools.ReadyForStorageReview) { counter.Skip(DiskReason.Busy); return; }
                    plan.Tools = await tools.InspectStorageAsync(token).ConfigureAwait(false);
                    var records = plan.Tools.Rows.Where(row => row.Reason == ToolRetentionReason.Eligible);
                    counter.Offer(plan.Tools.Reclaimable, records.Sum(row => row.Proof?.FileCount ?? 0));
                    counter.Skipped += plan.Tools.Errors;
                    if (plan.Tools.Errors > 0) counter.Reason = DiskReason.Partial;
                    else if (counter.Candidates == 0 && plan.Tools.Rows.Any(row => row.Reason == ToolRetentionReason.InUse))
                        counter.Reason = DiskReason.Busy;
                });
            await Inspect(DiskCategory.Cache, async counter =>
            {
                foreach (var runtime in YtDlpReviewedReleases.Windows.Where(item => !item.Withdrawn))
                {
                    var cacheReview = await cache.InspectAsync(new(runtime.Version, runtime.Sha256), token).ConfigureAwait(false);
                    if (cacheReview.State != ExpertCacheState.Ready)
                        counter.Skip(cacheReview.State == ExpertCacheState.Busy ? DiskReason.Busy : DiskReason.Unavailable);
                    if (cacheReview.Plan is not { } batch) continue;
                    plan.Caches.Add(batch);
                    counter.Offer(batch.Approved.Sum(item => item.Entry.Bytes), batch.Approved.Count);
                }
            });
            await Inspect(DiskCategory.Logs, counter =>
            {
                long remaining = new DiagnosticLogLimits().TotalBytes;
                foreach (var (name, length) in inventory.OldLogs)
                {
                    token.ThrowIfCancellationRequested();
                    if (plan.Logs.Count >= 128 || length > remaining) { counter.Skip(); break; }
                    remaining -= length;
                    try
                    {
                        if (DiagnosticLogFiles.Review(paths.LogDirectory, name, token) is not { } log)
                        { counter.Skip(); continue; }
                        plan.Logs.Add(log);
                        counter.Offer(log.Bytes, 1);
                    }
                    catch (Exception error) when (IsStorageError(error)) { counter.Skip(); }
                }
                return Task.CompletedTask;
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            foreach (var category in Enum.GetValues<DiskCategory>()) inventory[category].Reason = DiskReason.Cancelled;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            foreach (var category in Enum.GetValues<DiskCategory>()) inventory[category].Skip(DiskReason.Unavailable);
        }
        finally { gate.Release(); }
        var rows = Enum.GetValues<DiskCategory>().Select(category => inventory[category].Row()).ToArray();
        return new DiskSpaceReview(this, Array.AsReadOnly(rows), plan, Stopwatch.GetElapsedTime(started));

        async Task Inspect(DiskCategory category, Func<DiskSpaceInventory.Counter, Task> inspect)
        {
            token.ThrowIfCancellationRequested();
            try { await inspect(inventory[category]).ConfigureAwait(false); }
            catch (Exception error) when (IsStorageError(error)) { inventory[category].Skip(DiskReason.Unavailable); }
        }

        Task InspectBackups(DiskSpaceInventory.Counter counter)
        {
            var entries = ProfileBackupService.Inspect(paths, token);
            if (entries.Count > 0)
                counter.Location = string.Join(" · ", entries.Select(entry => Path.GetDirectoryName(entry.Path)!)
                    .Distinct(OrganizerPathSafety.Comparer).Take(4)
                    .Select(root => OrganizerPathSafety.Comparer.Equals(root, paths.RootDirectory) ||
                        OrganizerPathSafety.IsWithin(root, paths.RootDirectory) ? Path.GetRelativePath(paths.RootDirectory, root) : root));
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (!inventory.IncludeBackup(entry) || entry.Protected) continue;
                plan.Backups.Add(entry);
                counter.Offer(entry.Bytes, 1);
            }
            return Task.CompletedTask;
        }
    }, token);

    internal Task<DiskSpaceResult> ApplyAsync(DiskSpaceReview review, IReadOnlyCollection<DiskCategory> selected,
        bool confirmed, CancellationToken token)
    {
        var plan = review.Take(this);
        var rows = review.Rows.Where(row => selected.Contains(row.Category)).ToArray();
        return Task.Run(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            var results = new List<DiskSpaceOutcome>();
            ThumbnailRetentionStats? actual = null;
            if (plan is null || !confirmed || rows.Length == 0 || rows.Any(row => row.Reason == DiskReason.Cancelled))
            {
                foreach (var row in rows) results.Add(new(row.Category, row.CandidateBytes, 0, 0,
                    row.CandidateCount, !confirmed ? DiskReason.Unconfirmed : DiskReason.Changed));
                return new DiskSpaceResult(results.AsReadOnly(), null, false, Stopwatch.GetElapsedTime(started), null);
            }
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                using var profile = HoldProfile(out var current);
                if (current != plan.Profile) return Changed();
                var roots = new List<string> { paths.RootDirectory };
                if (rows.Any(row => row.Category == DiskCategory.Backups))
                    roots.AddRange(plan.Backups.Select(item => Path.GetDirectoryName(item.Path)!));
                var before = Measure(roots);
                foreach (var row in rows)
                {
                    var removed = 0;
                    var bytes = 0L;
                    var reason = row.CandidateCount == 0 ? DiskReason.Protected : DiskReason.Ready;
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (row.CandidateCount > 0)
                        {
                            switch (row.Category)
                            {
                                case DiskCategory.Thumbnails when plan.Thumbnails is { } reviewed:
                                    actual = await thumbnails.ApplyRetentionAsync(reviewed, token).ConfigureAwait(false);
                                    removed = actual.ReclaimedCount;
                                    bytes = actual.ReclaimedBytes;
                                    if (!actual.Complete) reason = DiskReason.Partial;
                                    break;
                                case DiskCategory.Tools when plan.Tools is { } reviewed && tools is not null:
                                    var result = await tools.CleanStorageAsync(reviewed, token).ConfigureAwait(false);
                                    removed = result.RemovedCount;
                                    bytes = result.Removed;
                                    if (result.Rows.Any(item => item.Reason == ToolRetentionReason.InUse)) reason = DiskReason.Busy;
                                    if (result.Cancelled) reason = DiskReason.Cancelled;
                                    break;
                                case DiskCategory.Cache:
                                    foreach (var batch in plan.Caches)
                                    {
                                        token.ThrowIfCancellationRequested();
                                        var outcome = await cache.ClearAsync(batch, token).ConfigureAwait(false);
                                        foreach (var item in outcome.Rows.Where(entry => entry.State == ExpertCacheEntryState.Removed))
                                        { removed++; bytes += item.Bytes; }
                                        if (outcome.State != ExpertCacheState.Ready)
                                            reason = outcome.State == ExpertCacheState.Busy ? DiskReason.Busy : DiskReason.Unavailable;
                                    }
                                    break;
                                case DiskCategory.Logs:
                                    foreach (var log in plan.Logs)
                                    {
                                        token.ThrowIfCancellationRequested();
                                        try
                                        {
                                            if (DiagnosticLogFiles.Review(paths.LogDirectory, log.Name, token, log) is null) continue;
                                            removed++;
                                            bytes += log.Bytes;
                                        }
                                        catch (Exception error) when (IsStorageError(error)) { reason = DiskReason.Unavailable; }
                                    }
                                    break;
                                case DiskCategory.Backups:
                                    foreach (var backup in plan.Backups)
                                    {
                                        token.ThrowIfCancellationRequested();
                                        if (!ProfileBackupService.TryRemove(paths, backup)) continue;
                                        removed++;
                                        bytes += backup.Bytes;
                                    }
                                    break;
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { reason = DiskReason.Cancelled; }
                    catch (Exception error) when (IsStorageError(error)) { reason = DiskReason.Unavailable; }
                    if (token.IsCancellationRequested) reason = DiskReason.Cancelled;
                    var skipped = row.CandidateCount - removed;
                    if (skipped > 0 && reason == DiskReason.Ready) reason = DiskReason.Changed;
                    results.Add(new(row.Category, row.CandidateBytes, bytes, removed, skipped, reason));
                }
                var after = Measure(roots);
                long? delta = before is not null && after is not null && before.Keys.ToHashSet().SetEquals(after.Keys)
                    ? after.Values.Sum() - before.Values.Sum() : null;
                return new DiskSpaceResult(results.AsReadOnly(), delta,
                    results.All(row => row.Reason is DiskReason.Ready or DiskReason.Protected),
                    Stopwatch.GetElapsedTime(started), actual);
            }
            catch (Exception error) when (results.Count == 0 && IsStorageError(error)) { return Changed(); }
            finally { gate.Release(); }

            DiskSpaceResult Changed() => new(rows.Select(row => new DiskSpaceOutcome(row.Category,
                row.CandidateBytes, 0, 0, row.CandidateCount, DiskReason.Changed)).ToArray(), null, false,
                Stopwatch.GetElapsedTime(started), null);
        }, token);
    }

    private IDisposable HoldProfile(out PublicationFileIdentity identity)
    {
        var lease = OrganizerPathSafety.HoldDirectory(paths.RootDirectory, false, "Disk.Unsafe");
        try
        {
            using var handle = ToolCleanupFile.Open(paths.RootDirectory, directory: true, deleteAccess: false);
            identity = PublicationFileIdentity.Read(handle) ?? throw new InvalidDataException();
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    private static Dictionary<string, long>? Measure(IEnumerable<string> roots)
    {
        var result = new Dictionary<string, long>(OrganizerPathSafety.Comparer);
        try
        {
            foreach (var root in roots.Distinct(OrganizerPathSafety.Comparer))
            {
                using var lease = OrganizerPathSafety.HoldDirectory(root, false, "Disk.Unsafe");
                if (WindowsStorageVolume.Find(root) is not { } volume ||
                    WindowsStorageVolume.Available(root) is not { } bytes) return null;
                result.TryAdd(volume.Id, bytes);
            }
            return result;
        }
        catch (Exception error) when (IsStorageError(error)) { return null; }
    }
}
