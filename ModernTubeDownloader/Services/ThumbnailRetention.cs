using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal sealed record ThumbnailRetentionStats(long BudgetBytes, long StoredBytes, long NotificationBytes,
    long UnmanagedBytes, long CandidateBytes, long ReclaimedBytes, int SkippedCount, bool Complete, TimeSpan Elapsed,
    int CandidateCount = 0, int ReclaimedCount = 0, DateTime? OldestCandidateUtc = null,
    int StoredCount = 0, int NotificationCount = 0, int UnmanagedCount = 0);

internal sealed class ThumbnailRetentionReview(ThumbnailRetention owner, PublicationFileIdentity? directory,
    ThumbnailRetentionStats stats, IReadOnlyList<ThumbnailRetention.Candidate> candidates)
{
    private int consumed;
    internal ThumbnailRetentionStats Stats { get; } = stats;
    internal IReadOnlyList<ThumbnailRetention.Candidate> Candidates { get; } = candidates;
    internal bool Take(ThumbnailRetention current, PublicationFileIdentity identity) =>
        ReferenceEquals(owner, current) && directory == identity && Interlocked.Exchange(ref consumed, 1) == 0;
}

/// <summary>One owner for thumbnail publication, automatic admission and manual maintenance.
/// A legacy .img, a temporary file or even a plausible filename is never proof of ownership.</summary>
internal sealed class ThumbnailRetention(AppPaths paths, IAppLogger logger, Func<long>? diskBudgetBytes)
{
    internal const int HeaderBytes = 128;
    private const int MaximumEntries = 16_384;
    private const int MaximumCandidates = 1_024;
    private const long MaximumReviewBytes = 128L * 1024 * 1024;
    private const string Original = ".mtd-thumb", Repair = ".repair.mtd-thumb", Notification = ".notification.png";
    private static readonly TimeSpan MaximumAge = TimeSpan.FromDays(30);
    private readonly object sync = new();
    private readonly object pinSync = new();
    private readonly Dictionary<string, int> pins = new(StringComparer.Ordinal);
    private string Folder => paths.ThumbnailCacheDirectory;
    private readonly ConcurrentDictionary<string, DateTime> recency = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTime> touched = new(StringComparer.Ordinal);
    private Inventory? index;
    internal int InventoryCount { get; private set; }
    internal Action? BeforePublish { get; init; }
    private long Budget => Math.Clamp(diskBudgetBytes?.Invoke() ?? AppSettings.DefaultThumbnailDiskBudgetMiB * 1024L * 1024,
        0, AppSettings.MaximumThumbnailDiskBudgetMiB * 1024L * 1024);

    internal sealed record Candidate(string Name, long Bytes, DateTime Modified, DateTime Used,
        PublicationFileIdentity Identity, string Digest);

    private sealed class Inventory(PublicationFileIdentity identity)
    {
        internal readonly PublicationFileIdentity Identity = identity;
        internal readonly Dictionary<string, (long Bytes, DateTime Modified)> Entries = new(StringComparer.Ordinal);
        internal readonly DateTime Created = DateTime.UtcNow;
        internal long Stored, Notifications, Unmanaged;
        internal int NotificationCount, UnmanagedCount;
        internal int StoredCount => Entries.Count + NotificationCount;
        internal int Skipped, Count;
        internal bool Complete = true;
        internal bool CheckedAge;
    }

    internal static string Key(string url) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
    internal string NotificationPath(string key) => Path.Combine(Folder, key + Notification);
    internal string OriginalPath(string key) => Path.Combine(Folder, key + Original);

    // Display leases also cover the interval between decoding and presentation.
    // Do not wait on the disk maintenance lock on the UI thread.
    internal IDisposable Pin(string key)
    {
        lock (pinSync) pins[key] = pins.GetValueOrDefault(key) + 1;
        return new ImageLease(this, key);
    }

