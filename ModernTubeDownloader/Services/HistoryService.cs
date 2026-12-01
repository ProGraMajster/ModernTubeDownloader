using System.Diagnostics;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class HistoryService(AppPaths paths, IAppLogger logger)
{
    private static readonly JsonSerializerOptions ReadOptions = new(JsonDefaults.Options) { AllowDuplicateProperties = false };
    private readonly object sync = new();
    private readonly SemaphoreSlim saveGate = new(1, 1);
    // A committed list is immutable inside the service. Writers publish a new list only after durable save.
    private List<DownloadHistoryEntry> entries = [];
    private IReadOnlyList<DownloadHistoryEntry>? ordered;
    private bool hasObservedFile;

    public event EventHandler? Changed;
    internal event Action<DownloadHistoryEntry>? Recorded;
    public bool LoadFailed { get; private set; }
    internal int Count { get { lock (sync) return entries.Count; } }

    public IReadOnlyList<DownloadHistoryEntry> Snapshot() =>
        OrderedForRead().Select(entry => entry.PersistenceCopy()).ToArray();

    // Internal projection consumers read the records without changing their extension data.
    // A stale sort remains a valid snapshot but cannot replace the current cached order.
    internal IReadOnlyList<DownloadHistoryEntry> OrderedForRead(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        List<DownloadHistoryEntry> captured;
        lock (sync)
        {
            if (ordered is not null) return ordered;
            captured = entries;
        }
        using var timing = PerformanceDiagnostics.Measure("history.snapshot.sort");
        var snapshot = Array.AsReadOnly(captured.OrderByDescending(entry => entry.CompletedAt).ToArray());
        token.ThrowIfCancellationRequested();
        lock (sync)
            return ReferenceEquals(captured, entries) ? ordered ??= snapshot : snapshot;
    }

    private void Publish(List<DownloadHistoryEntry> committed)
    {
        lock (sync)
        {
            entries = committed;
            ordered = null;
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // A failed read must stay blocked for this runtime even if a later
            // caller retries after the damaged file was removed or replaced.
            if (LoadFailed) return;
            await using var stream = new FileStream(paths.HistoryFile, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            hasObservedFile = true;
            List<DownloadHistoryEntry> loaded;
            using (PerformanceDiagnostics.Measure("history.deserialize"))
                loaded = await JsonSerializer.DeserializeAsync<List<DownloadHistoryEntry>>(
                    stream, ReadOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new JsonException("The saved history is null, not a history collection.");
            using var validation = PerformanceDiagnostics.Measure("history.validate");
            var identities = new HashSet<(Guid QueueItemId, int? LivePartIndex)>(loaded.Count);
            for (var index = 0; index < loaded.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = loaded[index] ?? throw new JsonException("The saved history contains a null row.");
                if (entry.QueueItemId == Guid.Empty || !identities.Add((entry.QueueItemId, entry.LivePartIndex)))
                    throw new JsonException("The saved history contains an empty or duplicate canonical identity.");
                loaded[index] = Normalize(entry);
            }
            Publish(loaded);
        }
        catch (FileNotFoundException) when (!hasObservedFile) { /* A new profile has no history yet. */ }
        catch (DirectoryNotFoundException) when (!hasObservedFile) { /* A new profile directory may not exist yet. */ }
        catch (Exception ex)
        {
            LoadFailed = true;
            logger.Error("Could not read download history.", ex);
        }
        finally { saveGate.Release(); }
    }

    private static DownloadHistoryEntry Normalize(DownloadHistoryEntry entry)
    {
        var duration = entry.DurationSeconds is > 0 and var seconds && double.IsFinite(seconds) ? seconds : (double?)null;
        var size = entry.FileSizeBytes is >= 0 ? entry.FileSizeBytes : null;
        if (entry.Title is not null && entry.SourceUrl is not null && entry.VideoId is not null && entry.Channel is not null &&
            entry.Quality is not null && entry.FinalPath is not null && entry.Status is not null &&
            duration == entry.DurationSeconds && size == entry.FileSizeBytes) return entry;
        return entry with
        {
            Title = entry.Title ?? string.Empty,
            SourceUrl = entry.SourceUrl ?? string.Empty,
            VideoId = entry.VideoId ?? string.Empty,
            Channel = entry.Channel ?? string.Empty,
            Quality = entry.Quality ?? string.Empty,
            FinalPath = entry.FinalPath ?? string.Empty,
            Status = entry.Status ?? string.Empty,
            DurationSeconds = duration,
            FileSizeBytes = size
        };
    }

    public async Task AddAsync(DownloadHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureWritable();
            List<DownloadHistoryEntry> next;
            DownloadHistoryEntry? prior;
            lock (sync)
            {
                prior = entries.Find(existing => existing.QueueItemId == entry.QueueItemId && existing.LivePartIndex == entry.LivePartIndex);
                next = entries.Where(existing => existing.QueueItemId != entry.QueueItemId || existing.LivePartIndex != entry.LivePartIndex).ToList();
            }
            var updated = Normalize(entry);
            if (prior is not null)
            {
                // Finalization reconstructs known facts for the same canonical row.
                // Retain compatible extension evidence rather than dropping it on retry.
                updated = updated with { AdditionalData = PreserveFields(prior.AdditionalData, updated.AdditionalData) };
                if ((prior.RequestedRange ?? MediaTimeRange.Full) == (updated.RequestedRange ?? MediaTimeRange.Full) &&
                    prior.RequestedRange?.AdditionalData is not null)
                    updated = updated with { RequestedRange = (updated.RequestedRange ?? MediaTimeRange.Full) with
                    { AdditionalData = PreserveFields(prior.RequestedRange.AdditionalData, updated.RequestedRange?.AdditionalData) } };
            }
            next.Add(updated.PersistenceCopy());
            await WriteHistoryAsync(next, cancellationToken).ConfigureAwait(false);
            hasObservedFile = true;
            Publish(next);
        }
        finally { saveGate.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
        Recorded?.Invoke(entry.PersistenceCopy());
    }

    internal DownloadHistoryEntry? Find(Guid queueItemId, int? livePartIndex = null)
    {
        lock (sync) return entries.Find(entry => entry.QueueItemId == queueItemId && entry.LivePartIndex == livePartIndex)?.PersistenceCopy();
    }

    internal async Task<bool> UpdateVerificationAsync(DownloadHistoryEntry expected, MediaVerification result, CancellationToken token)
    {
        await saveGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            EnsureWritable();
            List<DownloadHistoryEntry> next;
            lock (sync)
            {
                var index = entries.FindIndex(row => row.QueueItemId == expected.QueueItemId && row.LivePartIndex == expected.LivePartIndex);
                if (index < 0 || !MediaVerificationService.IsSameFile(entries[index], expected)) return false;
                next = [.. entries];
                next[index] = next[index] with { Verification = result };
            }
            await WriteHistoryAsync(next, token).ConfigureAwait(false);
            hasObservedFile = true;
            Publish(next);
        }
        finally { saveGate.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Durably replaces only file references. Replaying an organizer journal is idempotent.</summary>
    public async Task RelocatePathsAsync(IReadOnlyDictionary<string, string> replacements, CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureWritable();
            var lookup = new Dictionary<string, string>(replacements, StringComparer.OrdinalIgnoreCase);
            List<DownloadHistoryEntry> next;
            lock (sync) next = entries.Select(entry => lookup.TryGetValue(entry.FinalPath, out var path)
                ? entry with { FinalPath = path } : entry).ToList();
            await WriteHistoryAsync(next, cancellationToken).ConfigureAwait(false);
            hasObservedFile = true;
            Publish(next);
        }
        finally { saveGate.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureWritable();
            await WriteHistoryAsync(OrderedForRead(cancellationToken), cancellationToken).ConfigureAwait(false);
            hasObservedFile = true;
        }
        finally
        {
            saveGate.Release();
        }
    }

    private async Task WriteHistoryAsync(IReadOnlyList<DownloadHistoryEntry> snapshot, CancellationToken token)
    {
        var measured = logger.IsEnabled(DiagnosticLevel.Debug);
        var started = measured ? Stopwatch.GetTimestamp() : 0;
        await AtomicJsonFile.WriteAsync(paths.HistoryFile, snapshot, token).ConfigureAwait(false);
        if (measured) logger.Event(new(DiagnosticModule.History, DiagnosticStage.Save, DiagnosticOutcome.Completed,
            DiagnosticLevel.Debug, DurationMs: (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            Counts: new(Items: snapshot.Count)));
    }

    private void EnsureWritable()
    {
        if (LoadFailed) throw new IOException("History could not be loaded; preserve the original file and restart after recovery.");
    }

    private static Dictionary<string, JsonElement>? PreserveFields(Dictionary<string, JsonElement>? previous, Dictionary<string, JsonElement>? supplied)
    {
        var result = JsonExtensionFields.Copy(previous);
        if (supplied is null) return result;
        result ??= new(StringComparer.Ordinal);
        foreach (var (key, value) in supplied) result[key] = value.Clone();
        return result;
    }
}
