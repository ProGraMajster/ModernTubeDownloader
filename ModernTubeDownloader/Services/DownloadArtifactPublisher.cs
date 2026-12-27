using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

internal sealed record ArtifactInput(DownloadArtifactKind Kind, string Format, string? Source, bool Required = false,
    string? Qualifier = null, DownloadArtifactMediaProbe? MediaProbe = null,
    string? ExpectedSha256 = null)
{
    internal string Suffix => Qualifier is null ? Format : $"{Qualifier}.{Format}";
}

internal sealed partial class DownloadArtifactPublisher(AppPaths paths, QueueStorageSafety? storage, QueueStorageSafety.Reservation? reservation = null)
{
    private static readonly AtomicJsonFile.PathGateRegistry gates = new();
    private const int Version = 1;

    internal static ImmutableArray<DownloadArtifact>? Relocate(ImmutableArray<DownloadArtifact>? artifacts,
        IReadOnlyDictionary<string, string> changes) => artifacts is { } entries ?
        [.. entries.Select(entry => entry.Path is { } path && changes.TryGetValue(path, out var destination)
            ? entry with { Path = destination } : entry)] : null;

    internal sealed record Publication(DownloadArtifact[] Artifacts, DownloadArchiveReceipt? Archive, bool Partial);

    internal async Task<DownloadArtifact[]?> ResumeAsync(DownloadQueueItem item, CancellationToken token, bool expectOriginalVideo = false,
        DownloadArtifactKind lead = DownloadArtifactKind.PrimaryMedia) =>
        (await ResumePublicationAsync(item, token, expectOriginalVideo, lead).ConfigureAwait(false))?.Artifacts;

