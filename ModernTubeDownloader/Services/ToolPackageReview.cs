using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

// Keep the identity proof in the one-shot UI review. Persisted manifests remain compatible.
internal sealed record ToolPackageProof(IReadOnlyDictionary<string, ToolObjectStamp> Entries, int FileCount);
internal sealed record ToolObjectStamp(PublicationFileIdentity Identity, DateTime ModifiedUtc);

/// <summary>Validate the whole package before retiring even the first file.
/// Keep the verified handles open until disposition to avoid resolving paths a second time.</summary>
internal sealed class ToolPackageReview : IDisposable
{
    private const int MaximumHandles = 512;
    private readonly List<SafeFileHandle> folders = [];
    private readonly List<FileStream> files = [];
    private readonly Dictionary<string, ToolObjectStamp> entries = new(OrganizerPathSafety.Comparer);
    internal ToolPackageProof Proof => new(entries, files.Count);

    internal async Task VerifyAsync(string root, string[] directories, string[] paths,
        IReadOnlyDictionary<string, OwnedToolFile> recorded, bool deleting, ToolPackageProof? expected, CancellationToken token)
    {
        if (directories.Length + paths.Length >= MaximumHandles ||
            expected is not null && expected.Entries.Count != directories.Length + paths.Length + 1)
            throw new InvalidDataException();
        foreach (var path in directories.Prepend(root).OrderBy(path => path.Length))
        {
            token.ThrowIfCancellationRequested();
            var folder = ToolCleanupFile.Open(path, directory: true, deleteAccess: deleting);
            folders.Add(folder);
            Match(path, folder);
        }
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: deleting,
                deleting ? FileShare.None : FileShare.Read);
            FileStream stream;
            try { stream = new FileStream(handle, FileAccess.Read); }
            catch { handle.Dispose(); throw; }
            files.Add(stream);
            Match(path, handle);
            var owned = recorded[Path.GetRelativePath(root, path)];
            if (!ToolCleanupFile.HasSingleLink(handle) || File.GetAttributes(handle).HasFlag(FileAttributes.ReadOnly) ||
                stream.Length != owned.Length ||
                !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)),
                    owned.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
        }
        token.ThrowIfCancellationRequested();

        void Match(string path, SafeFileHandle handle)
        {
            var name = Path.GetRelativePath(root, path);
            var stamp = new ToolObjectStamp(PublicationFileIdentity.Read(handle) ?? throw new InvalidDataException(),
                File.GetLastWriteTimeUtc(handle));
            if (expected is not null && expected.Entries.GetValueOrDefault(name) != stamp)
                throw new InvalidDataException();
            entries.Add(name, stamp);
        }
    }

    internal void Retire(Action<long> removed)
    {
        // Once started, finish this small package before observing cancellation.
        if (files.Any(file => !ToolCleanupFile.HasSingleLink(file.SafeFileHandle))) throw new InvalidDataException();
        foreach (var file in files)
        {
            var length = file.Length;
            ToolCleanupFile.MarkForDeletion(file.SafeFileHandle);
            file.Dispose();
            removed(length);
        }
        foreach (var directory in folders.AsEnumerable().Reverse())
        {
            ToolCleanupFile.MarkForDeletion(directory);
            directory.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var file in files) file.Dispose();
        foreach (var directory in folders) directory.Dispose();
    }
}
