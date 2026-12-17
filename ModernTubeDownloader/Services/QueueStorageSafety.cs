using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

public interface IQueueStorageProbe
{
    Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token);
    long? AvailableBytes(string directory);
    string VolumeKey(string directory) => Path.GetPathRoot(directory) ?? directory;
}

/// <summary>Small, operation-bound probes. Never fills a disk or polls continuously.</summary>
public sealed class QueueStorageProbe : IQueueStorageProbe
{
    public async Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token)
    {
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".mtd-write-probe-" + Guid.NewGuid().ToString("N"));
            await using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.WriteThrough);
            await stream.WriteAsync(new byte[] { 0 }, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }
    }

    public long? AvailableBytes(string directory)
    {
        try { return WindowsStorageVolume.Find(directory) is { } volume
            ? WindowsStorageVolume.Available(volume.Mount) : new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public string VolumeKey(string directory) =>
        WindowsStorageVolume.Find(directory)?.Id ?? Path.GetPathRoot(directory) ?? directory;
}

internal sealed record StorageAllocation(string Directory, long Bytes);
internal sealed record VolumeSpace(string Directory, long Required, long Others, long? Free)
{
    internal bool Insufficient => Free is { } free && free < (decimal)Required + Others;
}

public sealed record QueueStorageState(StorageFailureKind Kind, bool PersistenceDegraded, long FailureVersion,
    string? Directory = null)
{
    public bool IsBlocked => Kind != StorageFailureKind.None || PersistenceDegraded;
    public string MessageKey => Kind switch
    {
        StorageFailureKind.DiskFull => "Storage.DiskFull",
        StorageFailureKind.InsufficientSpace => "Storage.LowSpace",
        StorageFailureKind.DirectoryUnavailable => "Storage.DirectoryUnavailable",
        _ => "Storage.PersistenceDegraded"
    };
}

/// <summary>One process-local safety latch shared by VOD admission, persistence and media phases.</summary>
/// <remarks>Does not cancel running processes, own downloads, delete partials or automatically resume.</remarks>
public sealed class QueueStorageSafety(IQueueStorageProbe? probe = null, Func<IEnumerable<string>>? directories = null)
{
    private readonly object sync = new();
    private readonly IQueueStorageProbe probe = probe ?? new QueueStorageProbe();
    private readonly Dictionary<Reservation, (string Volume, long Bytes)[]> commitments = [];
    internal const long FreeSpaceReserve = 64 * 1024 * 1024;
    private QueueStorageState state = new(StorageFailureKind.None, false, 0);
    public event EventHandler? Changed;
    public QueueStorageState State { get { lock (sync) return state; } }

    public bool Report(Exception error, bool persistence = false, string? directory = null)
    {
        var kind = StorageFailureClassifier.Classify(error);
        if (!persistence && kind == StorageFailureKind.None) return false;
        bool changed;
        lock (sync)
        {
            var next = state with
            {
                Kind = state.Kind == StorageFailureKind.DiskFull ? state.Kind : kind == StorageFailureKind.None ? state.Kind : kind,
                PersistenceDegraded = state.PersistenceDegraded || persistence,
                FailureVersion = state.FailureVersion + 1,
                Directory = directory ?? state.Directory
            };
            changed = next.Kind != state.Kind || next.PersistenceDegraded != state.PersistenceDegraded;
            state = next;
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    public void ThrowIfBlocked()
    {
        if (State.IsBlocked) throw new StoragePausedException();
    }

    public Task CheckWritableAsync(CancellationToken token) => probe.CheckWritableAsync(directories?.Invoke() ?? [], token);

    public void Preflight(string directory, long? estimatedAllocation)
    {
        ThrowIfBlocked();
        // Unknown sizes and unavailable volume information are advisory only.
        // Runtime ENOSPC/HRESULT detection remains authoritative.
        if (estimatedAllocation is > 0 && Space([new(directory, estimatedAllocation.Value)]).FirstOrDefault() is { Insufficient: true } shortage)
        {
            if (shortage.Free >= shortage.Required) throw new StorageCommitmentException();
            var error = new StorageSpaceException();
            Report(error, directory: shortage.Directory);
            throw error;
        }
    }

    internal IReadOnlyList<VolumeSpace> Space(IReadOnlyList<StorageAllocation> allocations)
    {
        lock (sync) return Measure(allocations, null);
    }

    internal bool SameVolume(string first, string second) =>
        StringComparer.OrdinalIgnoreCase.Equals(probe.VolumeKey(first), probe.VolumeKey(second));

    private VolumeSpace[] Measure(IReadOnlyList<StorageAllocation> allocations, Reservation? requester) =>
        allocations.GroupBy(allocation => probe.VolumeKey(allocation.Directory), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var directory = group.First().Directory;
                var others = commitments.Where(item => item.Key != requester).SelectMany(item => item.Value)
                    .Where(item => StringComparer.OrdinalIgnoreCase.Equals(item.Volume, group.Key)).Select(item => item.Bytes);
                var required = Sum(group.Select(item => item.Bytes).Append(FreeSpaceReserve));
                return new VolumeSpace(directory, required, Sum(others), probe.AvailableBytes(directory));
            }).ToArray();

    private static long Sum(IEnumerable<long> sizes) => (long)Math.Min(long.MaxValue, sizes.Sum(size => (decimal)size));

    internal Reservation OpenReservation() => new(this);

    internal sealed class Reservation(QueueStorageSafety owner) : IDisposable
    {
        internal void Refresh(params StorageAllocation[] allocations)
        {
            owner.ThrowIfBlocked();
            VolumeSpace? shortage;
            lock (owner.sync)
            {
                var space = owner.Measure(allocations, this);
                shortage = space.FirstOrDefault(volume => volume.Insufficient);
                if (shortage is null)
                    owner.commitments[this] = allocations.GroupBy(item => owner.probe.VolumeKey(item.Directory), StringComparer.OrdinalIgnoreCase)
                        .Select(group => (group.Key, Sum(group.Select(item => item.Bytes)))).ToArray();
            }
            if (shortage is null) return;
            if (shortage.Free >= shortage.Required) throw new StorageCommitmentException();
            var error = new StorageSpaceException();
            owner.Report(error, directory: shortage.Directory);
            throw error;
        }

        public void Dispose()
        {
            lock (owner.sync) owner.commitments.Remove(this);
        }
    }

    internal bool Recover(long failureVersion)
    {
        lock (sync)
        {
            // An active operation failing during the probe/checkpoint must not be
            // erased by a concurrent Resume completion.
            if (state.FailureVersion != failureVersion) return false;
            state = new(StorageFailureKind.None, false, failureVersion);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
