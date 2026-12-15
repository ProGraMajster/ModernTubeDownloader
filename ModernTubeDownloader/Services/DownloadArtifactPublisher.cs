using System.ComponentModel;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

internal sealed record ArtifactInput(DownloadArtifactKind Kind, string Format, string? Source, bool Required = false,
    string? Qualifier = null, DownloadArtifactMediaProbe? MediaProbe = null)
{
    internal string Suffix => Qualifier is null ? Format : $"{Qualifier}.{Format}";
}

internal sealed class DownloadArtifactPublisher(AppPaths paths, QueueStorageSafety? storage)
{
    private static readonly AtomicJsonFile.PathGateRegistry gates = new();
    private const int Version = 1;

    internal static ImmutableArray<DownloadArtifact>? Relocate(ImmutableArray<DownloadArtifact>? artifacts,
        IReadOnlyDictionary<string, string> changes) => artifacts is { } entries ?
        [.. entries.Select(entry => entry.Path is { } path && changes.TryGetValue(path, out var destination)
            ? entry with { Path = destination } : entry)] : null;

    internal async Task<DownloadArtifact[]?> ResumeAsync(DownloadQueueItem item, CancellationToken token, bool expectOriginalVideo = false)
    {
        var path = JournalPath(item);
        using var jobGate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        OrganizerPathSafety.CheckAncestors(path);
        var journal = await AtomicJsonFile.ReadAsync<Journal>(path, token).ConfigureAwait(false);
        if (journal is null) return null;
        if (journal.Version != Version || journal.JobId != item.Id || journal.SessionId != item.JobSessionId ||
            journal.Partial && journal.Archive is not null ||
            journal.Entries.Length is 0 or > 100 || journal.Entries.Count(entry => entry.Artifact.Kind == DownloadArtifactKind.PrimaryMedia) != 1)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        if (expectOriginalVideo && journal.Entries.Count(entry => entry.Artifact is
            { Kind: DownloadArtifactKind.AdditionalMedia, Required: true, Format: "mp4", MediaProbe: not null }) != 1)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        using var gate = await gates.AcquireAsync(journal.Destination, token).ConfigureAwait(false);
        return await CompleteAsync(path, journal, token).ConfigureAwait(false);
    }

