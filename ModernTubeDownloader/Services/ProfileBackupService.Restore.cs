using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    private const ProfileCategory Jobs = ProfileCategory.Queue | ProfileCategory.History | ProfileCategory.Batch | ProfileCategory.Live;
    private const ProfileCategory ListScope = ProfileCategory.Lists | ProfileCategory.Watches | ProfileCategory.Presets;

    private static ProfileCategory Scope(ProfileCategory categories) => categories |
        ((categories & Jobs) != 0 ? Jobs : 0) | ((categories & ListScope) != 0 ? ListScope : 0);

    internal Task<ProfileRestorePreview> PreviewAsync(string archive, ProfileCategory categories,
        CancellationToken token = default) => Task.Run(async () =>
    {
        using var operation = await Gates.AcquireAsync(IndexPath(paths), token).ConfigureAwait(false);
        var contents = ReadArchive(archive, token);
        return await ReviewAsync(archive, categories, contents, token).ConfigureAwait(false);
    }, token);

    private async Task<ProfileRestorePreview> ReviewAsync(string archive, ProfileCategory categories, Archive contents, CancellationToken token)
    {
        var available = contents.Header.Categories;
        if (categories == ProfileCategory.All) categories = available;
        Require(categories != 0 && available.HasFlag(categories));
        var current = await CaptureAsync(Scope(categories), token).ConfigureAwait(false);
        var next = contents.Snapshot;
        var missing = MissingDependencies(next, categories, token, current);
        var conflicts = 0;
        bool Includes(ProfileCategory category) => categories.HasFlag(category);

        if (Includes(ProfileCategory.Presets)) conflicts += current.Presets.Select(x => x.Id).Intersect(next.Presets.Select(x => x.Id)).Count();
        if (Includes(ProfileCategory.Lists)) conflicts += current.Lists.Sources.Select(x => x.Id).Intersect(next.Lists.Sources.Select(x => x.Id)).Count();
        if (Includes(ProfileCategory.Queue)) conflicts += current.Queue.Select(x => x.Info.Id).Intersect(next.Queue.Select(x => x.Info.Id)).Count();
        if (Includes(ProfileCategory.History)) conflicts += current.History.Select(x => (x.Info.Id, x.Part)).Intersect(next.History.Select(x => (x.Info.Id, x.Part))).Count();
        if (Includes(ProfileCategory.Batch)) conflicts += current.Batch.Select(x => x.Id).Intersect(next.Batch.Select(x => x.Id)).Count();
        if (Includes(ProfileCategory.Live)) conflicts += current.Live.Select(x => x.Id).Intersect(next.Live.Select(x => x.Id)).Count();

        var stale = new HashSet<string>(OrganizerPathSafety.Comparer);
        var references = new HashSet<string>(OrganizerPathSafety.Comparer);
        if (Includes(ProfileCategory.History)) references.UnionWith(next.History.Select(h => h.FinalPath));
        if (Includes(ProfileCategory.Queue)) references.UnionWith(next.Queue.Select(q => q.FinalFile));
        foreach (var path in references.Where(p => p.Length != 0))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                OrganizerPathSafety.DirectoryPath(Path.GetDirectoryName(path)!, allowRoot: true);
                if (OrganizerPathSafety.CheckAncestors(path) is not { } attr || (attr & FileAttributes.Directory) != 0)
                    stale.Add(path);
            }
            catch (Exception error) when (IsFileError(error)) { stale.Add(path); }
        }
        return new(archive, categories, available, missing, current.CurrentCount(categories), next.Count(categories), conflicts,
            stale.Count, next.Excluded, contents.Header.Computer != Computer, current.Active ||
            Restore.Status == ProfileRestoreStatus.Prepared, contents.Digest, current.Digest, current.ContentHash());
    }

    // Archive validation cannot assume the future target has any data. A partial
    // archive may depend on omitted categories, which must resolve in the preview.
    private static ProfileCategory MissingDependencies(Snapshot next, ProfileCategory categories,
        CancellationToken token, Snapshot? current = null)
    {
        bool Includes(ProfileCategory category) => categories.HasFlag(category);
        bool CanCheck(ProfileCategory category) => current is not null || Includes(category);
        var missing = (ProfileCategory)0;
        if (Includes(ProfileCategory.Watches) && !Includes(ProfileCategory.Lists)) missing |= ProfileCategory.Lists;
        var local = current ?? new Snapshot();
        var lists = Includes(ProfileCategory.Lists) ? next.Lists : local.Lists;
        if (CanCheck(ProfileCategory.Presets) && (!Includes(ProfileCategory.Lists) || Includes(ProfileCategory.Watches)))
        {
            var presets = (Includes(ProfileCategory.Presets) ? next.Presets : local.Presets).Select(p => p.Id).ToHashSet();
            if (lists.Sources.Any(s => s.Options.PresetId is Guid id && !presets.Contains(id))) missing |= ProfileCategory.Presets;
        }

        var queue = (Includes(ProfileCategory.Queue) ? next.Queue : local.Queue).ToDictionary(q => q.Info.Id);
        var live = (Includes(ProfileCategory.Live) ? next.Live : local.Live).ToDictionary(l => l.Id);
        var history = Includes(ProfileCategory.History) ? next.History : local.History;
        var batch = Includes(ProfileCategory.Batch) ? next.Batch : local.Batch;
        var completed = history.Where(h => !h.Live && h.Part is null).ToDictionary(h => h.Info.Id);
        foreach (var row in batch.SelectMany(group => group.Rows))
        {
            token.ThrowIfCancellationRequested();
            if (row.QueueId is not Guid id) continue;
            // A completed VOD can legitimately have been cleared from the queue.
            if (queue.TryGetValue(id, out var job))
            {
                if (job.Info.Source != row.Url) missing |= ProfileCategory.Queue;
            }
            else if (completed.TryGetValue(id, out var past))
            {
                if (past.Info.Source != row.Url) missing |= ProfileCategory.History;
            }
            else
            {
                var required = row.Completed ? ProfileCategory.History : ProfileCategory.Queue;
                if (CanCheck(required)) missing |= required;
            }
        }
        foreach (var h in history)
        {
            token.ThrowIfCancellationRequested();
            var id = h.Info.Id;
            if (h.Live && live.TryGetValue(id, out var l) && l.Source != h.Info.Source) missing |= ProfileCategory.Live;
            if (!h.Live && queue.TryGetValue(id, out var q) && (q.Info.Source != h.Info.Source ||
                q.FinalFile.Length > 0 && !OrganizerPathSafety.Comparer.Equals(q.FinalFile, h.FinalPath)))
                missing |= ProfileCategory.Queue;
        }
        if (queue.Keys.Intersect(live.Keys).Any()) missing |= ProfileCategory.Queue | ProfileCategory.Live;
        return missing;
    }

    internal Task PrepareAsync(ProfileRestorePreview preview, bool confirmed, CancellationToken token = default) => Task.Run(async () =>
    {
        if (!confirmed || !preview.CanRestore) throw new InvalidOperationException("ProfileBackup.Confirmation");
        using var operation = await Gates.AcquireAsync(IndexPath(paths), token).ConfigureAwait(false);
        var archive = ReadArchive(preview.Archive, token);
        Require(archive.Digest == preview.ArchiveHash);
        var categories = preview.Categories;
        ValidateCategories(categories);
        var scope = Scope(categories);
        using var suspended = owners is not null && scope.HasFlag(ProfileCategory.Lists)
            ? await owners.SavedLists.SuspendAsync(token).ConfigureAwait(false) : null;
        Require(await ReviewAsync(preview.Archive, categories, archive, token).ConfigureAwait(false) == preview);
        var root = RestoreRoot(paths);
        using var held = OrganizerPathSafety.HoldDirectory(root, true, "ProfileBackup.Invalid");
        var prior = ReadLocal<Journal>(JournalPath(paths));
        Require(prior is null || prior is { SchemaVersion: 1, Phase: Phase.Restored or Phase.RolledBack or Phase.Cancelled });
        var id = Guid.NewGuid();
        var directory = Workspace(paths, id);
        Require(OrganizerPathSafety.CheckAncestors(directory) is null);
        long size = archive.Header.Entries.Sum(e => e.Size);
        if (!(Available(root) >= size * 3 + 1024 * 1024L)) throw new IOException("ProfileBackup.Space");
        // Force normal shutdown checkpoints after consent. This also accounts for
        // new profiles which have not yet written an empty queue/history file.
        if (owners is not null)
        {
            if (scope.HasFlag(ProfileCategory.Settings)) await owners.Settings.SaveAsync(token).ConfigureAwait(false);
            if (scope.HasFlag(ProfileCategory.Queue)) await owners.Queue.SaveAsync(token).ConfigureAwait(false);
            if (scope.HasFlag(ProfileCategory.History)) await owners.History.SaveAsync(token).ConfigureAwait(false);
        }
        var state = await ReviewAsync(preview.Archive, categories, archive, token).ConfigureAwait(false);
        Require(state == (preview with { ProfileHash = state.ProfileHash }));
        var stage = Staging(paths, id);
        using var staging = OrganizerPathSafety.HoldDirectory(stage.RootDirectory, true, "ProfileBackup.Invalid");
        using var rollback = OrganizerPathSafety.HoldDirectory(Originals(paths, id).RootDirectory, true, "ProfileBackup.Invalid");
        await StageAsync(stage, categories, archive.Snapshot, token).ConfigureAwait(false);
        Observe?.Invoke("Staged");
        var changes = Stores.Where(c => categories.HasFlag(c)).Select(c =>
            new Change(c, Stamp(paths, c, token), Stamp(stage, c, token) ?? throw new InvalidDataException("ProfileBackup.Invalid"))).ToArray();
        Require(!IsBusy && Fingerprint(paths, scope, token) == state.ProfileHash);
        var journal = new Journal(1, id, Phase.Prepared, categories, state.ProfileHash, preview.Before, preview.After, changes);
        await SaveLocalAsync(Path.Combine(directory, "plan.json"), journal, token).ConfigureAwait(false);
        await SaveLocalAsync(JournalPath(paths), journal, token).ConfigureAwait(false);
        Restore = new(ProfileRestoreStatus.Prepared, preview.Before, preview.After);
    }, token);

    private async Task StageAsync(AppPaths stage, ProfileCategory categories, Snapshot data, CancellationToken token)
    {
        var log = new NullAppLogger();
        if (categories.HasFlag(ProfileCategory.Settings))
        {
            // Local-only settings (including Remote and the update policy) remain the
            // target machine's. No path, command line or credential comes from the archive.
            var settings = new SettingsService(paths, log);
            await settings.LoadAsync(token).ConfigureAwait(false);
            Require(!settings.LoadFailed);
            data.Settings!.Apply(settings.Current);
            await AtomicJsonFile.WriteAsync(stage.SettingsFile, settings.Current, token).ConfigureAwait(false);
            var check = new SettingsService(stage, log);
            await check.LoadAsync(token).ConfigureAwait(false);
            Require(!check.LoadFailed);
        }
        if (categories.HasFlag(ProfileCategory.Presets))
        {
            await AtomicJsonFile.WriteAsync(StorePath(stage, ProfileCategory.Presets),
                data.Presets.Select(p => p.Expand()).ToArray(), token).ConfigureAwait(false);
            Require((await new DownloadPresetLibrary(stage).ReadAsync(token).ConfigureAwait(false)).Count == data.Presets.Length);
        }
        if (categories.HasFlag(ProfileCategory.Queue))
        {
            var local = new QueuePersistenceService(paths, log);
            var store = new QueuePersistenceService(stage, log);
            var jobs = data.Queue.Select(q => q.Expand()).ToArray();
            await local.StageProfileRestoreAsync(stage, jobs, token).ConfigureAwait(false);
            Require((await store.LoadAsync(token).ConfigureAwait(false)).Count == jobs.Length && !store.LoadFailed);
        }
        if (categories.HasFlag(ProfileCategory.History))
        {
            var store = new HistoryService(stage, log);
            await AtomicJsonFile.WriteAsync(stage.HistoryFile, data.History.Select(h => h.Expand()).ToArray(), token).ConfigureAwait(false);
            await store.LoadAsync(token).ConfigureAwait(false);
            Require(!store.LoadFailed && store.Count == data.History.Length);
        }
        if (categories.HasFlag(ProfileCategory.Live))
        {
            var store = new LiveSessionPersistenceService(stage, log);
            await store.SaveAsync(data.Live.Select(l => l.Expand()).ToArray(), token).ConfigureAwait(false);
            Require((await store.LoadAsync(token).ConfigureAwait(false)).Count == data.Live.Length && !store.LoadFailed);
        }
        if (categories.HasFlag(ProfileCategory.Lists))
            await SavedListService.WriteDocumentAsync(stage, ProjectLists(data.Lists, categories), token).ConfigureAwait(false);
        if (categories.HasFlag(ProfileCategory.Batch))
        {
            var root = StorePath(stage, ProfileCategory.Batch);
            Directory.CreateDirectory(root);
            var store = new BatchSessionStore(root);
            foreach (var group in data.Batch)
            {
                await store.CreateAsync(group.Expand(), Rows(group), token).ConfigureAwait(false);
                Require((await store.LoadAsync(group.Id, token).ConfigureAwait(false)).ImportedCount == group.Rows.Length);
            }
            static async IAsyncEnumerable<BatchImportEntry> Rows(BatchGroup group)
            {
                for (int i = 0; i < group.Rows.Length; i++) yield return group.Rows[i].Expand(i + 1);
                await Task.CompletedTask;
            }
        }
    }
}
