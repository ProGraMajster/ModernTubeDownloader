using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record ExpertCacheScope(string Version, string RuntimeSha256);
internal enum ExpertCacheState { Ready, Busy, Unsafe }
internal enum ExpertCacheEntryState { Approved, Changed, Missing, Unowned, Unavailable, Removed, Cancelled }
internal sealed record ExpertCacheRow(int Number, long Bytes, ExpertCacheEntryState State, Guid? Receipt = null);
internal sealed record ExpertCacheReview(ExpertCacheState State, IReadOnlyList<ExpertCacheRow> Rows, ExpertCache.ClearPlan? Plan);
internal sealed record ExpertCacheClearResult(ExpertCacheState State, IReadOnlyList<ExpertCacheRow> Rows);

internal sealed partial class ExpertCache(AppPaths paths, IQueueStorageProbe? storage = null)
{
    internal const int MaximumEntries = 128;
    internal const int MaximumFileBytes = 256 * 1024;
    private const int MaximumScan = 512;
    private const int MaximumManifestBytes = 128 * 1024;
    private readonly IQueueStorageProbe space = storage ?? new QueueStorageProbe();

    internal sealed record Entry(Guid Key, string Name, long Bytes, string Hash, PublicationFileIdentity Identity, bool Current = true);
    internal sealed record Manifest(ExpertCacheScope Scope, PublicationFileIdentity Root, PublicationFileIdentity Bucket,
        Entry[] Entries, int Version = 1);
    internal sealed class ClearPlan(string profile, ExpertCacheScope scope, PublicationFileIdentity root,
        PublicationFileIdentity bucket, (Entry Entry, int Number)[] approved, IReadOnlyDictionary<Guid, DateTime> modified)
    {
        internal string Profile { get; } = profile;
        internal ExpertCacheScope Scope { get; } = scope;
        internal PublicationFileIdentity Root { get; } = root;
        internal PublicationFileIdentity Bucket { get; } = bucket;
        internal IReadOnlyList<(Entry Entry, int Number)> Approved { get; } = Array.AsReadOnly(approved);
        internal DateTime Modified(Entry entry) => modified[entry.Key];
        private int consumed;
        internal bool Take() => Interlocked.Exchange(ref consumed, 1) == 0;
    }