    internal async Task<DownloadArtifact[]> PublishAsync(DownloadQueueItem item, string workspace, string destination,
        string relativeName, IReadOnlyList<ArtifactInput> inputs, bool preserveMtime, FileConflictBehavior conflict,
        CancellationToken token, DownloadArchiveReceipt? archive = null, bool partial = false)
    {
        if (partial && archive is not null) throw new InvalidDataException("Transfer.PartialArchive");
        var full = Path.GetFullPath(Path.Combine(destination, relativeName));
        if (!OrganizerPathSafety.IsWithin(full, destination) || full.Length > 240 || inputs.Count is 0 or > 100 ||
            inputs.Count(input => input.Kind == DownloadArtifactKind.PrimaryMedia && input.Required) != 1)
            throw new InvalidDataException("OutputOptions.UnsafePath");
        var directory = Path.GetDirectoryName(full)!;
        var path = JournalPath(item);
        using var jobGate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        if (OrganizerPathSafety.CheckAncestors(path) is not null) throw new InvalidDataException("OutputOptions.InvalidJournal");
        using var gate = await gates.AcquireAsync(directory, token).ConfigureAwait(false);
        using var folder = HoldDirectory(directory, create: true);
        var primary = inputs.Single(input => input.Kind == DownloadArtifactKind.PrimaryMedia);
        var suffixes = inputs.Where(input => input != primary && input.Source is not null).Select(input => input.Suffix).ToArray();
        if (suffixes.Append(primary.Suffix).Distinct(StringComparer.OrdinalIgnoreCase).Count() != suffixes.Length + 1)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
        foreach (var input in inputs) OrganizerPathSafety.ValidateName("output." + input.Suffix);
        var baseName = Path.GetFileNameWithoutExtension(full);
        var taken = Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 2; inputs.Any(input => taken.Contains($"{baseName}.{input.Suffix}")); index++)
        {
            if (conflict == FileConflictBehavior.Fail || index >= 10_000) throw new IOException("OutputOptions.OutputCollision");
            baseName = $"{Path.GetFileNameWithoutExtension(full)} ({index})";
        }
        var entries = new List<Entry>();
        foreach (var input in inputs.OrderBy(entry => entry.Kind == DownloadArtifactKind.PrimaryMedia))
        {
            var id = Guid.NewGuid();
            if (input.Source is null || !OrganizerPathSafety.IsWithin(input.Source, workspace) ||
                OrganizerPathSafety.CheckAncestors(input.Source) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            {
                if (input.Required) throw new InvalidDataException("OutputOptions.InvalidArtifact");
                entries.Add(new(new(id, item.Id, input.Kind, input.Format, false, DownloadArtifactState.OptionalMissing, null), null, null, null));
                continue;
            }
            var final = Path.Combine(directory, $"{baseName}.{input.Suffix}");
            if (final.Length > 250) throw new InvalidDataException("OutputOptions.UnsafePath");
            var stamp = await InspectAsync(input.Source, token).ConfigureAwait(false);
            if (stamp.Bytes == 0) throw new InvalidDataException("OutputOptions.InvalidArtifact");
            var stage = Path.Combine(directory, $".mtd-{id:N}.partial");
            var mtime = preserveMtime && input == primary ? File.GetLastWriteTimeUtc(input.Source) : (DateTime?)null;
            entries.Add(new(new DownloadArtifact(id, item.Id, input.Kind, input.Format, input.Required, DownloadArtifactState.Verified,
                final, stamp.Bytes, stamp.Hash) { MediaProbe = input.MediaProbe }, input.Source, stage, mtime));
        }

        var journal = new Journal(Version, item.Id, item.JobSessionId, workspace, directory, [.. entries], archive, partial);
        await SaveAsync(path, journal, token).ConfigureAwait(false);
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JournalSaved);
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
                    if (OrganizerPathSafety.CheckAncestors(source) is null) throw new FileNotFoundException("OutputOptions.InvalidArtifact");
                    if (OrganizerPathSafety.CheckAncestors(staged) is not null)
                    {
                        entry = entry with { Stage = Path.Combine(journal.Destination, $".mtd-{artifact.Id:N}-{Guid.NewGuid():N}.partial") };
                        journal.Entries[index] = entry;
                        await SaveAsync(journalPath, journal, token).ConfigureAwait(false);
                    }
                    await StageAsync(entry, token).ConfigureAwait(false);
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
            if (entry.Artifact.State == DownloadArtifactState.Staged && File.Exists(entry.Stage))
            {
                if (FindDestination(final)) throw new IOException("OutputOptions.OutputCollision");
                await VerifyAsync(entry.Stage, artifact, token).ConfigureAwait(false);
                File.Move(entry.Stage, final, overwrite: false);
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ArtifactRenamed);
            }
            await VerifyAsync(final, artifact, token).ConfigureAwait(false);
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

    private async Task StageAsync(Entry entry, CancellationToken token)
    {
        var stage = entry.Stage!;
        storage?.Preflight(Path.GetDirectoryName(stage)!, entry.Artifact.Bytes!.Value);
        using var sourceParent = HoldDirectory(Path.GetDirectoryName(entry.Source!)!, create: false);
        await using (var source = new FileStream(entry.Source!, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
        await using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            await source.CopyToAsync(file, token).ConfigureAwait(false);
            await file.FlushAsync(token).ConfigureAwait(false);
            file.Flush(true);
        }
        if (entry.Mtime is { } time) File.SetLastWriteTimeUtc(stage, time);
        await VerifyAsync(stage, entry.Artifact, token).ConfigureAwait(false);
    }

    private static bool FindDestination(string path) => Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!)
        .Any(file => OrganizerPathSafety.Comparer.Equals(file, path));

    private static bool ValidStageName(string name, Guid artifact)
    {
        var prefix = $".mtd-{artifact:N}";
        return name == prefix + ".partial" || name.StartsWith(prefix + "-", StringComparison.Ordinal) && name.EndsWith(".partial", StringComparison.Ordinal) &&
            Guid.TryParseExact(name[(prefix.Length + 1)..^".partial".Length], "N", out _);
    }

    private static async Task VerifyAsync(string path, DownloadArtifact artifact, CancellationToken token)
    {
        var stamp = await InspectAsync(path, token).ConfigureAwait(false);
        if (stamp.Bytes != artifact.Bytes || stamp.Hash != artifact.Sha256)
            throw new InvalidDataException("OutputOptions.InvalidArtifact");
    }

    private static async Task<(long Bytes, string Hash)> InspectAsync(string path, CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(path) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new FileNotFoundException("OutputOptions.InvalidArtifact");
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return (file.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)));
    }

    private string JournalPath(DownloadQueueItem item) => Path.Combine(paths.RootDirectory, "publications", $"{item.Id:N}-{item.JobSessionId:N}.json");

    internal async Task<bool> IsPartialPublicationAsync(DownloadQueueItem item, CancellationToken token)
    {
        var journal = await AtomicJsonFile.ReadAsync<Journal>(JournalPath(item), token).ConfigureAwait(false);
        return journal?.Partial == true;
    }

    internal async Task<DownloadArchiveReceipt?> ReadCompletedArchiveReceiptAsync(DownloadQueueItem item, CancellationToken token)
    {
        var journal = await AtomicJsonFile.ReadAsync<Journal>(JournalPath(item), token).ConfigureAwait(false);
        if (journal?.Archive is not { } receipt) return null;
        if (journal.JobId != item.Id || journal.SessionId != item.JobSessionId || receipt.JobId != item.Id ||
            !YtDlpArchivePolicy.IsName(receipt.Name) || YtDlpArchivePolicy.Identify(receipt.Identity.Provider, receipt.Identity.MediaId) != receipt.Identity ||
            journal.Entries.Any(entry => entry.Artifact.Required && entry.Artifact.State != DownloadArtifactState.Published))
            throw new InvalidDataException("Archive.InvalidStore");
        return receipt;
    }

    private static Task SaveAsync(string path, Journal journal, CancellationToken token)
    {
        OrganizerPathSafety.CheckAncestors(path);
        return AtomicJsonFile.WriteRawJsonAsync(path, JsonSerializer.Serialize(journal, JsonDefaults.Options), token);
    }

    private static FolderLease HoldDirectory(string path, bool create)
    {
        path = OrganizerPathSafety.DirectoryPath(path, allowRoot: true);
        var root = Path.GetPathRoot(path)!;
        var held = new FolderLease();
        var current = root;
        try
        {
            foreach (var segment in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (create && OrganizerPathSafety.CheckAncestors(current, directoriesOnly: true) is null)
                    Directory.CreateDirectory(current);
                var handle = CreateFile(current, 0, 1, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                held.Handles.Add(handle);
                if (handle.IsInvalid) throw new IOException("OutputOptions.UnsafePath", new Win32Exception(Marshal.GetLastWin32Error()));
                if (OrganizerPathSafety.CheckAncestors(current, directoriesOnly: true) is null)
                    throw new IOException("OutputOptions.UnsafePath");
            }
            return held;
        }
        catch { held.Dispose(); throw; }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    private sealed class FolderLease : IDisposable
    {
        internal List<SafeFileHandle> Handles { get; } = [];
        public void Dispose() { foreach (var handle in Handles.AsEnumerable().Reverse()) handle.Dispose(); }
    }

    private sealed record Journal(int Version, Guid JobId, Guid SessionId, string Workspace, string Destination, Entry[] Entries,
        DownloadArchiveReceipt? Archive = null, bool Partial = false);
    private sealed record Entry(DownloadArtifact Artifact, string? Source, string? Stage, DateTime? Mtime);
}
