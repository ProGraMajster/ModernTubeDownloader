using System.Diagnostics;
using ModernTubeDownloader.Core.YtDlp;
using System.Collections.Immutable;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed class HistoryService(AppPaths paths, IAppLogger logger)
{
    internal AppPaths Profile => paths;
    private static readonly JsonSerializerOptions ReadOptions = new(JsonDefaults.Options) { AllowDuplicateProperties = false };
    private readonly object sync = new();
    private readonly SemaphoreSlim saveGate = new(1, 1);
    // A committed list is immutable inside the service. Writers publish a new list only after durable save.
    private List<DownloadHistoryEntry> entries = [];
    private IReadOnlyList<DownloadHistoryEntry>? ordered;
    private ImmutableDictionary<string, HistoryDuplicatePaths>? duplicatePaths;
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

    private void Publish(List<DownloadHistoryEntry> committed, DownloadHistoryEntry? appended = null)
    {
        lock (sync)
        {
            entries = committed;
            ordered = null;
            if (appended is null) duplicatePaths = null;
            else if (duplicatePaths is { } current && HistoryRelinkIntent.Eligible(appended) &&
                HistoryDuplicateGuidance.Identity(appended.SourceUrl) is { } key)
            {
                var previous = current.GetValueOrDefault(key);
                var paths = new[] { appended.FinalPath }.Concat(previous?.Paths ?? [])
                    .Distinct(OrganizerPathSafety.Comparer).ToArray();
                duplicatePaths = current.SetItem(key, new(
                    paths.Take(HistoryDuplicateGuidance.PathsPerSource).ToArray(),
                    previous?.More == true || paths.Length > HistoryDuplicateGuidance.PathsPerSource));
            }
        }
    }

    internal IReadOnlyDictionary<string, HistoryDuplicatePaths> ReadDuplicatePaths(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<DownloadHistoryEntry> captured;
        lock (sync)
        {
            if (duplicatePaths is not null) return duplicatePaths;
            captured = entries;
        }
        var lookup = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var index = captured.Count - 1; index >= 0; index--)
        {
            token.ThrowIfCancellationRequested();
            var row = captured[index];
            if (!HistoryRelinkIntent.Eligible(row) || HistoryDuplicateGuidance.Identity(row.SourceUrl) is not { } key) continue;
            if (!lookup.TryGetValue(key, out var matches)) lookup.Add(key, matches = []);
            if (matches.Count <= HistoryDuplicateGuidance.PathsPerSource && !matches.Contains(row.FinalPath, OrganizerPathSafety.Comparer))
                matches.Add(row.FinalPath);
        }
        var bounded = lookup.ToImmutableDictionary(pair => pair.Key, pair => new HistoryDuplicatePaths(
            pair.Value.Take(HistoryDuplicateGuidance.PathsPerSource).ToArray(),
            pair.Value.Count > HistoryDuplicateGuidance.PathsPerSource), StringComparer.Ordinal);
        lock (sync) return ReferenceEquals(entries, captured) ? duplicatePaths ??= bounded : bounded;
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
            Publish(next, prior is null ? updated : null);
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
                ? entry with { FinalPath = path, Artifacts = DownloadArtifactPublisher.Relocate(entry.Artifacts, lookup) } : entry).ToList();
            await WriteHistoryAsync(next, cancellationToken).ConfigureAwait(false);
            hasObservedFile = true;
            Publish(next);
        }
        finally { saveGate.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal async Task RefreshJsonAsync(Guid id, DateTimeOffset completed, DownloadArtifact[] prior, DownloadArtifact[] updated)
    {
        await saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            EnsureWritable();
            List<DownloadHistoryEntry> next;
            lock (sync)
            {
                next = [.. entries];
                var index = next.FindIndex(row => row.QueueItemId == id && row.LivePartIndex is null);
                if (index < 0 || next[index].CompletedAt != completed || next[index].Artifacts is not { } current)
                    throw new InvalidDataException("Refresh.Changed");
                if (current.SequenceEqual(updated)) return;
                if (!current.SequenceEqual(prior)) throw new InvalidDataException("Refresh.Changed");
                next[index] = next[index] with { Artifacts = [.. updated] };
            }
            await WriteHistoryAsync(next, CancellationToken.None).ConfigureAwait(false);
            Publish(next);
        }
        finally { saveGate.Release(); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal async Task CommitRelinkAsync(HistoryRelinkIntent intent, bool recovery,
        Func<Func<Task>, Task> transaction, CancellationToken token)
    {
        await saveGate.WaitAsync(token).ConfigureAwait(false);
        var changed = false;
        try
        {
            EnsureWritable();
            List<DownloadHistoryEntry>? next = null;
            lock (sync)
            {
                var match = entries.FindIndex(row => row.QueueItemId == intent.Id && row.LivePartIndex is null);
                if (match < 0 || !HistoryRelinkIntent.Eligible(entries[match]) || HistoryRelinkIntent.Key(entries[match]) != intent.RecordKey ||
                    entries.Where((_, index) => index != match).Any(row => OrganizerPathSafety.Comparer.Equals(row.FinalPath, intent.Target) ||
                        OrganizerPathSafety.Comparer.Equals(row.FinalPath, intent.Original))) throw new IOException("Organizer.Error.Changed");
                var current = entries[match];
                if (OrganizerPathSafety.Comparer.Equals(current.FinalPath, intent.Original))
                {
                    if (intent.PreserveVerification && !string.Equals(current.FileSha256, intent.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Organizer.Error.Changed");
                    next = [.. entries];
                    next[match] = current with { FinalPath = intent.Target, FileSha256 = intent.Sha256,
                        Verification = intent.PreserveVerification ? current.Verification : null };
                }
                else if (!recovery || !OrganizerPathSafety.Comparer.Equals(current.FinalPath, intent.Target) ||
                    !string.Equals(current.FileSha256, intent.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Organizer.Error.Changed");
            }
            await transaction(async () =>
            {
                if (next is null) return;
                await WriteHistoryAsync(next, token).ConfigureAwait(false);
                hasObservedFile = true;
                Publish(next);
                changed = true;
            }).ConfigureAwait(false);
        }
        finally
        {
            saveGate.Release();
            if (changed) Changed?.Invoke(this, EventArgs.Empty);
        }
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
