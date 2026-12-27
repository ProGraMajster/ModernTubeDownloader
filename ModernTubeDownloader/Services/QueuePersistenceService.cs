using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public interface IQueuePersistence
{
    bool LoadFailed => false;
    Task<IReadOnlyList<DownloadQueueItem>> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken cancellationToken = default);
    Task<string> ReadRawMetadataAsync(DownloadQueueItem item, CancellationToken token = default) =>
        Task.FromResult(item.RawMetadataJson);
}

public sealed class QueuePersistenceService(AppPaths paths, IAppLogger logger, IQueueStorageProbe? storageProbe = null) : IQueuePersistence
{
    private const int StoreVersion = 1;
    // Earlier readers must refuse a document whose receipts they cannot preserve.
    // The existing array and v1 formats stay in use until a durable remote admission.
    private const int AdmissionStoreVersion = 2;
    private static readonly JsonSerializerOptions ReadOptions = CreateReadOptions();
    private static readonly AtomicJsonFile.PathGateRegistry Gates = new();
    private readonly QueueMetadataStore metadata = new(paths.QueueFile);
    private bool? versioned;
    // Guarded by the same per-path gate as the store. A load, a failed write or a
    // migration invalidates permission to compare a subsequent routine checkpoint.
    private bool plainCheckpointCommitted;
    private volatile QueueAdmissions admissions = QueueAdmissions.Empty;
    internal QueueAdmissions Admissions => admissions;
    public bool LoadFailed { get; private set; }
    internal long SavedLength => new FileInfo(paths.QueueFile).Length;
    internal string LegacyBackup => paths.QueueFile + ".legacy";
    internal bool HasPublicationJournal(DownloadQueueItem item) => File.Exists(DownloadArtifactPublisher.JournalPath(paths, item));

    private sealed record QueueDocument([property: JsonRequired] int StoreVersion, [property: JsonRequired] QueueRow[] Items)
    {
        public QueueAdmissions? Admissions
        {
            get;
            init => field = value ?? throw new JsonException("Missing queue admission ledger.");
        }
    }
    private sealed record QueueRow([property: JsonRequired] DownloadQueueItem? Item, QueueMetadataReference? Metadata = null);

    public Task<string> ReadRawMetadataAsync(DownloadQueueItem item, CancellationToken token = default) =>
        metadata.ReadAsync(item.MetadataContent, token);

