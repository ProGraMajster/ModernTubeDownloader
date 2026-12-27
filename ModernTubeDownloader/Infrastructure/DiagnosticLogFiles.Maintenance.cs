using System.Security.Cryptography;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record ReviewedLog(string Name, long Bytes, DateTime ModifiedUtc,
    PublicationFileIdentity Identity, string Digest);

internal static partial class DiagnosticLogFiles
{
    internal static bool IsLog(string name) => IsEventFile(name) || LegacyName().IsMatch(name);

    // Same age threshold as RemoveOld. A matching name alone is insufficient to offer
    // manual removal. Require complete, readable events belonging to the named session.
    internal static ReviewedLog? Review(string folder, string name, CancellationToken token, ReviewedLog? expected = null)
    {
        if (!IsEventFile(name)) return null;
        var fields = name.Split('-');
        if (!Guid.TryParseExact(fields[4], "N", out var session)) return null;
        using var lease = OrganizerPathSafety.HoldDirectory(folder, false, "Logs.Unsafe");
        using var handle = ToolCleanupFile.Open(Path.Combine(folder, name), directory: false,
            deleteAccess: expected is not null, expected is null ? FileShare.Read : FileShare.None);
        var changed = File.GetLastWriteTimeUtc(handle);
        if (changed >= DateTime.UtcNow.Date || !ToolCleanupFile.HasSingleLink(handle) ||
            PublicationFileIdentity.Read(handle) is not { } identity) return null;
        using var input = new FileStream(handle, FileAccess.Read);
        var length = input.Length;
        if (length <= 0 || length > new DiagnosticLogLimits().FileBytes) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var line = new byte[FileAppLogger.MaximumLine];
        var used = 0;
        int read;
        while ((read = input.Read(line, used, line.Length - used)) != 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(line, used, read);
            var data = line.AsSpan(0, used + read);
            while (data.IndexOf((byte)'\n') is var end && end >= 0)
            {
                if (DiagnosticRecord.ReadForExport(data[..end]) is not { } row ||
                    row.ApplicationSessionId != session || fields[2] != $"v{row.SchemaVersion}") return null;
                data = data[(end + 1)..];
            }
            if (data.Length == line.Length) return null;
            used = data.Length;
            data.CopyTo(line);
        }
        if (used != 0) return null;
        var reviewed = new ReviewedLog(name, length, changed, identity, Convert.ToHexString(hash.GetHashAndReset()));
        if (expected is not null)
        {
            if (reviewed != expected || !ToolCleanupFile.HasSingleLink(handle)) return null;
            token.ThrowIfCancellationRequested();
            ToolCleanupFile.MarkForDeletion(handle);
        }
        return reviewed;
    }
}
