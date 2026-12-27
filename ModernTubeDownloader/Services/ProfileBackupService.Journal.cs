using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    private enum Phase { Prepared, Applying, Restored, RolledBack, Cancelled }
    private sealed record Change(ProfileCategory Store, string? Original, string Replacement);
    private sealed record Journal(int SchemaVersion, Guid Id, Phase Phase, ProfileCategory Categories,
        string ProfileHash, int Before, int After, Change[] Changes);
    private static string RestoreRoot(AppPaths profile) => Path.Combine(profile.RootDirectory, "ProfileRestore");
    private static string JournalPath(AppPaths profile) => Path.Combine(RestoreRoot(profile), "transaction.json");
    private static string Workspace(AppPaths profile, Guid id) => Path.Combine(RestoreRoot(profile), id.ToString("N"));
    private static AppPaths Staging(AppPaths profile, Guid id) => AppPaths.Create(Path.Combine(Workspace(profile, id), "next"));
    private static AppPaths Originals(AppPaths profile, Guid id) => AppPaths.Create(Path.Combine(Workspace(profile, id), "before"));

    // Called by the primary instance, before any store is opened for reading or writing.
    // In Applying there is never a forward retry. A second interruption replays rollback.
    internal static ProfileRestoreResult RecoverAtStartup(AppPaths profile, Action<string>? observe = null)
    {
        // File.Exists would also return false for an inaccessible in-flight journal.
        if (OrganizerPathSafety.CheckAncestors(RestoreRoot(profile), directoriesOnly: true) is null) return new();
        using var operation = Gates.AcquireAsync(IndexPath(profile)).GetAwaiter().GetResult();
        using var held = OrganizerPathSafety.HoldDirectory(RestoreRoot(profile), false, "ProfileBackup.Invalid");
        var journal = ReadLocal<Journal>(JournalPath(profile));
        if (journal is null) return new();
        Require(journal.SchemaVersion == 1 && journal.Id != Guid.Empty && Enum.IsDefined(journal.Phase));
        ValidateCategories(journal.Categories);
        Require(journal.Changes.Select(c => c.Store).SequenceEqual(Stores.Where(c => journal.Categories.HasFlag(c))) &&
            journal.Changes.All(c => (c.Original is null || IsDigest(c.Original)) && IsDigest(c.Replacement)) &&
            IsDigest(journal.ProfileHash));
        if (journal.Phase is Phase.Restored or Phase.RolledBack or Phase.Cancelled) return Result(journal.Phase);
        var plan = ReadLocal<Journal>(Path.Combine(Workspace(profile, journal.Id), "plan.json"));
        Require(JsonSerializer.Serialize(plan, Strict) == JsonSerializer.Serialize(journal with { Phase = Phase.Prepared }, Strict));
        var stage = Staging(profile, journal.Id);
        var prior = Originals(profile, journal.Id);
        using var staging = OrganizerPathSafety.HoldDirectory(stage.RootDirectory, false, "ProfileBackup.Invalid");
        using var rollback = OrganizerPathSafety.HoldDirectory(prior.RootDirectory, false, "ProfileBackup.Invalid");
        if (journal.Phase == Phase.Applying) return Undo();

        var current = Fingerprint(profile, Scope(journal.Categories), default);
        if (current != journal.ProfileHash || journal.Changes.Any(c =>
            Stamp(profile, c.Store, default) != c.Original || Stamp(stage, c.Store, default) != c.Replacement ||
            Stamp(prior, c.Store, default) is not null))
            return Save(Phase.Cancelled);
        Save(Phase.Applying);
        try
        {
            observe?.Invoke("Applying");
            foreach (var change in journal.Changes)
            {
                if (change.Original is not null)
                {
                    Move(profile, prior, change.Store, change.Original);
                    observe?.Invoke("Original." + change.Store);
                }
                Move(stage, profile, change.Store, change.Replacement);
                observe?.Invoke("Replacement." + change.Store);
            }
            Require(journal.Changes.All(c => Stamp(profile, c.Store, default) == c.Replacement &&
                Stamp(prior, c.Store, default) == c.Original));
            observe?.Invoke("Checked");
            return Save(Phase.Restored);
        }
        catch (Exception error) when (IsFileError(error))
        {
            return Undo();
        }

        ProfileRestoreResult Undo()
        {
            foreach (var change in journal.Changes.Reverse())
            {
                var store = change.Store;
                var saved = Stamp(prior, store, default);
                var target = Stamp(profile, store, default);
                if (saved is null && target == change.Original) continue;
                // Unexpected content is never overwritten. Keep Applying and block
                // admission instead of loading a mixture of two generations.
                Require(saved == change.Original);
                if (target is not null)
                {
                    Require(target == change.Replacement);
                    Move(profile, stage, store, change.Replacement);
                    observe?.Invoke("Withdraw." + store);
                }
                if (saved is not null)
                {
                    Move(prior, profile, store, saved);
                    observe?.Invoke("Rollback." + store);
                }
            }
            Require(journal.Changes.All(c => Stamp(profile, c.Store, default) == c.Original));
            return Save(Phase.RolledBack);
        }

        ProfileRestoreResult Save(Phase phase)
        {
            SaveLocalAsync(JournalPath(profile), journal with { Phase = phase }).GetAwaiter().GetResult();
            return Result(phase);
        }

        ProfileRestoreResult Result(Phase phase) => new(phase switch
        {
            Phase.Restored => ProfileRestoreStatus.Restored,
            Phase.RolledBack => ProfileRestoreStatus.RolledBack,
            Phase.Cancelled => ProfileRestoreStatus.Cancelled,
            _ => ProfileRestoreStatus.Prepared
        }, journal.Before, phase == Phase.Restored ? journal.After : journal.Before);
    }

    private static void Move(AppPaths source, AppPaths target, ProfileCategory store, string expected)
    {
        var path = StorePath(source, store);
        var destination = StorePath(target, store);
        Require(OrganizerPathSafety.CheckAncestors(destination) is null && Stamp(source, store, default) == expected);
        using (var handle = ToolCleanupFile.Open(path, directory: store == ProfileCategory.Batch, deleteAccess: true, FileShare.None))
        {
            if (store != ProfileCategory.Batch)
            {
                using var stream = new FileStream(handle, FileAccess.Read);
                Require(ToolCleanupFile.HasSingleLink(handle) &&
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)) == expected &&
                    PublicationFileIdentity.TryRename(handle, destination));
            }
            else Require(PublicationFileIdentity.TryRename(handle, destination));
        }
        Require(Stamp(target, store, default) == expected);
    }
}
