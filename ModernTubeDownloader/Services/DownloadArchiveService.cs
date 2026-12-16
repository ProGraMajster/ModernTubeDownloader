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
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (file.Length > 8 * 1024 * 1024) throw new InvalidDataException("Archive.TooLarge");
        using var reader = new StreamReader(file);
        var rows = new HashSet<DownloadArchiveIdentity>();
        var ignored = 0;
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            if (rows.Count >= EntryLimit) throw new InvalidDataException("Archive.TooLarge");
            if (YtDlpArchivePolicy.ParseArchiveLine(line) is not { } identity || !rows.Add(identity)) ignored++;
        }
        var added = 0;
        await MutateAsync(name, entries =>
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var row in rows)
                if (entries.TryAdd(row, new(row, DownloadArchiveOrigin.Imported, now))) added++;
                else ignored++;
            return added > 0;
        }, token).ConfigureAwait(false);
        return (added, ignored);
    }

    internal async Task ExportAsync(string name, string path, CancellationToken token)
    {
        var rows = await ReadAsync(name, token).ConfigureAwait(false);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await using var writer = new StreamWriter(file, new UTF8Encoding(false));
        foreach (var key in rows.Keys.OrderBy(row => row.Provider, StringComparer.Ordinal).ThenBy(row => row.MediaId, StringComparer.Ordinal))
            await writer.WriteLineAsync($"{key.Provider} {key.MediaId}".AsMemory(), token).ConfigureAwait(false);
        await writer.FlushAsync(token).ConfigureAwait(false);
        file.Flush(true);
    }

    private async Task MutateAsync(string name, Func<Dictionary<DownloadArchiveIdentity, DownloadArchiveEntry>, bool> change, CancellationToken token)
    {
        var path = FileFor(name);
        using var gate = await mutations.AcquireAsync(path, token).ConfigureAwait(false);
        var rows = await ReadAsync(name, token).ConfigureAwait(false);
        if (!change(rows)) return;
        if (rows.Count > EntryLimit) throw new InvalidDataException("Archive.TooLarge");
        var json = JsonSerializer.Serialize(new Store(1, [.. rows.Values]), JsonDefaults.Options);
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
