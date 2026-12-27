using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

/// <summary>Read-only, bounded accounting. A path discovered here never confers deletion rights.</summary>
internal sealed class DiskSpaceInventory(AppPaths paths, AppServices? app, CancellationToken token)
{
    internal sealed class Counter(DiskCategory category, string owner, string location)
    {
        internal string Location = location;
        internal int Count, Candidates, Skipped, Visited;
        internal long Bytes, Eligible;
        internal DateTime? Oldest;
        internal DiskReason Reason = DiskReason.Protected;
        internal void Include(long length, DateTime? modified)
        {
            Bytes = checked(Bytes + length);
            Count++;
            if (Oldest is null || modified < Oldest) Oldest = modified;
        }
        internal void Offer(long length, int count)
        {
            Eligible = checked(Eligible + length);
            Candidates += count;
            if (Candidates > 0 && Reason == DiskReason.Protected) Reason = DiskReason.Ready;
        }
        internal void Skip(DiskReason reason = DiskReason.Partial)
        {
            Skipped++;
            Reason = reason;
        }
        internal DiskSpaceRow Row()
        {
            if (Eligible > Bytes || Candidates > Count)
            {
                Skip(DiskReason.Changed);
                Eligible = Candidates = 0;
            }
            return new(category, owner, Location, Bytes, Count, Oldest, Eligible, Candidates, Skipped, Reason);
        }
    }

    private const int MaximumEntries = 50_000;
    private readonly HashSet<PublicationFileIdentity> seen = [];
    internal readonly List<(string Name, long Bytes)> OldLogs = [];
    private readonly Dictionary<DiskCategory, Counter> categories = new()
    {
        [DiskCategory.Thumbnails] = new(DiskCategory.Thumbnails, nameof(ThumbnailCacheService), "thumbnails"),
        [DiskCategory.Notifications] = new(DiskCategory.Notifications, nameof(ThumbnailCacheService), "thumbnails/*.notification.png"),
        [DiskCategory.Tools] = new(DiskCategory.Tools, nameof(ToolManager), "Tools/*/versions"),
        [DiskCategory.Cache] = new(DiskCategory.Cache, "ExpertCache · GitHubReleaseNotesService", "expert-cache · expert-cache-state · release-notes-cache"),
        [DiskCategory.Logs] = new(DiskCategory.Logs, nameof(DiagnosticLogFiles), "logs"),
        [DiskCategory.Diagnostics] = new(DiskCategory.Diagnostics, "PerformanceDiagnostics · Updater", "performance-*.jsonl · Updates/runner-*"),
        [DiskCategory.Backups] = new(DiskCategory.Backups, nameof(ProfileBackupService), "Backups"),
        [DiskCategory.Staging] = new(DiskCategory.Staging, "ToolManager · Updater · ExpertCache · ProfileBackupService", "Tools/.staging · Updates · expert-cache-work · ProfileRestore"),
        [DiskCategory.Unfinished] = new(DiskCategory.Unfinished, "VOD · LIVE · Batch · Organizer", "sessions · LiveSessions · publications · JsonRefresh · PlaylistPublications · Batch · Organizer · working-audio")
    };
    internal Counter this[DiskCategory category] => categories[category];

    internal void Scan()
    {
        Walk(paths.ThumbnailCacheDirectory, DiskCategory.Thumbnails, recurse: false);
        foreach (var kind in Enum.GetValues<ExternalToolKind>())
            Walk(ToolPackageInstaller.VersionsDirectory(paths, kind), DiskCategory.Tools);
        foreach (var name in new[] { "expert-cache", "expert-cache-state", "release-notes-cache" })
            Walk(Path.Combine(paths.RootDirectory, name), DiskCategory.Cache);
        Walk(paths.LogDirectory, DiskCategory.Logs, recurse: false);
        Walk(paths.RootDirectory, DiskCategory.Diagnostics, recurse: false);
        Walk(paths.ToolStagingDirectory, DiskCategory.Staging);
        foreach (var name in new[] { "Updates", "expert-cache-work", "ProfileRestore" })
            Walk(Path.Combine(paths.RootDirectory, name), DiskCategory.Staging);
        foreach (var name in new[] { "publications", "JsonRefresh", "PlaylistPublications", "Batch", "Organizer", "working-audio" })
            Walk(Path.Combine(paths.RootDirectory, name), DiskCategory.Unfinished);
        if (app is null) return;
        // Never search the general TEMP or Downloads tree, even when configured as workspace.
        // Only visit current session IDs, and never follow a path supplied by downloaded metadata.
        var temp = app.Settings.Current.TemporaryDirectory;
        if (!Path.IsPathFullyQualified(temp)) return;
        var jobs = app.Queue.Snapshot().Where(item => item.Status != DownloadStatus.Completed)
            .Select(item => ("sessions", item.JobSessionId))
            .Concat(app.Live.Snapshot().Where(item => item.State != LiveSessionState.Completed)
                .Select(item => ("LiveSessions", item.Id))).Distinct();
        var sessionCount = 0;
        foreach (var (group, id) in jobs.Take(4097))
        {
            token.ThrowIfCancellationRequested();
            var counter = this[DiskCategory.Unfinished];
            if (++counter.Visited > MaximumEntries || ++sessionCount > 4096) { counter.Skip(); break; }
            if (id != Guid.Empty) Walk(Path.Combine(temp, group, id.ToString("N")), DiskCategory.Unfinished);
        }
    }