    internal Task<ExpertCacheReview> InspectAsync(ExpertCacheScope scope, CancellationToken token) =>
        Task.Run<ExpertCacheReview>(() =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                using var owner = OpenStore(scope, create: false);
                if (owner is null) return new(ExpertCacheState.Ready, [], null);
                var store = owner.State;
                var rows = new List<ExpertCacheRow>();
                var approved = new List<(Entry, int)>();
                var modified = new Dictionary<Guid, DateTime>();
                var entries = store.Entries.ToDictionary(entry => FileName(entry.Key), StringComparer.OrdinalIgnoreCase);
                foreach (var entry in store.Entries)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    var state = InspectEntry(owner.BucketPath, entry, timeout.Token, modified);
                    var number = rows.Count + 1;
                    rows.Add(new(number, entry.Bytes, state, entry.Key));
                    if (state == ExpertCacheEntryState.Approved) approved.Add((entry, number));
                }
                foreach (var file in Directory.EnumerateFileSystemEntries(owner.BucketPath).Take(MaximumScan + 1))
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (!entries.ContainsKey(Path.GetFileName(file))) rows.Add(new(rows.Count + 1, 0, ExpertCacheEntryState.Unowned));
                    if (rows.Count > MaximumScan) throw UnsafeStore();
                }
                return new ExpertCacheReview(ExpertCacheState.Ready, rows.AsReadOnly(), approved.Count == 0 ? null :
                    new ClearPlan(paths.RootDirectory, scope, store.Root, store.Bucket, approved.ToArray(), modified));
            }
            catch (CacheBusyException) { return new(ExpertCacheState.Busy, [], null); }
            catch (Exception error) when (IsCacheError(error)) { return new(ExpertCacheState.Unsafe, [], null); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { return new(ExpertCacheState.Unsafe, [], null); }
        }, token);

    internal Task<ExpertCacheClearResult> ClearAsync(ClearPlan plan, CancellationToken token, Guid? selected = null) =>
        Task.Run(async () =>
        {
            if (!OrganizerPathSafety.Comparer.Equals(paths.RootDirectory, plan.Profile) || !plan.Take())
                return new ExpertCacheClearResult(ExpertCacheState.Unsafe, []);
            // Restrict the one-use approval, never re-resolve by position after the review.
            var entries = plan.Approved.Where(pair => selected is null || pair.Entry.Key == selected).ToArray();
            if (entries.Length == 0) return new ExpertCacheClearResult(ExpertCacheState.Unsafe, []);
            var results = new List<ExpertCacheRow>();
            try
            {
                using var owner = OpenStore(plan.Scope, create: false);
                if (owner is null || owner.State.Root != plan.Root || owner.State.Bucket != plan.Bucket)
                    return new(ExpertCacheState.Unsafe, []);
                var receipts = owner.State.Entries.ToDictionary(entry => entry.Key);
                using (var verifiedManifest = owner.ProtectManifest())
                {
                    foreach (var (entry, number) in entries)
                    {
                        var state = token.IsCancellationRequested ? ExpertCacheEntryState.Cancelled :
                            receipts.GetValueOrDefault(entry.Key) != entry ? ExpertCacheEntryState.Changed :
                            DeleteEntry(owner.BucketPath, entry, token, plan.Modified(entry));
                        results.Add(new(number, entry.Bytes, state, entry.Key));
                        if (state == ExpertCacheEntryState.Removed)
                            CacheEntryRemoved?.Invoke();
                    }
                }
                // Reopen uses the original manifest if the host is interrupted here. A missing
                // object can never be reused or counted as a deletion in the next confirmation.
                var removed = entries.Where((_, index) => results[index].State == ExpertCacheEntryState.Removed)
                    .Select(pair => pair.Entry.Key).ToHashSet();
                if (removed.Count > 0)
                    await owner.SaveAsync(owner.State.Entries.Where(entry => !removed.Contains(entry.Key)).ToArray(), CancellationToken.None)
                        .ConfigureAwait(false);
                return new ExpertCacheClearResult(ExpertCacheState.Ready, results.AsReadOnly());
            }
            catch (CacheBusyException) { return new(ExpertCacheState.Busy, results.AsReadOnly()); }
            catch (Exception error) when (IsCacheError(error)) { return new(ExpertCacheState.Unsafe, results.AsReadOnly()); }
        });

    internal static Action? CacheEntryRemoved { get; set; }

    private static ExpertCacheEntryState InspectEntry(string folder, Entry entry, CancellationToken token,
        Dictionary<Guid, DateTime>? modified = null)
    {
        try
        {
            using var file = OpenEntry(folder, entry, false, token);
            modified?.Add(entry.Key, File.GetLastWriteTimeUtc(file.SafeFileHandle));
            return ExpertCacheEntryState.Approved;
        }
        catch (FileNotFoundException) { return ExpertCacheEntryState.Missing; }
        catch (InvalidDataException) { return ExpertCacheEntryState.Changed; }
        catch (Exception error) when (IsCacheError(error)) { return ExpertCacheEntryState.Unavailable; }
    }

    private static ExpertCacheEntryState DeleteEntry(string folder, Entry entry, CancellationToken token, DateTime modified)
    {
        try
        {
            using (var file = OpenEntry(folder, entry, true, token))
            {
                token.ThrowIfCancellationRequested();
                if (File.GetLastWriteTimeUtc(file.SafeFileHandle) != modified || !ToolCleanupFile.HasSingleLink(file.SafeFileHandle))
                    return ExpertCacheEntryState.Changed;
                ToolCleanupFile.MarkForDeletion(file.SafeFileHandle);
            }
            return ExpertCacheEntryState.Removed;
        }
        catch (OperationCanceledException) { return ExpertCacheEntryState.Cancelled; }
        catch (FileNotFoundException) { return ExpertCacheEntryState.Missing; }
        catch (InvalidDataException) { return ExpertCacheEntryState.Changed; }
        catch (Exception error) when (IsCacheError(error)) { return ExpertCacheEntryState.Unavailable; }
    }

    private static FileStream OpenEntry(string folder, Entry entry, bool deleteAccess, CancellationToken token)
    {
        var path = Path.Combine(folder, FileName(entry.Key));
        var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess, deleteAccess ? FileShare.None : FileShare.Read);
        FileStream? stream = null;
        try
        {
            if (!ToolCleanupFile.HasSingleLink(handle) || PublicationFileIdentity.Read(handle) != entry.Identity) throw UnsafeStore();
            stream = new FileStream(handle, FileAccess.Read);
            if (stream.Length != entry.Bytes) throw UnsafeStore();
            token.ThrowIfCancellationRequested();
            if (Hash(stream) != entry.Hash) throw UnsafeStore();
            stream.Position = 0;
            return stream;
        }
        catch { stream?.Dispose(); handle.Dispose(); throw; }
    }

    private Store? OpenStore(ExpertCacheScope scope, bool create)
    {
        ValidateScope(scope);
        var control = Path.Combine(paths.RootDirectory, "expert-cache-state");
        var root = Path.Combine(paths.RootDirectory, "expert-cache");
        var bucket = Path.Combine(root, scope.RuntimeSha256);
        if (!create && OrganizerPathSafety.CheckAncestors(Path.Combine(paths.RootDirectory, ".expert-operation.lock")) is null &&
            OrganizerPathSafety.CheckAncestors(control, true) is null && OrganizerPathSafety.CheckAncestors(bucket, true) is null)
            return null;
        var lease = EnterUtility();
        IDisposable? controlPin = null;
        IDisposable? pin = null;
        try
        {
            if (!create && OrganizerPathSafety.CheckAncestors(control, true) is null)
            {
                if (OrganizerPathSafety.CheckAncestors(bucket, true) is not null) throw UnsafeStore();
                lease.Dispose();
                return null;
            }
            controlPin = OrganizerPathSafety.HoldDirectory(control, create, "ExpertCache.Unsafe");
            var manifest = Path.Combine(control, scope.RuntimeSha256 + ".json");
            if (OrganizerPathSafety.CheckAncestors(bucket, true) is null)
            {
                if (OrganizerPathSafety.CheckAncestors(manifest) is not null) throw UnsafeStore();
                if (!create) { controlPin.Dispose(); lease.Dispose(); return null; }
                pin = OrganizerPathSafety.HoldDirectory(bucket, true, "ExpertCache.Unsafe");
                var created = new Manifest(scope, Identity(root), Identity(bucket), []);
                AtomicJsonFile.WriteRawJsonAsync(manifest, JsonSerializer.Serialize(created, JsonDefaults.Options))
                    .GetAwaiter().GetResult();
                return new Store(bucket, manifest, created, lease, pin, controlPin);
            }
            pin = OrganizerPathSafety.HoldDirectory(bucket, false, "ExpertCache.Unsafe");
            var state = ReadManifest(manifest, scope);
            if (state.Root != Identity(root) || state.Bucket != Identity(bucket)) throw UnsafeStore();
            return new Store(bucket, manifest, state, lease, pin, controlPin);
        }
        catch { pin?.Dispose(); controlPin?.Dispose(); lease.Dispose(); throw; }
    }

    internal IDisposable EnterUtility()
    {
        var folder = OrganizerPathSafety.HoldDirectory(paths.RootDirectory, false, "ExpertCache.Unsafe");
        var file = OrganizerPathSafety.CreateFile(Path.Combine(paths.RootDirectory, ".expert-operation.lock"), 0x80000080, 0,
            IntPtr.Zero, 4, 0x00200000, IntPtr.Zero);
        try
        {
            if (file.IsInvalid)
            {
                if (System.Runtime.InteropServices.Marshal.GetLastWin32Error() is 32 or 33) throw new CacheBusyException();
                throw UnsafeStore();
            }
            if ((File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                !ToolCleanupFile.HasSingleLink(file)) throw UnsafeStore();
            return new Gate(file, folder);
        }
        catch { file.Dispose(); folder.Dispose(); throw; }
    }

    private static Manifest ReadManifest(string path, ExpertCacheScope scope)
    {
        using var input = OpenManifest(path);
        return ReadManifest(input, scope);
    }

    private static FileStream OpenManifest(string path)
    {
        var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
        try
        {
            if (!ToolCleanupFile.HasSingleLink(handle)) throw UnsafeStore();
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    private static Manifest ReadManifest(FileStream input, ExpertCacheScope scope)
    {
        if (input.Length is < 2 or > MaximumManifestBytes) throw UnsafeStore();
        var state = JsonSerializer.Deserialize<Manifest>(input, JsonDefaults.Options);
        if (state is not { Version: 1, Root: not null, Bucket: not null, Entries.Length: <= MaximumEntries } ||
            state.Scope != scope || state.Entries.Any(entry => entry is not
                { Key: var key, Bytes: > 0 and <= MaximumFileBytes, Hash: { Length: 64 }, Identity: not null } ||
                key == Guid.Empty || !IsHex(entry.Hash) || !AllowedName(entry.Name)) ||
            state.Entries.Select(entry => entry.Key).Distinct().Count() != state.Entries.Length ||
            state.Entries.Where(entry => entry.Current).Select(entry => entry.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
                state.Entries.Count(entry => entry.Current))
            throw UnsafeStore();
        return state;
    }

    private static void ValidateScope(ExpertCacheScope scope)
    {
        if (scope.RuntimeSha256 is not { Length: 64 } || !IsHex(scope.RuntimeSha256) ||
            YtDlpReviewedReleases.Find(scope.Version, "x64", scope.RuntimeSha256) is null)
            throw UnsafeStore();
    }

    private static PublicationFileIdentity Identity(string folder)
    {
        using var handle = ToolCleanupFile.Open(folder, directory: true, deleteAccess: false);
        return PublicationFileIdentity.Read(handle) ?? throw UnsafeStore();
    }

    private static string FileName(Guid key) => key.ToString("N") + ".entry";
    private static bool IsHex(string value) => value.All(char.IsAsciiHexDigit);
    private static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
    private static InvalidDataException UnsafeStore() => new("ExpertCache.Unsafe");
    private static bool IsCacheError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;
    private sealed class CacheBusyException() : IOException("ExpertCache.Busy");
    private sealed class Gate(SafeFileHandle file, IDisposable folder) : IDisposable
    {
        public void Dispose() { file.Dispose(); folder.Dispose(); }
    }

    internal sealed class Store(string bucket, string manifest, Manifest state, IDisposable lease, IDisposable pin,
        IDisposable control) : IDisposable
    {
        internal string BucketPath { get; } = bucket;
        internal Manifest State { get; private set; } = state;
        internal IDisposable ProtectManifest()
        {
            var file = OpenManifest(manifest);
            try
            {
                var reloaded = ReadManifest(file, State.Scope);
                if (reloaded.Root != State.Root || reloaded.Bucket != State.Bucket || !reloaded.Entries.SequenceEqual(State.Entries))
                    throw UnsafeStore();
                return file;
            }
            catch { file.Dispose(); throw; }
        }
        internal async Task SaveAsync(Entry[] entries, CancellationToken token)
        {
            var saved = State with { Entries = entries };
            await AtomicJsonFile.WriteRawJsonAsync(manifest, JsonSerializer.Serialize(saved, JsonDefaults.Options), token).ConfigureAwait(false);
            State = saved;
        }
        public void Dispose() { pin.Dispose(); control.Dispose(); lease.Dispose(); }
    }
}
