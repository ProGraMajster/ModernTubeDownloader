using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record WindowsStorageVolume(string Mount, string Id, bool CanAdopt)
{
    internal static WindowsStorageVolume? Find(string directory)
    {
        var path = Path.GetFullPath(directory);
        var mount = new StringBuilder(32768);
        var id = new StringBuilder(64);
        if (!GetVolumePathName(path, mount, mount.Capacity) ||
            !GetVolumeNameForVolumeMountPoint(mount.ToString(), id, id.Capacity))
            return null;
        var format = new StringBuilder(32);
        var fixedNtfs = GetDriveType(mount.ToString()) == 3 &&
            GetVolumeInformation(mount.ToString(), IntPtr.Zero, 0, out _, out _, out _, format, format.Capacity) &&
            format.ToString().Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        return new(mount.ToString(), id.ToString(), fixedNtfs);
    }

    internal static bool CanRename(string work, string destination) =>
        Find(work) is { CanAdopt: true } left && Find(destination) is { CanAdopt: true } right &&
        OrganizerPathSafety.Comparer.Equals(left.Id, right.Id);

    internal static long? Available(string directory) =>
        GetDiskFreeSpaceEx(directory, out var bytes, out _, out _) ? (long)Math.Min(bytes, (ulong)long.MaxValue) : null;

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumePathName(string path, StringBuilder mount, int length);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder id, int length);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string mount);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeInformation(string mount, IntPtr label, int labelLength, out uint serial,
        out uint componentLength, out uint flags, StringBuilder format, int formatLength);

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);
}

internal sealed record PublicationFileIdentity(ulong VolumeSerial, ulong FileIdLow, ulong FileIdHigh)
{
    internal static PublicationFileIdentity? Read(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, 18, out var id, (uint)Marshal.SizeOf<FileId>())
            ? new(id.VolumeSerial, id.Low, id.High) : null;

    internal static PublicationFileIdentity? Read(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(handle);
    }

    internal static bool TryRename(SafeFileHandle handle, string destination)
    {
        // FILE_RENAME_INFO uses a variable-length, inline UTF-16 pathname.
        // Its first two fields are zero: fail on collision, use the absolute path.
        var name = Encoding.Unicode.GetBytes(destination + '\0');
        var lengthOffset = IntPtr.Size * 2;
        var data = new byte[lengthOffset + sizeof(int) + name.Length];
        BitConverter.TryWriteBytes(data.AsSpan(lengthOffset), name.Length - sizeof(char));
        name.CopyTo(data, lengthOffset + sizeof(int));
        return SetFileInformationByHandle(handle, 3, data, (uint)data.Length);
    }

    internal static void MarkForDeletion(SafeFileHandle handle)
    {
        // FILE_DISPOSITION_INFO contains a single BOOLEAN.
        SetFileInformationByHandle(handle, 4, [1], 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId
    {
        internal ulong VolumeSerial, Low, High;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, out FileId info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, byte[] info, uint length);
}