    private static string PublicationBinding(DownloadQueueItem item) => item.LocalJsonSource ? SourceBinding(item) :
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Source = SourceBinding(item), item.QualityPresetId, item.PreferredVideoContainer, item.RequestedRange
        }, JsonDefaults.Options)));

    internal async Task<Publication?> ResumePublicationAsync(DownloadQueueItem item, CancellationToken token,
        bool expectOriginalVideo = false, DownloadArtifactKind lead = DownloadArtifactKind.PrimaryMedia, bool requireBinding = false)
    {
        var path = JournalPath(item);
        using var jobGate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        if (OrganizerPathSafety.CheckAncestors(path) is null) return null;
        Journal? journal;
        try { journal = await AtomicJsonFile.ReadAsync<Journal>(path, token).ConfigureAwait(false); }
        catch (JsonException ex) { throw new InvalidDataException("OutputOptions.InvalidJournal", ex); }
        if (journal is null || requireBinding && journal.RefreshSource is null)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        if (journal.RefreshSource is not null)
        {
            try { CheckSeal(journal); }
            catch (InvalidDataException ex) { throw new InvalidDataException("OutputOptions.InvalidJournal", ex); }
            if (journal.RefreshSource != PublicationBinding(item)) throw new InvalidDataException("OutputOptions.InvalidJournal");
        }
        if (journal.Version != Version || journal.JobId != item.Id || journal.SessionId != item.JobSessionId ||
            journal.Partial && journal.Archive is not null ||
            journal.Lead != lead || journal.Entries is not { Length: > 0 and <= 100 } ||
            journal.Entries.Any(entry => entry?.Artifact is null) ||
            journal.Entries.Count(entry => entry.Artifact.Kind == lead) != 1 ||
            journal.Entries.All(entry => entry.Artifact.Kind != lead || !entry.Artifact.Required))
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        if (expectOriginalVideo && journal.Entries.Count(entry => entry.Artifact is
            { Kind: DownloadArtifactKind.AdditionalMedia, Required: true, Format: "mp4", MediaProbe: not null }) != 1)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        using var gate = await gates.AcquireAsync(journal.Destination, token).ConfigureAwait(false);
        var artifacts = await CompleteAsync(path, journal, token).ConfigureAwait(false);
        // Keep all recovery decisions on the same validated receipt, under the same lease.
        return new(artifacts, CompletedArchiveReceipt(item, journal), journal.Partial);
    }

    internal async Task<DownloadArtifact[]> PublishAsync(DownloadQueueItem item, string workspace, string destination,
        string relativeName, IReadOnlyList<ArtifactInput> inputs, bool preserveMtime, FileConflictBehavior conflict,
        CancellationToken token, DownloadArchiveReceipt? archive = null, bool partial = false,
        DownloadArtifactKind lead = DownloadArtifactKind.PrimaryMedia, bool bindToJob = false, bool ordinary = false)
    {
        if (partial && archive is not null) throw new InvalidDataException("Transfer.PartialArchive");
        var full = Path.GetFullPath(Path.Combine(destination, relativeName));
        if (!OrganizerPathSafety.IsWithin(full, destination) || full.Length > 240 || inputs.Count is 0 or > 100 ||
            inputs.Count(input => input.Kind == lead && input.Required) != 1)
            throw new InvalidDataException("OutputOptions.UnsafePath");
        var directory = Path.GetDirectoryName(full)!;
        var path = JournalPath(item);
        using var jobGate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        if (OrganizerPathSafety.CheckAncestors(path) is not null) throw new InvalidDataException("OutputOptions.InvalidJournal");
        using var gate = await gates.AcquireAsync(directory, token).ConfigureAwait(false);
        using var folder = HoldDirectory(directory, create: true);
        var primary = inputs.Single(input => input.Kind == lead);
        var suffixes = inputs.Where(input => input != primary && input.Source is not null).Select(input => input.Suffix).ToArray();
        if (suffixes.Append(primary.Suffix).Distinct(StringComparer.OrdinalIgnoreCase).Count() != suffixes.Length + 1)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        foreach (var input in inputs) OrganizerPathSafety.ValidateName("output." + input.Suffix);
        var baseName = Path.GetFileNameWithoutExtension(full);
        var taken = Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Plain VOD historically treated a JSON collision as an optional sidecar failure.
        for (var index = 2; inputs.Any(input => (!ordinary || input.Kind != DownloadArtifactKind.Metadata) &&
            taken.Contains($"{baseName}.{input.Suffix}")); index++)
        {
            if (conflict == FileConflictBehavior.Fail || index >= 10_000) throw new IOException("OutputOptions.OutputCollision");
            baseName = $"{Path.GetFileNameWithoutExtension(full)} ({index})";
        }
        var entries = new List<Entry>();
        foreach (var input in inputs.OrderBy(entry => entry.Kind == lead))
        {
            var id = Guid.NewGuid();
            if (ordinary && input.Kind == DownloadArtifactKind.Metadata && taken.Contains($"{baseName}.{input.Suffix}") ||
                input.Source is null || !OrganizerPathSafety.IsWithin(input.Source, workspace) ||
                OrganizerPathSafety.CheckAncestors(input.Source) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            {
                if (input.Required) throw new InvalidDataException("OutputOptions.InvalidArtifact");
                entries.Add(new(new(id, item.Id, input.Kind, input.Format, false, DownloadArtifactState.OptionalMissing, null), null, null, null));
                continue;
            }
            var final = Path.Combine(directory, $"{baseName}.{input.Suffix}");
            if (final.Length > 250) throw new InvalidDataException("OutputOptions.UnsafePath");
            var stamp = await InspectAsync(input.Source, token).ConfigureAwait(false);
            if (stamp.Bytes == 0 || input.ExpectedSha256 is { } expected && stamp.Hash != expected)
                throw new InvalidDataException("OutputOptions.InvalidArtifact");
            PublicationFileIdentity? identity = null;
            if (item.PlaylistJoin is not null && item.PlaylistJoinPrepared is { } ready && input == primary)
            {
                if (ready.Bytes != stamp.Bytes || ready.Sha256 != stamp.Hash)
                    throw new InvalidDataException("OutputOptions.InvalidArtifact");
                if (WindowsStorageVolume.CanRename(workspace, directory)) identity = PublicationFileIdentity.Read(input.Source);
            }
            if (ordinary && input == primary && WindowsStorageVolume.CanRename(workspace, directory))
                identity = PublicationFileIdentity.Read(input.Source);
            var stage = Path.Combine(directory, $".mtd-{id:N}.partial");
            var mtime = preserveMtime && input == primary ? File.GetLastWriteTimeUtc(input.Source) : (DateTime?)null;
            entries.Add(new(new DownloadArtifact(id, item.Id, input.Kind, input.Format, input.Required, DownloadArtifactState.Verified,
                final, stamp.Bytes, stamp.Hash) { MediaProbe = input.MediaProbe }, input.Source, stage, mtime, identity));
        }

        var journal = new Journal(Version, item.Id, item.JobSessionId, workspace, directory, [.. entries], archive, partial, lead,
            ordinary || bindToJob || item.LocalJsonSource && !partial && lead == DownloadArtifactKind.PrimaryMedia
                ? PublicationBinding(item) : null);
        await SaveAsync(path, journal, token).ConfigureAwait(false);
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JournalSaved);
        if (OnJournalSaved is not null) await OnJournalSaved().ConfigureAwait(false);
        return await CompleteAsync(path, journal, token).ConfigureAwait(false);
    }

    internal async Task<DownloadArtifact[]> RetryMetadataAsync(DownloadQueueItem item,
        Func<string, CancellationToken, Task> prepare, CancellationToken token)
    {
        var path = JournalPath(item);
        using var jobGate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        OrganizerPathSafety.CheckAncestors(path);
        var journal = await AtomicJsonFile.ReadAsync<Journal>(path, token).ConfigureAwait(false);
        if (journal is not { Version: Version, Lead: DownloadArtifactKind.PrimaryMedia, Partial: false } ||
            journal.JobId != item.Id || journal.SessionId != item.JobSessionId)
            throw new InvalidDataException("Comments.RetryUnavailable");
        if (journal.RefreshSource is not null) CheckSeal(journal);
        var primary = journal.Entries.Single(entry => entry.Artifact.Kind == DownloadArtifactKind.PrimaryMedia).Artifact;
        if (primary.State != DownloadArtifactState.Published || primary.Path is null ||
            !OrganizerPathSafety.Comparer.Equals(item.FinalFile, primary.Path))
            throw new InvalidDataException("Comments.RetryUnavailable");
        var index = Array.FindIndex(journal.Entries, entry => entry.Artifact.Kind == DownloadArtifactKind.Metadata);
        if (index < 0) throw new InvalidDataException("Comments.RetryUnavailable");
        var previous = journal.Entries[index];
        using var directoryGate = await gates.AcquireAsync(journal.Destination, token).ConfigureAwait(false);
        using var directory = HoldDirectory(journal.Destination, create: false);
        await VerifyAsync(primary.Path, primary, token).ConfigureAwait(false);
        if (previous.Artifact.State != DownloadArtifactState.OptionalMissing)
            return await CompleteAsync(path, journal, token).ConfigureAwait(false);

        var final = Path.ChangeExtension(primary.Path, ".json");
        if (FindDestination(final)) throw new IOException("OutputOptions.OutputCollision");
        using var workspace = HoldDirectory(journal.Workspace, create: true);
        var source = Path.Combine(journal.Workspace, "public-metadata.json");
        if (previous.Source is { } retained && OrganizerPathSafety.Comparer.Equals(retained, source) && File.Exists(source))
            await VerifyAsync(source, previous.Artifact, token).ConfigureAwait(false);
        else
            await prepare(source, token).ConfigureAwait(false);
        var stamp = await InspectAsync(source, token).ConfigureAwait(false);
        var artifact = previous.Artifact with { Path = final, Bytes = stamp.Bytes, Sha256 = stamp.Hash, State = DownloadArtifactState.Verified };
        journal.Entries[index] = new(artifact, source, Path.Combine(journal.Destination, $".mtd-{artifact.Id:N}.partial"), null);
        await SaveAsync(path, journal, token).ConfigureAwait(false);
        return await CompleteAsync(path, journal, token).ConfigureAwait(false);
    }

    private async Task<DownloadArtifact[]> CompleteAsync(string journalPath, Journal journal, CancellationToken token)
    {
        using var folder = HoldDirectory(journal.Destination, create: false);
        for (var index = 0; index < journal.Entries.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            storage?.ThrowIfBlocked();
            var entry = journal.Entries[index];
            var artifact = entry.Artifact;
            if (artifact.JobId != journal.JobId) throw new InvalidDataException("OutputOptions.InvalidJournal");
            if (artifact is { State: DownloadArtifactState.OptionalMissing, Required: false }) continue;
            if (entry.Source is not { } source || !OrganizerPathSafety.IsWithin(source, journal.Workspace) ||
                artifact.Path is not { } final || !OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(final), journal.Destination) ||
                entry.Stage is not { } staged || !OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(staged), journal.Destination) ||
                !ValidStageName(Path.GetFileName(staged), artifact.Id))
                throw new InvalidDataException("OutputOptions.InvalidJournal");
            OrganizerPathSafety.LocalPath(final);
            if (artifact.State == DownloadArtifactState.Verified)
            {
                try
                {
                    if (FindDestination(final)) throw new IOException("OutputOptions.OutputCollision");
                    var sourcePresent = OrganizerPathSafety.CheckAncestors(source) is not null;
                    if (!sourcePresent)
                    {
                        if (entry.Identity is null) throw new FileNotFoundException("OutputOptions.InvalidArtifact");
                        // The recorded identity survives the same-volume rename.
                        await VerifyAsync(staged, artifact, token, entry.Identity).ConfigureAwait(false);
                    }
                    else
                    {
                        if (OrganizerPathSafety.CheckAncestors(staged) is not null)
                        {
                            entry = entry with { Stage = Path.Combine(journal.Destination, $".mtd-{artifact.Id:N}-{Guid.NewGuid():N}.partial") };
                            journal.Entries[index] = entry;
                            await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                        }
                        if (entry.Identity is not null && await TryAdoptAsync(entry, token).ConfigureAwait(false))
                            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ArtifactAdopted);
                        else
                        {
                            if (entry.Identity is not null)
                            {
                                // Keep replay's copy and rename rules unambiguous after a failed adoption.
                                entry = entry with { Identity = null };
                                journal.Entries[index] = entry;
                                await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                            }
                            var stagedId = await StageAsync(entry, journal.RefreshSource is not null, token).ConfigureAwait(false);
                            if (stagedId is not null) entry = entry with { Identity = stagedId };
                        }
                    }
                }
                catch (Exception error) when (!artifact.Required && error is not StoragePausedException &&
                    error is (IOException or UnauthorizedAccessException) && StorageFailureClassifier.Classify(error) == StorageFailureKind.None)
                {
                    journal.Entries[index] = entry with { Artifact = artifact with { State = DownloadArtifactState.OptionalMissing, Path = null } };
                    await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                    continue;
                }
                entry = entry with { Artifact = artifact with { State = DownloadArtifactState.Staged } };
                journal.Entries[index] = entry;
                await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ArtifactStaged);
            }
            if (journal.RefreshSource is not null && entry.Identity is null &&
                artifact.Kind is DownloadArtifactKind.PrimaryMedia or DownloadArtifactKind.Metadata)
                throw new InvalidDataException("OutputOptions.InvalidArtifact");
            if (entry.Artifact.State == DownloadArtifactState.Staged && File.Exists(entry.Stage))
            {
                reservation?.Refresh(new StorageAllocation(journal.Destination, 0));
                if (FindDestination(final)) throw new IOException("OutputOptions.OutputCollision");
                if (entry.Identity is not null)
                {
                    // Verify and rename the same open file. A name match cannot prove ownership.
                    try
                    {
                        using var held = OpenVerified(entry.Stage, entry, true, token);
                        await VerifyHandleAsync(held, entry, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if (!PublicationFileIdentity.TryRename(held.SafeFileHandle, final))
                            throw new IOException("OutputOptions.OutputCollision");
                    }
                    catch (InvalidDataException ex) { throw new InvalidDataException("OutputOptions.InvalidArtifact", ex); }
                }
                else
                {
                    await VerifyAsync(entry.Stage, artifact, token).ConfigureAwait(false);
                    File.Move(entry.Stage, final, overwrite: false);
                }
                if (journal.Lead == DownloadArtifactKind.PrimaryMedia && artifact.Kind == DownloadArtifactKind.PrimaryMedia)
                    DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.PrimaryMediaRenamed);
                if (journal.Lead == DownloadArtifactKind.PrimaryMedia && artifact.Kind == DownloadArtifactKind.Metadata)
                    DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.MetadataSidecarRenamed);
                DownloadRecoveryCheckpoint.Reach(journal.Lead == DownloadArtifactKind.PrimaryMedia
                    ? DownloadRecoveryPoint.ArtifactRenamed : DownloadRecoveryPoint.PlaylistMetadataRenamed);
            }
            await VerifyAsync(final, artifact, token, entry.Identity).ConfigureAwait(false);
            if (entry.Artifact.State != DownloadArtifactState.Published)
            {
                journal.Entries[index] = entry with { Artifact = artifact with { State = DownloadArtifactState.Published } };
                await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                if (artifact.Kind != DownloadArtifactKind.PrimaryMedia)
                    DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.CompanionPublished);
            }
        }
        return journal.Entries.Select(entry => entry.Artifact).ToArray();
    }

    private static async Task<bool> TryAdoptAsync(Entry entry, CancellationToken token)
    {
        var source = entry.Source!;
        var stage = entry.Stage!;
        using var sourceParent = HoldDirectory(Path.GetDirectoryName(source)!, create: false);
        if (!WindowsStorageVolume.CanRename(Path.GetDirectoryName(source)!, Path.GetDirectoryName(stage)!)) return false;
        using var handle = OrganizerPathSafety.CreateFile(source, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) return false;
        if ((File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            PublicationFileIdentity.Read(handle) != entry.Identity || !ToolCleanupFile.HasSingleLink(handle))
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        await using var file = new FileStream(handle, FileAccess.Read);
        if (file.Length != entry.Artifact.Bytes ||
            Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != entry.Artifact.Sha256)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        token.ThrowIfCancellationRequested();
        return PublicationFileIdentity.TryRename(handle, stage);
    }

    private async Task<PublicationFileIdentity?> StageAsync(Entry entry, bool identify, CancellationToken token)
    {
        PublicationFileIdentity? id = null;
        var stage = entry.Stage!;
        using var copySpace = reservation is null ? storage?.OpenReservation() : null;
        (reservation ?? copySpace)?.Refresh(new StorageAllocation(Path.GetDirectoryName(stage)!, entry.Artifact.Bytes!.Value));
        using var sourceParent = HoldDirectory(Path.GetDirectoryName(entry.Source!)!, create: false);
        await using (var source = new FileStream(entry.Source!, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
        await using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            await source.CopyToAsync(file, token).ConfigureAwait(false);
            await file.FlushAsync(token).ConfigureAwait(false);
            file.Flush(true);
            if (identify) id = PublicationFileIdentity.Read(file.SafeFileHandle)
                ?? throw new InvalidDataException("OutputOptions.InvalidArtifact");
        }
        if (entry.Mtime is { } time) File.SetLastWriteTimeUtc(stage, time);
        await VerifyAsync(stage, entry.Artifact, token, id).ConfigureAwait(false);
        return id;
    }

    private static bool FindDestination(string path) => Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!)
        .Any(file => OrganizerPathSafety.Comparer.Equals(file, path));

    private static bool ValidStageName(string name, Guid artifact)
    {
        var prefix = $".mtd-{artifact:N}";
        return name == prefix + ".partial" || name.StartsWith(prefix + "-", StringComparison.Ordinal) && name.EndsWith(".partial", StringComparison.Ordinal) &&
            Guid.TryParseExact(name[(prefix.Length + 1)..^".partial".Length], "N", out _);
    }

    private static async Task VerifyAsync(string path, DownloadArtifact artifact, CancellationToken token, PublicationFileIdentity? identity = null)
    {
        var stamp = await InspectAsync(path, token, identity).ConfigureAwait(false);
        if (stamp.Bytes != artifact.Bytes || stamp.Hash != artifact.Sha256)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
    }

    internal static async Task<(long Bytes, string Hash)> InspectAsync(string path, CancellationToken token,
        PublicationFileIdentity? identity = null)
    {
        if (OrganizerPathSafety.CheckAncestors(path) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new FileNotFoundException("OutputOptions.InvalidArtifact");
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (identity is not null && (PublicationFileIdentity.Read(file.SafeFileHandle) != identity ||
            !ToolCleanupFile.HasSingleLink(file.SafeFileHandle)))
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        return (file.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)));
    }

    private string JournalPath(DownloadQueueItem item) => JournalPath(paths, item);
    internal static string JournalPath(AppPaths profile, DownloadQueueItem item) =>
        Path.Combine(profile.RootDirectory, "publications", $"{item.Id:N}-{item.JobSessionId:N}.json");

    private static DownloadArchiveReceipt? CompletedArchiveReceipt(DownloadQueueItem item, Journal journal)
    {
        if (journal.Archive is not { } receipt) return null;
        if (journal.JobId != item.Id || journal.SessionId != item.JobSessionId || receipt.JobId != item.Id ||
            !YtDlpArchivePolicy.IsName(receipt.Name) || YtDlpArchivePolicy.Identify(receipt.Identity.Provider, receipt.Identity.MediaId) != receipt.Identity ||
            journal.Entries.Any(entry => entry.Artifact.Required && entry.Artifact.State != DownloadArtifactState.Published))
            throw new InvalidDataException("Archive.InvalidStore");
        return receipt;
    }

    private static Task SaveAsync(string path, Journal journal, CancellationToken token)
    {
        // Authenticate intermediate receipts too. A retry must never bless an edited journal.
        if (journal.RefreshSource is not null)
        {
            try { journal = Seal(journal); }
            catch (CryptographicException ex) { throw new InvalidDataException("OutputOptions.InvalidJournal", ex); }
        }
        return WriteJournalAsync(path, journal, token);
    }

    private static Task WriteJournalAsync(string path, Journal journal, CancellationToken token)
    {
        OrganizerPathSafety.CheckAncestors(path);
        return AtomicJsonFile.WriteRawJsonAsync(path, JsonSerializer.Serialize(journal, JsonDefaults.Options), token);
    }

    private static IDisposable HoldDirectory(string path, bool create) =>
        OrganizerPathSafety.HoldDirectory(path, create, "OutputOptions.UnsafePath");

    private sealed record Journal(int Version, Guid JobId, Guid SessionId, string Workspace, string Destination, Entry[] Entries,
        DownloadArchiveReceipt? Archive = null, bool Partial = false, DownloadArtifactKind Lead = DownloadArtifactKind.PrimaryMedia,
        string? RefreshSource = null, string? Proof = null, Guid? Revision = null, string? OriginalJsonSha256 = null);
    private sealed record Entry(DownloadArtifact Artifact, string? Source, string? Stage, DateTime? Mtime,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        PublicationFileIdentity? Identity = null);
}