    private sealed class ImageLease(ThumbnailRetention owner, string key) : IDisposable
    {
        private int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            lock (owner.pinSync)
                if (--owner.pins[key] == 0) owner.pins.Remove(key);
        }
    }

    // Hot memory hits never wait for maintenance or perform file I/O.
    internal void Touch(string key)
    {
        var now = DateTime.UtcNow;
        if (recency.TryGetValue(key, out var previous) && recency.TryUpdate(key, now, previous))
            touched[key] = now;
    }

    // The verified original's timestamp is the durable fallback. No URL index, rewrite
    // per frame or unbounded shutdown I/O. Losing hot hints only affects eviction order.
    internal Task FlushUsageAsync(CancellationToken token) => Task.Run(() =>
    {
        if (Budget == 0 || touched.IsEmpty) return;
        lock (sync)
        {
            try
            {
                using var pin = Hold(create: false);
                var identity = FolderIdentity();
                long remaining = 16L << 20;
                foreach (var hit in touched.OrderByDescending(item => item.Value).Take(128))
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var suffix in new[] { Original, Repair })
                    {
                        var name = hit.Key + suffix;
                        try
                        {
                            using var input = Open(name, delete: false);
                            if (input.Length > remaining) break;
                            remaining -= input.Length;
                            ReadOwned(input, identity, name, ThumbnailCacheService.MaximumImageBytes, out var verified);
                            if (verified.Modified < hit.Value && ToolCleanupFile.HasSingleLink(input.SafeFileHandle))
                                File.SetLastWriteTimeUtc(Path.Combine(Folder, name), hit.Value);
                            break;
                        }
                        catch (Exception error) when (IsCacheError(error)) { }
                    }
                    touched.TryRemove(hit);
                }
            }
            catch (Exception error) when (IsCacheError(error)) { }
        }
    }, token);

    internal byte[]? Read(string key, int maximumBytes, CancellationToken token, bool notification = false)
    {
        if (Budget == 0) return null;
        try
        {
            // First ordinary lookup establishes the validated cache root, even
            // if the server response subsequently fails validation.
            using var pin = Hold(create: !notification);
            var identity = FolderIdentity();
            foreach (var suffix in new[] { Original, Repair, ".img" })
            {
                token.ThrowIfCancellationRequested();
                var name = key + suffix;
                try
                {
                    using var input = Open(name, delete: false);
                    if (suffix == ".img") return ReadRaw(input, maximumBytes);
                    var bytes = ReadOwned(input, identity, name, maximumBytes, out _);
                    if (!notification)
                    {
                        var now = DateTime.UtcNow;
                        if (recency.ContainsKey(key) || recency.Count < MaximumEntries) recency[key] = now;
                        // The verified single-link handle denies rename, replacement and data writes.
                        try { File.SetLastWriteTimeUtc(Path.Combine(Folder, name), now); }
                        catch (Exception error) when (IsCacheError(error)) { }
                    }
                    return bytes;
                }
                catch (Exception error) when (IsCacheError(error)) { }
            }
        }
        catch (Exception error) when (IsCacheError(error)) { }
        return null;
    }

    internal byte[]? ReadNotification(string key, int maximumBytes)
    {
        if (Budget == 0) return null;
        try
        {
            using var pin = Hold(create: false);
            using var input = Open(key + Notification, delete: false);
            return ReadRaw(input, maximumBytes);
        }
        catch (Exception error) when (IsCacheError(error)) { return null; }
    }

    private static byte[] ReadRaw(FileStream input, int limit)
    {
        if (input.Length <= 0 || input.Length > limit) throw new InvalidDataException();
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    // The receipt and payload are one object. Interrupted publication can never leave a
    // previously existing file paired with a new receipt or a receipt pointing elsewhere.
    private static byte[] Receipt(PublicationFileIdentity directory, PublicationFileIdentity file, string name,
        long length, byte[] digest)
    {
        using var buffer = new MemoryStream(HeaderBytes);
        using var writer = new BinaryWriter(buffer);
        writer.Write("MTDTHM01"u8);
        writer.Write(directory.VolumeSerial); writer.Write(directory.FileIdLow); writer.Write(directory.FileIdHigh);
        writer.Write(file.VolumeSerial); writer.Write(file.FileIdLow); writer.Write(file.FileIdHigh);
        writer.Write(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
        writer.Write(length);
        writer.Write(digest);
        return buffer.ToArray();
    }

    private static byte[] ReadOwned(FileStream input, PublicationFileIdentity directory, string name,
        int maximumBytes, out Candidate candidate)
    {
        var length = input.Length - HeaderBytes;
        if (length <= 0 || length > maximumBytes) throw new InvalidDataException();
        Span<byte> receipt = stackalloc byte[HeaderBytes];
        input.ReadExactly(receipt);
        var identity = Identity(input.SafeFileHandle);
        var bytes = new byte[(int)length];
        input.ReadExactly(bytes);
        var digest = SHA256.HashData(bytes);
        if (!receipt.SequenceEqual(Receipt(directory, identity, name, length, digest))) throw new InvalidDataException();
        var modified = File.GetLastWriteTimeUtc(input.SafeFileHandle);
        candidate = new(name, input.Length, modified, modified, identity, Convert.ToHexString(digest));
        return bytes;
    }

    internal void Store(string key, byte[] bytes, CancellationToken token)
    {
        var cost = bytes.Length + HeaderBytes;
        if (cost > Budget) return;
        try
        {
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                using var pin = Hold(create: true);
                var state = InventoryForWrite(token);
                var budget = Budget;
                if (!state.Complete || cost > budget) return;
                var name = key + Original;
                if (state.Entries.ContainsKey(name)) name = key + Repair;
                if (state.Entries.ContainsKey(name)) return;
                Publish(state, name, bytes, original: true, token);
            }
        }
        catch (Exception error) when (IsCacheError(error))
        {
            // A full/denied cache must not invalidate an already decoded image.
            logger.Warning($"Thumbnail persistence unavailable ({error.GetType().Name}).");
        }
    }

    internal bool StoreNotification(string key, byte[] bytes)
    {
        // Windows supplies no reliable lifetime acknowledgement for the returned path.
        // Never replace or expire it. Degrade to text when the notification pool fills.
        if (!Monitor.TryEnter(sync)) return false;
        try
        {
            using var pin = Hold(create: false);
            var state = InventoryForWrite(default);
            var budget = Budget;
            if (!state.Complete || state.Count >= MaximumEntries || state.Notifications + bytes.Length > budget / 4 ||
                state.Stored + bytes.Length > budget) return false;
            return Publish(state, key + Notification, bytes, original: false, default);
        }
        catch (Exception error) when (IsCacheError(error)) { return false; }
        finally { Monitor.Exit(sync); }
    }

    private bool Publish(Inventory state, string name, byte[] bytes, bool original, CancellationToken token)
    {
        if (original ? Suffix(name) is not (Original or Repair) : Suffix(name) != Notification)
            throw new InvalidDataException();
        using var output = ToolCleanupFile.CreateExclusive(Path.Combine(Folder, $".{Guid.NewGuid():N}.tmp"));
        var published = false;
        try
        {
            if (original)
                output.Write(Receipt(state.Identity, Identity(output.SafeFileHandle), name, bytes.Length, SHA256.HashData(bytes)));
            output.Write(bytes);
            output.Flush();
            BeforePublish?.Invoke();
            token.ThrowIfCancellationRequested();
            // Reserve space only after the staging write succeeds. A full volume must not
            // turn a failed cache write into eviction of a previously usable image.
            if (original)
            {
                var budget = Budget;
                if (!state.CheckedAge || state.Stored + output.Length > budget || state.Count >= MaximumEntries)
                {
                    Apply(state, Plan(state, budget, output.Length, token), token, output.Length);
                    state.CheckedAge = true;
                }
            }
            token.ThrowIfCancellationRequested();
            var currentBudget = Budget;
            if (state.Stored + output.Length > currentBudget || state.Count >= MaximumEntries ||
                !original && state.Notifications + output.Length > currentBudget / 4) return false;
            if (!ToolCleanupFile.HasSingleLink(output.SafeFileHandle) ||
                !PublicationFileIdentity.TryRename(output.SafeFileHandle, Path.Combine(Folder, name))) throw new IOException();
            published = true;
            state.Stored += output.Length;
            state.Count++;
            if (!original) { state.Notifications += output.Length; state.NotificationCount++; }
            else
            {
                var now = DateTime.UtcNow;
                state.Entries[name] = (output.Length, now);
                recency[name[..64]] = now;
            }
            return true;
        }
        finally
        {
            if (!published) ToolCleanupFile.MarkForDeletion(output.SafeFileHandle);
        }
    }

    private Inventory InventoryForWrite(CancellationToken token)
    {
        var identity = FolderIdentity();
        if (index is null || index.Identity != identity || DateTime.UtcNow - index.Created >= TimeSpan.FromHours(6))
            index = Scan(identity, token);
        return index;
    }

    private Inventory Scan(PublicationFileIdentity identity, CancellationToken token)
    {
        InventoryCount++;
        var state = new Inventory(identity);
        foreach (var item in new DirectoryInfo(Folder).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if (++state.Count > MaximumEntries) { state.Complete = false; break; }
            if (item is not FileInfo file || (file.Attributes & (FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
            {
                state.Skipped++;
                continue;
            }
            var name = file.Name;
            var suffix = Suffix(name);
            if (suffix == Notification) { state.Notifications += file.Length; state.NotificationCount++; }
            else if (suffix is Original or Repair) state.Entries.Add(name, (file.Length, file.LastWriteTimeUtc));
            else { state.Unmanaged += file.Length; state.UnmanagedCount++; continue; }
            state.Stored += file.Length;
        }
        if (state.Complete)
        {
            foreach (var key in recency.Keys)
                if (!state.Entries.ContainsKey(key + Original) && !state.Entries.ContainsKey(key + Repair))
                {
                    recency.TryRemove(key, out _);
                    touched.TryRemove(key, out _);
                }
            foreach (var (name, entry) in state.Entries) recency.TryAdd(name[..64], entry.Modified);
        }
        return state;
    }

    private DateTime Used(string name, DateTime modified) =>
        recency.TryGetValue(name[..64], out var recent) && recent > modified ? recent : modified;

    private ThumbnailRetentionReview Plan(Inventory state, long budget, long reserve, CancellationToken token)
    {
        var candidates = new List<Candidate>();
        long approved = 0, reviewed = 0;
        var skipped = state.Skipped;
        var expired = DateTime.UtcNow - MaximumAge;
        var complete = state.Complete;
        if (complete)
        {
            foreach (var (name, entry) in state.Entries.OrderBy(pair => Used(pair.Key, pair.Value.Modified))
                         .ThenBy(pair => pair.Key, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                var pressure = state.Stored + reserve - approved > budget ||
                    reserve > 0 && state.Count - candidates.Count >= MaximumEntries;
                if (!pressure && Used(name, entry.Modified) > expired) break;
                lock (pinSync)
                    if (pins.ContainsKey(name[..64])) { skipped++; continue; }
                if (entry.Bytes <= HeaderBytes || entry.Bytes > HeaderBytes + ThumbnailCacheService.MaximumImageBytes)
                { skipped++; continue; }
                if (candidates.Count >= MaximumCandidates || reviewed + entry.Bytes > MaximumReviewBytes)
                { complete = false; break; }
                try
                {
                    reviewed += entry.Bytes;
                    using var input = Open(name, delete: false);
                    ReadOwned(input, state.Identity, name, ThumbnailCacheService.MaximumImageBytes, out var candidate);
                    var used = Used(name, candidate.Modified);
                    if (candidate.Bytes != entry.Bytes || !pressure && used > expired) { skipped++; continue; }
                    candidates.Add(candidate with { Used = used });
                    approved += candidate.Bytes;
                }
                catch (Exception error) when (IsCacheError(error)) { skipped++; }
            }
        }
        return new(this, state.Identity, new(budget, state.Stored, state.Notifications, state.Unmanaged, approved,
            0, skipped, complete, default, candidates.Count, OldestCandidateUtc: candidates.FirstOrDefault()?.Used,
            StoredCount: state.StoredCount, NotificationCount: state.NotificationCount, UnmanagedCount: state.UnmanagedCount),
            candidates.AsReadOnly());
    }

    private ThumbnailRetentionStats Apply(Inventory state, ThumbnailRetentionReview review, CancellationToken token,
        long reserve = 0)
    {
        var stats = review.Stats;
        if (!state.Complete || !review.Take(this, state.Identity) || stats.BudgetBytes != Budget)
            return stats with { Complete = false };
        var skipped = stats.SkippedCount;
        var removedCount = 0;
        long removed = 0;
        foreach (var expected in review.Candidates)
        {
            if (token.IsCancellationRequested || Budget != stats.BudgetBytes)
            { stats = stats with { Complete = false }; break; }
            if (state.Stored + reserve <= stats.BudgetBytes && (reserve == 0 || state.Count < MaximumEntries) &&
                expected.Used > DateTime.UtcNow - MaximumAge) break;
            try
            {
                using (var input = Open(expected.Name, delete: true))
                {
                    ReadOwned(input, state.Identity, expected.Name, ThumbnailCacheService.MaximumImageBytes, out var actual);
                    if ((actual with { Used = Used(actual.Name, actual.Modified) }) != expected ||
                        !ToolCleanupFile.HasSingleLink(input.SafeFileHandle)) { skipped++; continue; }
                    if (token.IsCancellationRequested) { stats = stats with { Complete = false }; break; }
                    lock (pinSync)
                    {
                        if (pins.ContainsKey(actual.Name[..64]) || Used(actual.Name, actual.Modified) != expected.Used)
                        { skipped++; continue; }
                        ToolCleanupFile.MarkForDeletion(input.SafeFileHandle);
                    }
                }
                state.Entries.Remove(expected.Name);
                state.Stored -= expected.Bytes;
                state.Count--;
                removed += expected.Bytes;
                removedCount++;
                var key = expected.Name[..64];
                if (!state.Entries.ContainsKey(key + Original) && !state.Entries.ContainsKey(key + Repair))
                {
                    recency.TryRemove(key, out _);
                    touched.TryRemove(key, out _);
                }
            }
            catch (Exception error) when (IsCacheError(error)) { skipped++; }
        }
        return stats with { StoredBytes = state.Stored, NotificationBytes = state.Notifications,
            StoredCount = state.StoredCount, NotificationCount = state.NotificationCount, UnmanagedCount = state.UnmanagedCount,
            UnmanagedBytes = state.Unmanaged, ReclaimedBytes = removed, ReclaimedCount = removedCount, SkippedCount = skipped };
    }

    internal Task<ThumbnailRetentionReview> InspectAsync(CancellationToken token) => Task.Run(() =>
    {
        var started = Stopwatch.GetTimestamp();
        lock (sync)
        {
            try
            {
                using var pin = Hold(create: false);
                index = Scan(FolderIdentity(), token);
                var review = Plan(index, Budget, 0, token);
                return new ThumbnailRetentionReview(this, index.Identity,
                    review.Stats with { Elapsed = Stopwatch.GetElapsedTime(started) }, review.Candidates);
            }
            catch (Exception error) when (IsCacheError(error))
            {
                return new ThumbnailRetentionReview(this, null, new(Budget, 0, 0, 0, 0, 0, 1, false,
                    Stopwatch.GetElapsedTime(started)), []);
            }
        }
    }, token);

    internal Task<ThumbnailRetentionStats> ApplyAsync(ThumbnailRetentionReview review, CancellationToken token) => Task.Run(() =>
    {
        var started = Stopwatch.GetTimestamp();
        lock (sync)
        {
            try
            {
                using var pin = Hold(create: false);
                index = Scan(FolderIdentity(), token);
                return Apply(index, review, token) with { Elapsed = Stopwatch.GetElapsedTime(started) };
            }
            catch (Exception error) when (IsCacheError(error))
            { return review.Stats with { Complete = false, Elapsed = Stopwatch.GetElapsedTime(started) }; }
        }
    }, token);

    private IDisposable Hold(bool create)
    {
        if (!OrganizerPathSafety.Comparer.Equals(Folder, Path.Combine(paths.RootDirectory, "thumbnails")))
            throw new InvalidDataException();
        return OrganizerPathSafety.HoldDirectory(Folder, create, "Thumbnail.Unsafe");
    }

    private PublicationFileIdentity FolderIdentity()
    {
        using var handle = ToolCleanupFile.Open(Folder, directory: true, deleteAccess: false);
        return Identity(handle);
    }

    private static PublicationFileIdentity Identity(SafeFileHandle handle) =>
        PublicationFileIdentity.Read(handle) ?? throw new InvalidDataException();

    private static string Suffix(string name) =>
        name.Length > 64 && name.AsSpan(0, 64).IndexOfAnyExcept("0123456789ABCDEF") < 0 ? name[64..] : "";

    internal static bool IsNotification(string name) => Suffix(name) == Notification;

    private FileStream Open(string name, bool delete)
    {
        var suffix = Suffix(name);
        if (suffix is not (Original or Repair) && (delete || suffix is not (Notification or ".img")))
            throw new InvalidDataException();
        var handle = ToolCleanupFile.Open(Path.Combine(Folder, name), directory: false, delete,
            delete ? FileShare.None : FileShare.Read);
        try
        {
            if (!ToolCleanupFile.HasSingleLink(handle)) throw new InvalidDataException();
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    private static bool IsCacheError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException;
}
