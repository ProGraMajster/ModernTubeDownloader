using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    // Do not infer ownership by searching a backup folder or by matching an extension.
    private sealed record ArchiveStamp(string Path, long Bytes, string Sha256, PublicationFileIdentity Identity,
        DateTime LastWriteUtc, DateTimeOffset Created, ProfileCategory Categories);
    private sealed record ArchiveIndex(int SchemaVersion, ArchiveStamp[] Items);

    private static ArchiveIndex ReadIndex(AppPaths paths)
    {
        var index = ReadLocal<ArchiveIndex>(IndexPath(paths)) ?? new(1, []);
        Require(index.SchemaVersion == 1 && index.Items.Length <= 1024);
        var unique = new HashSet<string>(OrganizerPathSafety.Comparer);
        foreach (var item in index.Items)
        {
            Require(item is not null);
            ValidateCategories(item!.Categories);
            Require(OrganizerPathSafety.LocalPath(item.Path) == item.Path && unique.Add(item.Path) &&
                item.Bytes is > 0 and <= ArchiveLimit && IsDigest(item.Sha256) &&
                Path.GetExtension(item.Path) == ".mtdbackup" &&
                Guid.TryParseExact(Path.GetFileNameWithoutExtension(item.Path), "N", out _));
        }
        return index with { Items = [.. index.Items.OrderByDescending(item => item.Created)] };
    }

    private static FileStream OpenVerified(ArchiveStamp item, bool deleteAccess, CancellationToken token = default)
    {
        var handle = ToolCleanupFile.Open(item.Path, directory: false, deleteAccess, deleteAccess ? FileShare.None : FileShare.Read);
        try
        {
            Require(ToolCleanupFile.HasSingleLink(handle) && File.GetLastWriteTimeUtc(handle) == item.LastWriteUtc &&
                PublicationFileIdentity.Read(handle) == item.Identity && RandomAccess.GetLength(handle) == item.Bytes);
            var file = new FileStream(handle, FileAccess.Read);
            var archive = Verify(file, token);
            Require(archive.Digest == item.Sha256 && archive.Header.Categories == item.Categories &&
                archive.Header.Created == item.Created);
            return file;
        }
        catch { handle.Dispose(); throw; }
    }

    private static bool Matches(ArchiveStamp item, CancellationToken token = default)
    {
        try
        {
            using var file = OpenVerified(item, false, token);
            return true;
        }
        catch (Exception error) when (IsFileError(error)) { return false; }
    }

    internal static IReadOnlyList<ProfileBackupEntry> Inspect(AppPaths paths, CancellationToken token = default)
    {
        using var operation = Gates.AcquireAsync(IndexPath(paths), token).GetAwaiter().GetResult();
        var result = new List<ProfileBackupEntry>();
        var newer = new List<ArchiveStamp>();
        foreach (var item in ReadIndex(paths).Items)
        {
            token.ThrowIfCancellationRequested();
            if (!Matches(item, token)) continue;
            // Keep at least one later verified snapshot covering the entire scope of this one.
            result.Add(new(item.Path, item.Bytes, item.Sha256,
                !newer.Any(c => c.Created > item.Created && c.Categories.HasFlag(item.Categories)), item.LastWriteUtc, item.Identity));
            newer.Add(item);
        }
        return result;
    }

    internal static bool TryRemove(AppPaths paths, ProfileBackupEntry entry)
    {
        if (entry.Protected) return false;
        using var operation = Gates.AcquireAsync(IndexPath(paths)).GetAwaiter().GetResult();
        var index = ReadIndex(paths);
        var candidate = index.Items.FirstOrDefault(e => e.Path == entry.Path && e.Bytes == entry.Bytes &&
            e.Sha256 == entry.Sha256 && e.LastWriteUtc == entry.LastWriteUtc && e.Identity == entry.Identity);
        if (candidate is null || !TryRemoveCore(index, candidate)) return false;
        try { SaveLocalAsync(IndexPath(paths), new ArchiveIndex(1, [.. index.Items.Where(e => e != candidate)])).GetAwaiter().GetResult(); }
        catch (Exception error) when (IsFileError(error))
        {
            // The verified handle has already been deleted. A stale record cannot
            // claim a new file under that name or be counted as a recovery point.
            System.Diagnostics.Trace.TraceWarning("Profile backup index update failed after removal.");
        }
        return true;
    }

    private static bool TryRemoveCore(ArchiveIndex index, ArchiveStamp candidate)
    {
        foreach (var other in index.Items.TakeWhile(e => e != candidate))
        {
            if (other.Created <= candidate.Created || !other.Categories.HasFlag(candidate.Categories)) continue;
            try
            {
                using var guard = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(other.Path)!, false, "ProfileBackup.Invalid");
                using var newer = OpenVerified(other, false);
                using var held = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(candidate.Path)!, false, "ProfileBackup.Invalid");
                using var previous = OpenVerified(candidate, true);
                ToolCleanupFile.MarkForDeletion(previous.SafeFileHandle);
                return true;
            }
            catch (Exception error) when (IsFileError(error)) { }
        }
        return false;
    }

    private async Task RememberAsync(ArchiveIndex previous, ArchiveStamp stamp, int keep)
    {
        var index = new ArchiveIndex(1, [stamp, .. previous.Items]);
        await SaveLocalAsync(IndexPath(paths), index).ConfigureAwait(false);
        var removed = new HashSet<ArchiveStamp>();
        int verified = 1;
        foreach (var item in previous.Items)
        {
            if (!OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(item.Path), Path.GetDirectoryName(stamp.Path)) ||
                !stamp.Categories.HasFlag(item.Categories)) continue;
            if (verified < keep)
            {
                if (Matches(item)) verified++;
                continue;
            }
            if (TryRemoveCore(index, item)) removed.Add(item);
        }
        if (removed.Count != 0)
            await SaveLocalAsync(IndexPath(paths), new ArchiveIndex(1, [.. index.Items.Where(e => !removed.Contains(e))])).ConfigureAwait(false);
    }
}
