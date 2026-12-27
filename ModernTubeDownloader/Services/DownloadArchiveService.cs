using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed class DownloadArchiveService(AppPaths paths)
{
    private const int EntryLimit = 100_000;
    private const long StoreLimit = 32 * 1024 * 1024;
    // YtDlpArchivePolicy accepts ASCII providers and media IDs. Account for the longest
    // canonical TXT row, including the space and Windows line ending, for every entry.
    private const int MaximumRowBytes = 64 + 1 + 128 + 2;
    private const int TextLimit = EntryLimit * MaximumRowBytes;
    private static readonly JsonSerializerOptions StoreOptions = new(JsonDefaults.Options) { WriteIndented = false };
    private static readonly AtomicJsonFile.PathGateRegistry mutations = new();
    private static readonly AtomicJsonFile.PathGateRegistry running = new();

    internal async Task<IDisposable> ClaimAsync(string scope, DownloadArchiveIdentity identity, CancellationToken token)
    {
        // The lock key contains a digest rather than a provider-controlled path segment.
        var key = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(identity.Provider + "\n" + identity.MediaId)));
        return await running.AcquireAsync(Path.Combine(FileFor(scope) + ".operations", key), token).ConfigureAwait(false);
    }

    internal async Task<bool> ContainsAsync(string name, DownloadArchiveIdentity identity, CancellationToken token) =>
        (await ReadAsync(name, token).ConfigureAwait(false)).ContainsKey(identity);

    internal async Task<HashSet<string>> FindYoutubeIdsAsync(string name, IEnumerable<string> ids, CancellationToken token)
    {
        var entries = await ReadAsync(name, token).ConfigureAwait(false);
        return ids.Where(id => entries.ContainsKey(new DownloadArchiveIdentity("youtube", id))).ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<IReadOnlyList<DownloadArchiveEntry>> SearchAsync(string name, string query, int limit, CancellationToken token) =>
        (await ReadAsync(name, token).ConfigureAwait(false)).Values.Where(entry => entry.Identity.MediaId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            entry.Identity.Provider.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderByDescending(entry => entry.RecordedAt)
            .ThenBy(entry => entry.Identity.Provider, StringComparer.Ordinal).ThenBy(entry => entry.Identity.MediaId, StringComparer.Ordinal)
            .Take(Math.Clamp(limit, 1, 200)).ToArray();

    internal Task RecordAsync(DownloadArchiveReceipt receipt, CancellationToken token) => MutateAsync(receipt.Name, entries =>
    {
        if (entries.TryGetValue(receipt.Identity, out var existing) && existing.Origin == DownloadArchiveOrigin.VerifiedPublication) return false;
        entries[receipt.Identity] = new(receipt.Identity, DownloadArchiveOrigin.VerifiedPublication, DateTimeOffset.UtcNow, receipt.JobId);
        return true;
    }, token);

    internal Task RemoveAsync(string name, DownloadArchiveIdentity identity, CancellationToken token) =>
        MutateAsync(name, entries => entries.Remove(identity), token);

    internal async Task<(int Added, int Ignored)> ImportAsync(string name, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (rows, ignored) = await ReadTextAsync(path, token).ConfigureAwait(false);
        var added = 0;
        await MutateAsync(name, entries =>
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (entries.ContainsKey(row)) { ignored++; continue; }
                if (entries.Count >= EntryLimit) throw new InvalidDataException("Archive.TooLarge");
                entries.Add(row, new(row, DownloadArchiveOrigin.Imported, now));
                added++;
            }
            return added > 0;
        }, token).ConfigureAwait(false);
        return (added, ignored);
    }

    private static async Task<(HashSet<DownloadArchiveIdentity>, int)> ReadTextAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var length = file.Length;
        if (length > TextLimit) throw new InvalidDataException("Archive.TooLarge");
        var prefix = new byte[Math.Min(4, (int)length)];
        await file.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
        file.Position = 0;
        using var reader = new StreamReader(file, ArchiveEncoding(prefix), detectEncodingFromByteOrderMarks: false);
        var rows = new HashSet<DownloadArchiveIdentity>();
        var ignored = 0;
        // Never materialize an entire untrusted line. The archive parser accepts at most 256 characters.
        var block = new char[16384];
        var line = new char[256];
        var used = 0;
        try
        {
            int count;
            while ((count = await reader.ReadAsync(block.AsMemory(), token).ConfigureAwait(false)) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (file.Position > length) throw new InvalidDataException("Archive.InvalidStore");
                for (var i = 0; i < count; i++)
                {
                    var c = block[i];
                    if (c == '\0') throw new InvalidDataException("Archive.InvalidStore");
                    if (c is '\r' or '\n') { AcceptLine(false); used = 0; }
                    else if (used < line.Length) line[used++] = c;
                    else used = line.Length + 1;
                }
            }
        }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Archive.InvalidStore", error); }
        if (file.Position != length || file.Length != length) throw new InvalidDataException("Archive.InvalidStore");
        AcceptLine(true);
        return (rows, ignored);

        void AcceptLine(bool unterminated)
        {
            if (used == 0 || line[0] == '#') return;
            var value = new string(line, 0, Math.Min(used, line.Length));
            if (used <= line.Length && string.IsNullOrWhiteSpace(value)) return;
            if (used > line.Length || YtDlpArchivePolicy.ParseArchiveLine(value) is not { } identity)
            {
                // Preserve upstream's skipped-line accounting, but refuse a torn final record.
                if (unterminated) throw new InvalidDataException("Archive.InvalidStore");
                ignored++;
            }
            else if (!rows.Add(identity)) ignored++;
            else if (rows.Count > EntryLimit) throw new InvalidDataException("Archive.TooLarge");
        }
    }

    // Keep BOM-based TXT compatibility without silently replacing truncated code units.
    private static Encoding ArchiveEncoding(ReadOnlySpan<byte> prefix)
    {
        if (prefix.StartsWith(Encoding.UTF32.Preamble)) return new UTF32Encoding(false, true, true);
        if (prefix is [0, 0, 0xfe, 0xff]) return new UTF32Encoding(true, true, true);
        if (prefix.StartsWith(Encoding.Unicode.Preamble)) return new UnicodeEncoding(false, true, true);
        if (prefix.StartsWith(Encoding.BigEndianUnicode.Preamble)) return new UnicodeEncoding(true, true, true);
        return new UTF8Encoding(true, true);
    }

    internal async Task ExportAsync(string name, string path, CancellationToken token)
    {
        var destination = Path.GetFullPath(path);
        var rows = await ReadAsync(name, token).ConfigureAwait(false);
        await Task.Run(() => PublishText(destination, rows.Keys, token), token).ConfigureAwait(false);
    }

    private static void PublishText(string destination, IEnumerable<DownloadArchiveIdentity> rows, CancellationToken token)
    {
        var folder = Path.GetDirectoryName(destination) ?? throw new IOException("Archive.InvalidStore");
        OrganizerPathSafety.ValidateName(Path.GetFileName(destination));
        using var held = OrganizerPathSafety.HoldDirectory(folder, false, "Archive.InvalidStore");
        using var file = ToolCleanupFile.CreateExclusive(Path.Combine(folder, $".mtd-archive-{Guid.NewGuid():N}.tmp"));
        var handle = file.SafeFileHandle;
        var published = false;
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            var used = 0;
            long written = 0;
            foreach (var key in rows.OrderBy(row => row.Provider, StringComparer.Ordinal).ThenBy(row => row.MediaId, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (used + MaximumRowBytes > buffer.Length) WriteChunk();
                used += Encoding.UTF8.GetBytes(key.Provider, buffer.AsSpan(used));
                buffer[used++] = (byte)' ';
                used += Encoding.UTF8.GetBytes(key.MediaId, buffer.AsSpan(used));
                buffer[used++] = (byte)'\r';
                buffer[used++] = (byte)'\n';
            }
            if (used != 0) WriteChunk();
            file.Flush(true);
            file.Position = 0;
            if (file.Length != written || !digest.GetHashAndReset().AsSpan().SequenceEqual(SHA256.HashData(file)) ||
                !ToolCleanupFile.HasSingleLink(handle)) throw new IOException("Archive.InvalidStore");
            token.ThrowIfCancellationRequested();
            published = PublicationFileIdentity.TryRename(handle, destination);
            if (!published) throw new IOException("Archive.InvalidStore");

            void WriteChunk()
            {
                written += used;
                if (written > TextLimit) throw new InvalidDataException("Archive.TooLarge");
                digest.AppendData(buffer, 0, used);
                file.Write(buffer, 0, used);
                StoreWriteTrace.Observer?.Invoke("archive.pending", used);
                token.ThrowIfCancellationRequested();
                used = 0;
            }
        }
        finally
        {
            // This is the original, exclusive CREATE_NEW handle. Never reopen a staging path for cleanup.
            if (!published && ToolCleanupFile.HasSingleLink(handle)) ToolCleanupFile.MarkForDeletion(handle);
        }
    }

    private async Task MutateAsync(string name, Func<Dictionary<DownloadArchiveIdentity, DownloadArchiveEntry>, bool> change, CancellationToken token)
    {
        var path = FileFor(name);
        using var gate = await mutations.AcquireAsync(path, token).ConfigureAwait(false);
        var rows = await ReadAsync(name, token).ConfigureAwait(false);
        if (!change(rows)) return;
        if (rows.Count > EntryLimit) throw new InvalidDataException("Archive.TooLarge");
        var json = JsonSerializer.Serialize(new Store(1, [.. rows.Values]), StoreOptions);
        if (Encoding.UTF8.GetByteCount(json) > StoreLimit) throw new InvalidDataException("Archive.TooLarge");
        await AtomicJsonFile.WriteRawJsonAsync(path, json, token).ConfigureAwait(false);
    }

    private async Task<Dictionary<DownloadArchiveIdentity, DownloadArchiveEntry>> ReadAsync(string name, CancellationToken token)
    {
        var path = FileFor(name);
        var exists = OrganizerPathSafety.CheckAncestors(path) is not null;
        if (exists && new FileInfo(path).Length > StoreLimit)
            throw new InvalidDataException("Archive.TooLarge");
        var store = await AtomicJsonFile.ReadAsync<Store>(path, token).ConfigureAwait(false);
        if (store is null) return exists ? throw new InvalidDataException("Archive.InvalidStore") : [];
        if (store.Schema is not 1 || store.Entries is not { Length: <= EntryLimit }) throw new InvalidDataException("Archive.InvalidStore");
        var result = new Dictionary<DownloadArchiveIdentity, DownloadArchiveEntry>();
        foreach (var entry in store.Entries)
            if (entry?.Identity is not { } identity || YtDlpArchivePolicy.Identify(identity.Provider, identity.MediaId) != identity ||
                !Enum.IsDefined(entry.Origin) || entry.Origin == DownloadArchiveOrigin.VerifiedPublication != entry.JobId.HasValue ||
                !result.TryAdd(identity, entry)) throw new InvalidDataException("Archive.InvalidStore");
        return result;
    }

    private string FileFor(string name) => YtDlpArchivePolicy.IsName(name)
        ? Path.Combine(paths.RootDirectory, "download-archives", name.ToLowerInvariant() + ".json") : throw new ArgumentException("Archive.Invalid");

    private sealed record Store(int Schema, DownloadArchiveEntry[] Entries);
}
