using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

// Keep only a fixed-path, user-bound receipt. A failed operation may reuse the verified input,
// but a replacement with the same name must never be treated as the downloaded video.
internal sealed class SponsorSource(string session, DownloadQueueItem item) : IDisposable
{
    private readonly string path = Path.Combine(session, "sponsor-input.mp4");
    private readonly string receipt = Path.Combine(session, "sponsor-input.proof");
    private OwnedToolFile? original, proof;
    private FileStream? held;
    public void Dispose() => held?.Dispose();

    internal async Task<string?> FindAsync(CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(receipt) is null && OrganizerPathSafety.CheckAncestors(path) is null)
            return null;
        try
        {
            using var input = new FileStream(ToolCleanupFile.Open(receipt, false, false), FileAccess.Read);
            if (input.Length is <= 0 or > 2048) throw Changed();
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            if (!CryptographicOperations.FixedTimeEquals(await StampAsync(token).ConfigureAwait(false),
                ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser))) throw Changed();
            proof = new("", bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
            return path;
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException) { throw Changed(); }
    }

    internal async Task<string> RetainAsync(string source, CancellationToken token)
    {
        if (source == path) return path;
        if (!OrganizerPathSafety.IsWithin(source, session) || OrganizerPathSafety.CheckAncestors(source) is null ||
            !source.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) throw Changed();
        token.ThrowIfCancellationRequested();
        File.Move(source, path);
        var bytes = ProtectedData.Protect(await StampAsync(CancellationToken.None).ConfigureAwait(false), null, DataProtectionScope.CurrentUser);
        using var output = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(bytes);
        output.Flush(true);
        proof = new("", bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
        return path;
    }

    private async Task<byte[]> StampAsync(CancellationToken token)
    {
        var input = held = new FileStream(ToolCleanupFile.Open(path, false, false), FileAccess.Read);
        if (!ToolCleanupFile.HasSingleLink(input.SafeFileHandle)) throw Changed();
        var identity = PublicationFileIdentity.Read(input.SafeFileHandle);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        original = new("", input.Length, hash);
        return SHA256.HashData(Encoding.UTF8.GetBytes($"{item.Id:N}/{item.JobSessionId:N}/{item.LocalSponsor!.Proof}/{identity}/{hash}"));
    }

    internal async Task CleanRecoveredAsync()
    {
        try
        {
            if (await FindAsync(CancellationToken.None).ConfigureAwait(false) is not null)
                await CleanAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        finally { Dispose(); }
    }

    internal async Task CleanAsync()
    {
        Dispose();
        if (original is null || proof is null) return;
        try
        {
            OrganizerPathSafety.CheckAncestors(path);
            await ToolCleanupFile.DeleteFileAsync(path, original, CancellationToken.None).ConfigureAwait(false);
            await ToolCleanupFile.DeleteFileAsync(receipt, proof, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    private static InvalidDataException Changed() => new("SponsorServer.Source");
}
