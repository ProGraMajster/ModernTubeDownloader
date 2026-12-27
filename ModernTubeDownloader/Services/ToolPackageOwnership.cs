using System.Security.Cryptography;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record OwnedToolFile(string Name, long Length, string Sha256);

internal sealed record ToolPackageOwnership(OwnedToolFile[] Files, string[] Directories)
{
    private const int MaximumEntries = 100_000;

    internal static async Task<ToolPackageOwnership> CaptureAsync(string root, CancellationToken token)
    {
        var (files, directories) = Inspect(root, token);
        var owned = new List<OwnedToolFile>(files.Length);
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            await using var opened = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            owned.Add(new(Path.GetRelativePath(root, file), opened.Length,
                Convert.ToHexString(await SHA256.HashDataAsync(opened, token).ConfigureAwait(false))));
        }
        return new(owned.ToArray(), directories.Select(path => Path.GetRelativePath(root, path)).ToArray());
    }

    internal static (string[] Files, string[] Directories) Inspect(string root, CancellationToken token)
    {
        root = OrganizerPathSafety.LocalPath(root);
        if (OrganizerPathSafety.CheckAncestors(root, directoriesOnly: true) is null)
            throw new DirectoryNotFoundException();
        var files = new List<string>();
        var directories = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            token.ThrowIfCancellationRequested();
            if (OrganizerPathSafety.CheckAncestors(folder, directoriesOnly: true) is null)
                throw new DirectoryNotFoundException();
            using var lease = OrganizerPathSafety.HoldDirectory(folder, false, "Tools.Unsafe");
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                token.ThrowIfCancellationRequested();
                if (files.Count + directories.Count == MaximumEntries) throw new InvalidDataException("Tool package entry limit exceeded.");
                var name = Path.GetFileName(path);
                OrganizerPathSafety.ValidateName(name);
                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                    throw new InvalidDataException("Tool package contains an unsafe entry.");
                if ((attributes & FileAttributes.Directory) != 0) { directories.Add(path); pending.Push(path); }
                else files.Add(path);
            }
        }
        return (files.ToArray(), directories.ToArray());
    }
}