    internal bool IncludeBackup(ProfileBackupEntry entry)
    {
        var parent = Path.GetDirectoryName(entry.Path) ?? throw new InvalidDataException();
        using var lease = OrganizerPathSafety.HoldDirectory(parent, false, "Backup.Unsafe");
        return Include(entry.Path, DiskCategory.Backups, entry.Bytes);
    }

    private void Walk(string folder, DiskCategory category, bool recurse = true, int depth = 0)
    {
        var counter = this[category];
        if (depth > 20 || counter.Visited >= MaximumEntries) { counter.Skip(); return; }
        token.ThrowIfCancellationRequested();
        try
        {
            folder = OrganizerPathSafety.DirectoryPath(folder);
            if (OrganizerPathSafety.CheckAncestors(folder, directoriesOnly: true) is null) return;
            using var lease = OrganizerPathSafety.HoldDirectory(folder, false, "Disk.Unsafe");
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (++counter.Visited > MaximumEntries) { counter.Skip(); break; }
                if (category == DiskCategory.Diagnostics &&
                    (!item.Name.StartsWith("performance-", StringComparison.Ordinal) ||
                    !item.Name.EndsWith(".jsonl", StringComparison.Ordinal))) continue;
                if (category == DiskCategory.Logs && !DiagnosticLogFiles.IsLog(item.Name)) continue;
                if ((item.Attributes & (FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                { counter.Skip(); continue; }
                if (item is DirectoryInfo)
                {
                    if (recurse) Walk(item.FullName, category, depth: depth + 1);
                    continue;
                }
                var target = category switch
                {
                    DiskCategory.Thumbnails when ThumbnailRetention.IsNotification(item.Name) => DiskCategory.Notifications,
                    DiskCategory.Staging when item.Name == "request.json.diagnostics.jsonl" => DiskCategory.Diagnostics,
                    _ => category
                };
                try { Include(item.FullName, target); }
                catch (Exception error) when (DiskSpaceService.IsStorageError(error)) { this[target].Skip(); }
            }
        }
        catch (Exception error) when (DiskSpaceService.IsStorageError(error)) { counter.Skip(); }
    }

    private bool Include(string path, DiskCategory category, long? expectedBytes = null)
    {
        // READ_ATTRIBUTES with full sharing also accounts for files open by a writer.
        // Parent directories are already held. Open the final component without following links.
        OrganizerPathSafety.ValidateName(Path.GetFileName(path));
        using var file = OrganizerPathSafety.CreateFile(path, 0x80, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (file.IsInvalid ||
            (File.GetAttributes(file) & (FileAttributes.System | FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            PublicationFileIdentity.Read(file) is not { } identity) throw new InvalidDataException();
        var bytes = RandomAccess.GetLength(file);
        if (expectedBytes is not null && bytes != expectedBytes) throw new InvalidDataException();
        if (!seen.Add(identity)) return false;
        var time = File.GetLastWriteTimeUtc(file);
        this[category].Include(bytes, time);
        if (category == DiskCategory.Logs && time < DateTime.UtcNow.Date &&
            DiagnosticLogFiles.IsEventFile(Path.GetFileName(path))) OldLogs.Add((Path.GetFileName(path), bytes));
        return true;
    }
}
