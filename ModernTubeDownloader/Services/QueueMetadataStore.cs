using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed class QueueMetadataUnavailableException : IOException
{
    internal const string MessageKey = "Queue.MetadataUnavailable";
    internal QueueMetadataUnavailableException() : base(MessageKey) { }
}

internal sealed class QueueMetadataStore(string queueFile)
{
    private const int InlineBytes = 64 * 1024;
    // Managed yt-dlp structured output is already bounded to 32 Mi UTF-16 code units.
    private const int MaximumBytes = 128 * 1024 * 1024;
    internal const string TemporaryPrefix = ".mtd-queue-";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly ConditionalWeakTable<QueueMetadataContent, QueueMetadataReference> LiveReferences = new();
    private DateTime nextSweep;
    internal string Root { get; } = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(queueFile))!, "QueueMetadata");

    internal static bool NeedsFile(string? value) =>
        value is { Length: >= InlineBytes / 3 } && Utf8.GetByteCount(value) >= InlineBytes;

    internal QueueMetadataContent Attach(QueueMetadataReference reference)
    {
        // A bad reference is an item-level error. Its row can still be displayed,
        // removed or recovered from a completed publication without opening it.
        var content = new QueueMetadataContent(null, Root, reference);
        LiveReferences.Add(content, reference);
        return content;
    }

    internal async Task<QueueMetadataReference> PersistAsync(QueueMetadataContent content, CancellationToken token)
    {
        var location = content.Current;
        if (location.Reference is { } existing)
        {
            if (!OrganizerPathSafety.Comparer.Equals(location.Owner, Root)) throw new QueueMetadataUnavailableException();
            return existing;
        }

        var text = location.Text!;
        if (Utf8.GetByteCount(text) > MaximumBytes)
            throw new IOException("Queued metadata exceeds the maximum supported blob size.");
        var data = Utf8.GetBytes(text);
        var hash = SHA256.HashData(data);
        var reference = new QueueMetadataReference(Guid.NewGuid(), data.Length, Convert.ToHexStringLower(hash));
        using var directory = OrganizerPathSafety.HoldDirectory(Root, create: true, QueueMetadataUnavailableException.MessageKey);
        var temporary = Path.Combine(Root, reference.Id.ToString("N") + ".pending");
        var owned = false;
        try
        {
            await using (var stream = NewFile(temporary, FileAccess.ReadWrite))
            {
                owned = true;
                var prefix = Math.Min(32 * 1024, data.Length);
                await stream.WriteAsync(data.AsMemory(0, prefix), token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
                StoreWriteTrace.Observer?.Invoke("metadata.pending", prefix);
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.MetadataWriteStarted);
                await stream.WriteAsync(data.AsMemory(prefix), token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
                StoreWriteTrace.Observer?.Invoke("metadata.pending", data.Length - prefix);
                stream.Position = 0;
                var storedHash = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
                if (stream.Length != data.Length || !hash.AsSpan().SequenceEqual(storedHash))
                    throw new IOException("New queued metadata did not verify.");
            }
            File.Move(temporary, Blob(reference.Id));
            owned = false;
            LiveReferences.Add(content, reference);
            content.RememberDurable(Root, reference);
            return reference;
        }
        finally { if (owned) TryDelete(temporary); }
    }

    internal async Task<string> ReadAsync(QueueMetadataContent? content, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var location = content?.Current;
        if (location?.Reference is not { } reference) return location?.Text ?? string.Empty;
        if (!OrganizerPathSafety.Comparer.Equals(location.Owner, Root) || reference.Id == Guid.Empty ||
            reference.Bytes is < InlineBytes or > MaximumBytes || reference.Sha256 is not { Length: 64 })
            throw new QueueMetadataUnavailableException();
        try
        {
            using var directory = OrganizerPathSafety.HoldDirectory(Root, create: false, QueueMetadataUnavailableException.MessageKey);
            QueueStoreTrace.Observer?.Invoke(new("MetadataOpenAttempt"));
            await using var stream = OpenRead(Blob(reference.Id));
            QueueStoreTrace.Observer?.Invoke(new("MetadataOpened", Bytes: stream.Length));
            if (stream.Length != reference.Bytes) throw new QueueMetadataUnavailableException();
            var data = GC.AllocateUninitializedArray<byte>(reference.Bytes);
            await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
            if (!Convert.ToHexStringLower(SHA256.HashData(data)).Equals(reference.Sha256, StringComparison.Ordinal))
                throw new QueueMetadataUnavailableException();
            return Utf8.GetString(data);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new QueueMetadataUnavailableException();
        }
    }

    internal void Sweep(IEnumerable<QueueMetadataReference?> committed, DateTime utcNow)
    {
        if (utcNow < nextSweep) return;
        nextSweep = utcNow.AddDays(1);
        var protectedIds = committed.OfType<QueueMetadataReference>().Select(reference => reference.Id).ToHashSet();
        foreach (var (content, reference) in LiveReferences)
            if (OrganizerPathSafety.Comparer.Equals(content.Current.Owner, Root)) protectedIds.Add(reference.Id);
        try
        {
            // Backup uses self-contained legacy JSON. Offline copies of the v1
            // store need their own snapshot of the blob directory.
            if (Directory.Exists(Root))
            {
                using var directory = OrganizerPathSafety.HoldDirectory(Root, create: false, QueueMetadataUnavailableException.MessageKey);
                SweepFiles(Root, "", [".blob", ".pending"], protectedIds, utcNow);
            }
            SweepFiles(Path.GetDirectoryName(Root)!, TemporaryPrefix, [".queue-tmp", ".legacy-tmp"], [], utcNow);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void SweepFiles(string directory, string prefix, string[] extensions, HashSet<Guid> protectedIds, DateTime utcNow)
    {
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!extensions.Contains(Path.GetExtension(path), StringComparer.Ordinal) || !name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out var id) || protectedIds.Contains(id))
                continue;
            var file = new FileInfo(path);
            if (file.LastWriteTimeUtc < utcNow.AddDays(-7) &&
                (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) == 0)
                TryDelete(path);
        }
    }

    internal static FileStream OpenRead(string path)
    {
        const uint genericRead = 0x80000000, shareRead = 1, openExisting = 3;
        const uint openReparsePoint = 0x00200000, overlapped = 0x40000000;
        var handle = OrganizerPathSafety.CreateFile(path, genericRead, shareRead, IntPtr.Zero,
            openExisting, openReparsePoint | overlapped, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid)
                throw Marshal.GetLastWin32Error() switch
                {
                    2 or 3 => new FileNotFoundException(),
                    5 => new UnauthorizedAccessException(),
                    var error => new IOException("Could not open the queue store file.", new Win32Exception(error))
                };
            if ((File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                throw new IOException("Queue store contains an unsafe file.");
            return new FileStream(handle, FileAccess.Read, 81920, isAsync: true);
        }
        catch { handle.Dispose(); throw; }
    }

    internal static FileStream NewFile(string path, FileAccess access = FileAccess.Write) =>
        new(path, FileMode.CreateNew, access, FileShare.None, 81920, useAsync: true);

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private string Blob(Guid id) => Path.Combine(Root, id.ToString("N") + ".blob");
}
