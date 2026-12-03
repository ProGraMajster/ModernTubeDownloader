using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal static class ToolCleanupFile
{
    private const uint DeleteAccess = 0x00010000;
    private const uint ReadAccess = 0x80000000;
    private const uint ReadAttributes = 0x00000080;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenExisting = 3;
    private const int FileDispositionInfo = 4;
    private const int FileAttributeTagInfo = 9;

    internal static async Task DeleteFileAsync(string path, OwnedToolFile expected, CancellationToken token)
    {
        using var handle = Open(path, directory: false);
        using var stream = new FileStream(handle, FileAccess.Read);
        if (stream.Length != expected.Length || !string.Equals(
            Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)), expected.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Managed tool content changed.");
        token.ThrowIfCancellationRequested();
        MarkForDeletion(handle);
    }

    internal static void CheckAccessible(string path)
    {
        using var handle = Open(path, directory: false);
    }

    internal static void DeleteStagedFile(string path)
    {
        using var handle = Open(path, directory: false);
        MarkForDeletion(handle);
    }

    internal static void DeleteEmptyDirectory(string path)
    {
        using var handle = Open(path, directory: true);
        MarkForDeletion(handle);
    }

    private static SafeFileHandle Open(string path, bool directory)
    {
        if (OrganizerPathSafety.CheckAncestors(path, directory) is null) throw new FileNotFoundException();
        // Deny shared writes and deletion. Delete the verified handle rather than
        // resolving the path again after hashing or validating its ancestors.
        var handle = CreateFileW(path, DeleteAccess | ReadAttributes | (directory ? 0u : ReadAccess),
            FileShare.Read, IntPtr.Zero, OpenExisting, OpenReparsePoint | (directory ? BackupSemantics : 0), IntPtr.Zero);
        try
        {
            if (handle.IsInvalid) throw NativeError();
            if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out var attributes, 8)) throw NativeError();
            if ((attributes.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                attributes.Attributes.HasFlag(FileAttributes.Directory) != directory)
                throw new InvalidDataException("Unsafe managed tool entry.");
            var name = new StringBuilder(Math.Max(260, path.Length + 16));
            var length = GetFinalPathNameByHandleW(handle, name, (uint)name.Capacity, 0);
            if (length == 0) throw NativeError();
            if (length >= name.Capacity || !string.Equals(name.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The managed tool entry resolved to another path.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void MarkForDeletion(SafeFileHandle handle)
    {
        byte delete = 1;
        if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref delete, 1)) throw NativeError();
    }

    private static IOException NativeError() => new("Managed tool entry could not be removed.",
        unchecked((int)(0x80070000u | (uint)Marshal.GetLastWin32Error())));

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag
    {
        internal FileAttributes Attributes;
        internal uint Tag;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out AttributeTag information, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref byte information, uint size);
}
