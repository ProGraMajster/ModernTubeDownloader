using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class ExpertCache
{
    internal Task<Use> BeginUseAsync(ExpertCacheScope scope, CancellationToken token) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            Store? owner = null;
            Use? use = null;
            try
            {
                owner = OpenStore(scope, create: true)!;
                var location = Path.Combine(paths.RootDirectory, "expert-cache-work", Guid.NewGuid().ToString("N"), "cache");
                var pinned = OrganizerPathSafety.HoldDirectory(location, true, "ExpertCache.Unsafe");
                use = new Use(owner, pinned, location, space);
                if (space.AvailableBytes(location) < MaximumFileBytes || space.AvailableBytes(owner.BucketPath) < MaximumFileBytes)
                    throw new IOException("Storage.LowSpace");
                use.Seed(token);
                return use;
            }
            catch (Exception error)
            {
                if (use is not null) use.Dispose();
                else owner?.Dispose();
                if (error is CacheBusyException || error.Message == "Storage.LowSpace") throw;
                if (IsCacheError(error)) throw UnsafeStore();
                throw;
            }
        }, token);

    private static bool AllowedName(string? name)
    {
        if (name == "soundcloud/client_id.json") return true;
        const string prefix = "youtube-sigfuncs/";
        return name is { Length: <= 120 } && name.StartsWith(prefix, StringComparison.Ordinal) &&
            name.EndsWith(".json", StringComparison.Ordinal) && name.Length > prefix.Length + 5 &&
            name.AsSpan(prefix.Length, name.Length - prefix.Length - 5).ToString()
                .All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ',' or '.');
    }

    internal sealed class Use(Store store, IDisposable pinned, string directory, IQueueStorageProbe space) : IDisposable
    {
        private readonly Dictionary<string, Entry> staged = new(StringComparer.Ordinal);
        private readonly HashSet<string> reported = new(StringComparer.Ordinal);
        private readonly HashSet<string> folders = new(StringComparer.Ordinal);
        private int disposed;
        internal string DirectoryPath { get; } = directory;

        internal void Configure(List<string> arguments)
        {
            var index = arguments.IndexOf("--no-cache-dir");
            arguments.RemoveAt(index);
            arguments.InsertRange(index, ["--cache-dir", DirectoryPath]);
            if (!arguments.Contains("--verbose")) arguments.Insert(0, "--verbose");
        }

        internal void Seed(CancellationToken token)
        {
            foreach (var entry in store.State.Entries.Where(entry => entry.Current))
            {
                token.ThrowIfCancellationRequested();
                FileStream source;
                try { source = OpenEntry(store.BucketPath, entry, false, token); }
                catch (Exception error) when (IsCacheError(error)) { continue; }
                using (source)
                {
                    if (space.AvailableBytes(DirectoryPath) < entry.Bytes) throw new IOException("Storage.LowSpace");
                    var target = ScratchPath(entry.Name);
                    var folder = Path.GetDirectoryName(target)!;
                    using var lease = OrganizerPathSafety.HoldDirectory(folder, true, "ExpertCache.Unsafe");
                    folders.Add(folder);
                    using var output = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    source.CopyTo(output);
                    output.Flush();
                    staged.Add(entry.Name, entry with { Identity = PublicationFileIdentity.Read(output.SafeFileHandle) ?? throw UnsafeStore() });
                }
            }
        }

        internal void Observe(string line)
        {
            const string prefix = "[debug] Saving ", suffix = " to cache";
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith(suffix, StringComparison.Ordinal) ||
                line.Length > 160) return;
            var raw = line[prefix.Length..^suffix.Length];
            var dot = raw.IndexOf('.');
            if (dot < 0) return;
            var name = raw[..dot] + "/" + raw[(dot + 1)..] + ".json";
            if (!AllowedName(name)) return;
            lock (reported)
                if (reported.Count < MaximumEntries) reported.Add(name);
        }

        internal void ObserveDiagnostics(string stderr)
        {
            foreach (var line in stderr.Split('\n')) Observe(line.TrimEnd('\r'));
        }

        internal async Task CommitAsync(CancellationToken token)
        {
            string[] names;
            lock (reported) names = reported.Order(StringComparer.Ordinal).ToArray();
            var entries = store.State.Entries.ToList();
            foreach (var name in names)
            {
                token.ThrowIfCancellationRequested();
                var previous = entries.FindIndex(entry => entry.Current && entry.Name == name);
                var prepared = ReadProduced(name);
                if (prepared is not { } output) continue;
                if (previous >= 0 && entries[previous].Hash == output.Receipt.Hash &&
                    InspectEntry(store.BucketPath, entries[previous], token) == ExpertCacheEntryState.Approved)
                    continue;
                if (entries.Count >= MaximumEntries || space.AvailableBytes(store.BucketPath) < output.Receipt.Bytes)
                    continue;

                var key = Guid.NewGuid();
                var destination = Path.Combine(store.BucketPath, FileName(key));
                using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await file.WriteAsync(output.Bytes, token).ConfigureAwait(false);
                file.Flush(true);
                var owned = output.Receipt with { Key = key, Identity = PublicationFileIdentity.Read(file.SafeFileHandle) ?? throw UnsafeStore() };
                if (previous >= 0) entries[previous] = entries[previous] with { Current = false };
                entries.Add(owned);
            }
            if (!entries.SequenceEqual(store.State.Entries)) await store.SaveAsync(entries.ToArray(), token).ConfigureAwait(false);
        }

        private (byte[] Bytes, Entry Receipt)? ReadProduced(string name)
        {
            var path = ScratchPath(name);
            var folder = Path.GetDirectoryName(path)!;
            try
            {
                using var lease = OrganizerPathSafety.HoldDirectory(folder, false, "ExpertCache.Unsafe");
                using var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
                if (!ToolCleanupFile.HasSingleLink(handle) || PublicationFileIdentity.Read(handle) is not { } identity) return null;
                using var input = new FileStream(handle, FileAccess.Read);
                if (input.Length is < 2 or > MaximumFileBytes) return null;
                var bytes = new byte[(int)input.Length];
                input.ReadExactly(bytes);
                if (!ValidPayload(name, bytes)) return null;
                var entry = new Entry(Guid.Empty, name, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), identity);
                staged[name] = entry;
                folders.Add(folder);
                return (bytes, entry);
            }
            catch (Exception error) when (IsCacheError(error)) { return null; }
        }

        private bool ValidPayload(string name, byte[] bytes)
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                PublicVideoMetadata.ReadString(root, "yt-dlp_version") != store.State.Scope.Version ||
                !root.TryGetProperty("data", out var value)) return false;
            if (name == "soundcloud/client_id.json")
                return value.ValueKind == JsonValueKind.String && value.GetString() is { Length: 32 } id && id.All(char.IsAsciiLetterOrDigit);
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() is > 0 and <= 4096 &&
                value.EnumerateArray().All(number => number.ValueKind == JsonValueKind.Number &&
                    number.TryGetInt32(out var index) && index is >= 0 and < 4096);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try
            {
                foreach (var entry in staged.Values) RemoveScratch(entry);
                foreach (var folder in folders) RemoveEmpty(folder);
            }
            finally
            {
                pinned.Dispose();
                RemoveEmpty(DirectoryPath);
                RemoveEmpty(Path.GetDirectoryName(DirectoryPath)!);
                store.Dispose();
            }
        }

        private void RemoveScratch(Entry entry)
        {
            var file = ScratchPath(entry.Name);
            try
            {
                using var parent = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(file)!, false, "ExpertCache.Unsafe");
                using var handle = ToolCleanupFile.Open(file, false, share: FileShare.None);
                if (!ToolCleanupFile.HasSingleLink(handle) || PublicationFileIdentity.Read(handle) != entry.Identity) return;
                using var stream = new FileStream(handle, FileAccess.Read);
                if (stream.Length == entry.Bytes && Hash(stream) == entry.Hash) ToolCleanupFile.MarkForDeletion(handle);
            }
            catch (Exception error) when (IsCacheError(error)) { }
        }

        private static void RemoveEmpty(string folder)
        {
            try { ToolCleanupFile.DeleteEmptyDirectory(folder); }
            catch (Exception error) when (IsCacheError(error)) { }
        }

        private string ScratchPath(string name) => Path.Combine(DirectoryPath, name.Replace('/', Path.DirectorySeparatorChar));
    }
}