    private static JsonSerializerOptions CreateReadOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(LiveSession))
            {
                // Legacy LIVE rows derive a missing identity from their durable
                // workspace. Generating one here would defeat migration retries.
                info.OnDeserializing = instance => ((LiveSession)instance).SessionId = Guid.Empty;
                return;
            }
            if (info.Type != typeof(DownloadQueueItem)) return;
            // New jobs generate identities in their constructor, but loading a saved
            // row must never invent one. Keep this requirement local to persistence.
            info.Properties.Single(property => property.Name.Equals("id", StringComparison.OrdinalIgnoreCase)).IsRequired = true;
            // The initial queue format predates JobSessionId. Its stable queue Id
            // provides the legacy workspace identity, rather than a fresh random id.
            info.OnDeserializing = instance => ((DownloadQueueItem)instance).JobSessionId = Guid.Empty;
        });
        return new(JsonDefaults.Options) { TypeInfoResolver = resolver, AllowDuplicateProperties = false };
    }

    public async Task<IReadOnlyList<DownloadQueueItem>> LoadAsync(CancellationToken cancellationToken = default)
    {
        using var operation = await Gates.AcquireAsync(paths.QueueFile, cancellationToken).ConfigureAwait(false);
        plainCheckpointCommitted = false;
        try
        {
            // File.Exists also returns false for access failures. Open the file so
            // an unreadable profile can never be mistaken for a new empty queue.
            QueueStoreTrace.Observer?.Invoke(new("OpenAttempt"));
            await using var stream = QueueMetadataStore.OpenRead(paths.QueueFile);
            QueueStoreTrace.Observer?.Invoke(new("Opened", Bytes: stream.Length));
            var loaded = await ReadRowsAsync(stream, cancellationToken).ConfigureAwait(false);
            QueueStoreTrace.Observer?.Invoke(new("Deserialized", loaded.Count, stream.Length));
            var identities = new HashSet<Guid>(loaded.Count);
            var workspaces = new HashSet<Guid>(loaded.Count);
            Dictionary<Guid, (bool PerInput, HashSet<int> Sequences)>? orderedGroups = null;
            var result = new DownloadQueueItem[loaded.Count];
            for (var index = 0; index < loaded.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = loaded[index] ?? throw new JsonException("The saved queue contains a null row.");
                if (item.Id == Guid.Empty || !identities.Add(item.Id))
                    throw new JsonException("The saved queue contains an empty or duplicate task identity.");
                if (!Enum.IsDefined(item.Status))
                    throw new JsonException("The saved queue contains an unknown task status.");
                if (item.ScheduledStart is { IsValid: false })
                    throw new JsonException("The saved queue contains an invalid VOD schedule.");
                if (item.SelectionSequence is not null || item.SelectionInputIndex is not null ||
                    item.SelectionBreakPerInput is not null || item.SelectionNumber is not null)
                {
                    if (item.SelectionScopeId is not { } group || group == Guid.Empty || item.LiveSession is not null ||
                        item.SelectionSequence is not > 0 || item.SelectionInputIndex is not (0 or 1) ||
                        item.SelectionNumber is not > 0 || item.SelectionBreakPerInput is not { } perInput)
                        throw new JsonException("The saved queue contains an invalid ordered input group.");
                    orderedGroups ??= [];
                    if (!orderedGroups.TryGetValue(group, out var savedGroup))
                    {
                        savedGroup = (perInput, []);
                        orderedGroups.Add(group, savedGroup);
                    }
                    if (savedGroup.PerInput != perInput || !savedGroup.Sequences.Add(item.SelectionSequence.Value))
                        throw new JsonException("The saved queue contains conflicting ordered input positions.");
                }
                var workspace = item.JobSessionId == Guid.Empty ? item.Id : item.JobSessionId;
                if (!workspaces.Add(workspace))
                    throw new JsonException("The saved queue contains duplicate workspace identities.");
                result[index] = Normalize(item);
            }
            return result;
        }
        catch (FileNotFoundException) when (admissions == QueueAdmissions.Empty) { versioned = false; return []; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LoadFailed = true;
            throw;
        }
        catch (Exception ex)
        {
            LoadFailed = true;
            logger.Error("Could not read the saved download queue.", ex);
            return [];
        }
    }

    private async Task<IReadOnlyList<DownloadQueueItem?>> ReadRowsAsync(FileStream stream, CancellationToken token)
    {
        versioned = await IsVersionedAsync(stream, token).ConfigureAwait(false);
        if (versioned == false)
        {
            if (admissions != QueueAdmissions.Empty) throw new JsonException("Missing queue admission ledger.");
            return await JsonSerializer.DeserializeAsync<List<DownloadQueueItem?>>(stream, ReadOptions, token).ConfigureAwait(false)
                ?? throw new JsonException("The saved queue is null.");
        }

        var document = await JsonSerializer.DeserializeAsync<QueueDocument>(stream, ReadOptions, token).ConfigureAwait(false);
        if (document is not { Items: not null } ||
            document.StoreVersion != (document.Admissions is null ? StoreVersion : AdmissionStoreVersion) ||
            (document.Admissions is null && admissions != QueueAdmissions.Empty))
            throw new JsonException("The queue store version is unsupported.");
        document.Admissions?.Validate();
        var rows = new DownloadQueueItem?[document.Items.Length];
        for (var index = 0; index < rows.Length; index++)
        {
            var row = document.Items[index];
            var item = row?.Item ?? throw new JsonException("The saved queue contains a null row.");
            if (row!.Metadata is { } reference)
            {
                if (item.MetadataContent is not null || item.LiveSession is not null)
                    throw new JsonException("The saved queue row has conflicting metadata representations.");
                item.MetadataContent = metadata.Attach(reference);
            }
            rows[index] = item;
        }
        admissions = document.Admissions ?? QueueAdmissions.Empty;
        return rows;
    }

    private static async Task<bool> IsVersionedAsync(FileStream stream, CancellationToken token)
    {
        var prefix = new byte[4096];
        var firstBlock = true;
        int count;
        while ((count = await stream.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, token).ConfigureAwait(false)) > 0)
        {
            var index = firstBlock && prefix.AsSpan(0, count).StartsWith("\uFEFF"u8) ? 3 : 0;
            firstBlock = false;
            for (; index < count; index++)
            {
                if (prefix[index] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') continue;
                stream.Position = 0;
                return prefix[index] switch
                {
                    (byte)'[' => false,
                    (byte)'{' => true,
                    _ => throw new JsonException("The queue store root is invalid.")
                };
            }
        }
        throw new JsonException("The queue store is empty.");
    }

    private static DownloadQueueItem Normalize(DownloadQueueItem item)
    {
        if (item.JobSessionId == Guid.Empty)
            item.JobSessionId = item.Id;
        if (item.LiveSession is { } live)
        {
            if (live.SessionId == Guid.Empty) live.SessionId = item.JobSessionId;
            if (!Enum.IsDefined(live.StartPolicy)) live.StartPolicy = LiveStartPolicy.FromNow;
            live.PartIndex = Math.Max(1, live.PartIndex);
            live.Parts ??= [];
            if (live.RecordedDuration < TimeSpan.Zero) live.RecordedDuration = TimeSpan.Zero;
            // An older saved session may contain signed HLS/DASH URLs from raw
            // extractor JSON. The session never needs them for reconnect.
            item.RawMetadataJson = string.Empty;
        }
        item.SourceUrl ??= string.Empty;
        item.VideoId ??= string.Empty;
        item.Title ??= string.Empty;
        item.Channel ??= string.Empty;
        item.QualityPresetId = QualityPreset.Find(item.QualityPresetId ?? "best").Id;
        item.RequestedRange ??= MediaTimeRange.Full;
        item.SubtitleOptions ??= new();
        item.SubtitleOptions.Languages ??= [];
        item.SponsorBlockOptions ??= new();
        item.SponsorBlockOptions.Categories ??= ["sponsor"];
        if (!Enum.IsDefined(item.PreferredVideoContainer))
            item.PreferredVideoContainer = PreferredVideoContainer.Auto;
        item.TemporaryFiles ??= [];
        item.StatusMessage ??= string.Empty;
        item.StatusMessageKey = string.IsNullOrWhiteSpace(item.StatusMessageKey)
            ? item.Status switch
            {
                DownloadStatus.Queued => "Queue.Detail.Queued",
                DownloadStatus.Waiting => "Queue.Detail.Preparing",
                DownloadStatus.DownloadingVideo => "Queue.Detail.DownloadingVideo",
                DownloadStatus.DownloadingAudio => "Queue.Detail.DownloadingAudio",
                DownloadStatus.Merging => "Queue.Detail.Merging",
                DownloadStatus.Finalizing => "Queue.Detail.Finalizing",
                DownloadStatus.Completed when item.HasPostProcessingWarnings => "Queue.Detail.CompletedWarnings",
                DownloadStatus.Completed => "Queue.Detail.Completed",
                DownloadStatus.Failed => "Queue.Detail.Failed",
                DownloadStatus.Cancelled => "Queue.Detail.Cancelled",
                DownloadStatus.WaitingForLive => "Queue.Detail.WaitingForLive",
                DownloadStatus.RecordingLive => "Queue.Detail.RecordingLive",
                DownloadStatus.ReconnectingLive => "Queue.Detail.ReconnectingLive",
                DownloadStatus.Partial => "Queue.Detail.Partial",
                DownloadStatus.Interrupted => "Queue.Detail.Interrupted",
                _ => null
            }
            : item.StatusMessageKey;
        return item;
    }

    public Task SaveAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(items, null, null, cancellationToken);

    // The target may already own a .legacy snapshot and Remote admission receipts.
    // Keep its native format and ledger without importing either from another PC.
    internal async Task StageProfileRestoreAsync(AppPaths staging, IReadOnlyList<DownloadQueueItem> items, CancellationToken token)
    {
        await LoadAsync(token).ConfigureAwait(false);
        if (LoadFailed || Path.Exists(staging.QueueFile) || items.Any(item => item.MetadataContent is not null))
            throw new InvalidDataException("ProfileBackup.Invalid");
        if (versioned != true && !Path.Exists(LegacyBackup))
        {
            await new QueuePersistenceService(staging, logger).SaveAsync(items, token).ConfigureAwait(false);
            return;
        }
        var rows = items.Select(item => new QueueRow(item)).ToArray();
        var document = admissions == QueueAdmissions.Empty ? new QueueDocument(StoreVersion, rows) :
            new QueueDocument(AdmissionStoreVersion, rows) { Admissions = admissions };
        await WriteDocumentAsync(staging.QueueFile, ".queue-tmp", overwrite: false,
            (stream, cancellation) => JsonSerializer.SerializeAsync(stream, document, JsonDefaults.Options, cancellation), token)
            .ConfigureAwait(false);
    }

    internal Task SaveAdmissionAsync(IReadOnlyList<DownloadQueueItem> items, QueueAdmissions proposal,
        Action beforeCommit, CancellationToken token) => SaveCoreAsync(items, proposal, beforeCommit, token);

    internal Task<bool> SaveIfDifferentAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken token) =>
        SaveCoreAsync(items, null, null, token, comparePlainCheckpoint: true);

    private async Task<bool> SaveCoreAsync(IReadOnlyList<DownloadQueueItem> items, QueueAdmissions? proposal,
        Action? beforeCommit, CancellationToken cancellationToken, bool comparePlainCheckpoint = false)
    {
        using var operation = await Gates.AcquireAsync(paths.QueueFile, cancellationToken).ConfigureAwait(false);
        var mayCompare = comparePlainCheckpoint && plainCheckpointCommitted;
        plainCheckpointCommitted = false;
        if (LoadFailed) throw new IOException("Queue could not be loaded; preserve the original file and restart after recovery.");
        var next = proposal ?? admissions;
        if (versioned is null)
        {
            try
            {
                await using var original = QueueMetadataStore.OpenRead(paths.QueueFile);
                if (await IsVersionedAsync(original, cancellationToken).ConfigureAwait(false))
                    throw new IOException("Load the existing versioned queue before replacing it.");
                versioned = false;
            }
            catch (FileNotFoundException) { versioned = false; }
        }
        var payloads = items.Select(GetFilePayload).ToArray();
        // A verified backup may remain after a cut before commitment. Finish that
        // format transition even if the remaining rows no longer need blobs.
        if (versioned == false && next == QueueAdmissions.Empty &&
            payloads.All(content => content is null) && !Path.Exists(LegacyBackup))
        {
            // The queue exposes mutable rows. A revision, timestamp or matching length
            // cannot prove equality. Keep the legacy writer and its replacement gate.
            var write = !mayCompare || !await MatchesSavedQueueAsync(items, cancellationToken).ConfigureAwait(false);
            if (write) await AtomicJsonFile.WriteAsync(paths.QueueFile, items, cancellationToken).ConfigureAwait(false);
            plainCheckpointCommitted = true;
            return write;
        }

        var root = Path.GetDirectoryName(Path.GetFullPath(paths.QueueFile))!;
        using var directory = OrganizerPathSafety.HoldDirectory(root, create: true, "Queue.UnsafeStore");
        if (versioned == false)
            await BackupLegacyAsync(items, payloads, root, cancellationToken).ConfigureAwait(false);
        var rows = new QueueRow[items.Count];
        for (var index = 0; index < rows.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (payloads[index] is not { } payload)
                rows[index] = new(items[index]);
            else
                rows[index] = new(items[index].WithoutMetadata(), await metadata.PersistAsync(payload, cancellationToken).ConfigureAwait(false));
        }

        var document = next == QueueAdmissions.Empty
            ? new QueueDocument(StoreVersion, rows)
            : new QueueDocument(AdmissionStoreVersion, rows) { Admissions = next };
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.MetadataReady);
        await WriteDocumentAsync(paths.QueueFile, ".queue-tmp", overwrite: true,
            (stream, token) => JsonSerializer.SerializeAsync(stream, document, JsonDefaults.Options, token),
            cancellationToken, beforeCommit).ConfigureAwait(false);
        versioned = true;
        admissions = next;
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.MetadataCommitted);
        metadata.Sweep(rows.Select(row => row.Metadata), DateTime.UtcNow);
        return true;
    }

    private async Task<bool> MatchesSavedQueueAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken token)
    {
        FileStream input;
        try { input = QueueMetadataStore.OpenRead(paths.QueueFile); }
        catch (FileNotFoundException) { return false; }
        await using (input)
        {
            using var comparison = new QueueByteComparison(input);
            await JsonSerializer.SerializeAsync(comparison, items, JsonDefaults.Options, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return comparison.Equal && input.Position == input.Length;
        }
    }

    // Compare streaming JSON to a handle which excludes both edits and replacement.
    // The second serialization is needed only for a changed explicit snapshot.
    private sealed class QueueByteComparison(FileStream input) : Stream
    {
        private readonly byte[] buffer = new byte[32768];
        public bool Equal { get; private set; } = true;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken token = default)
        {
            while (Equal && !data.IsEmpty)
            {
                var count = Math.Min(buffer.Length, data.Length);
                var read = await input.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                Equal = read != 0 && data.Span[..read].SequenceEqual(buffer.AsSpan(0, read));
                data = data[read..];
            }
        }

        public override Task WriteAsync(byte[] data, int offset, int count, CancellationToken token) =>
            WriteAsync(data.AsMemory(offset, count), token).AsTask();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] data, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] data, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static QueueMetadataContent? GetFilePayload(DownloadQueueItem item)
    {
        var payload = item.MetadataContent;
        var location = payload?.Current;
        return item.LiveSession is null && (location?.Reference is not null || QueueMetadataStore.NeedsFile(location?.Text))
            ? payload : null;
    }

    private async Task BackupLegacyAsync(IReadOnlyList<DownloadQueueItem> items, QueueMetadataContent?[] payloads, string root,
        CancellationToken token)
    {
        FileStream? original = null;
        try { original = QueueMetadataStore.OpenRead(paths.QueueFile); }
        catch (FileNotFoundException) { }
        await using var source = original;
        var pendingBytes = payloads.Sum(content => (long)(content?.Current.Text?.Length ?? 0) * 3);
        // Bound the old copy, new blobs and replacement queue. An existing complete
        // backup after a crash can be reused without allocating another copy.
        var hasBackup = Path.Exists(LegacyBackup);
        var estimated = pendingBytes + (source?.Length ?? 0) * (hasBackup ? 1 : 2) +
            items.Count * 32_768L;
        new QueueStorageSafety(storageProbe).Preflight(root, estimated);
        if (source is null) return;
        if (await IsVersionedAsync(source, token).ConfigureAwait(false))
            throw new IOException("The queue format changed during migration.");
        if (hasBackup)
        {
            await using var backup = QueueMetadataStore.OpenRead(LegacyBackup);
            await VerifyCopyAsync(source, backup, token).ConfigureAwait(false);
            return;
        }
        await WriteDocumentAsync(LegacyBackup, ".legacy-tmp", overwrite: false, async (backup, cancellation) =>
        {
            await source.CopyToAsync(backup, cancellation).ConfigureAwait(false);
            await backup.FlushAsync(cancellation).ConfigureAwait(false);
            await VerifyCopyAsync(source, backup, cancellation).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
    }

    private static async Task VerifyCopyAsync(FileStream source, FileStream backup, CancellationToken token)
    {
        source.Position = backup.Position = 0;
        var expected = await SHA256.HashDataAsync(source, token).ConfigureAwait(false);
        var actual = await SHA256.HashDataAsync(backup, token).ConfigureAwait(false);
        if (source.Length != backup.Length || !expected.AsSpan().SequenceEqual(actual))
            throw new IOException("The queue migration backup does not match the legacy queue.");
    }

    private static async Task WriteDocumentAsync(string destination, string extension, bool overwrite,
        Func<FileStream, CancellationToken, Task> write, CancellationToken token, Action? beforeCommit = null)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            QueueMetadataStore.TemporaryPrefix + Guid.NewGuid().ToString("N") + extension);
        var owned = false;
        try
        {
            await using (var stream = QueueMetadataStore.NewFile(temporary, FileAccess.ReadWrite))
            {
                owned = true;
                await write(stream, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
                StoreWriteTrace.Observer?.Invoke(extension, stream.Length);
            }
            beforeCommit?.Invoke();
            File.Move(temporary, destination, overwrite);
            owned = false;
        }
        finally { if (owned) QueueMetadataStore.TryDelete(temporary); }
    }
}
