using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Batch;

/// <summary>Immutable import, append-only lightweight row journal, and separate metadata. Never stores source-file paths.</summary>
public sealed partial class BatchSessionStore(string root)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    // The folder exists before the commit marker. Coordinate readers across
    // store instances, without holding the registry while scanning other imports.
    private static readonly AtomicJsonFile.PathGateRegistry Creating = new();
    private static readonly JsonSerializerOptions Lines = new(JsonDefaults.Options) { WriteIndented = false };
    private string Folder(Guid id) => Path.Combine(root, id.ToString("N"));
    public async Task CreateAsync(BatchImportSession session, IAsyncEnumerable<BatchImportEntry> entries, CancellationToken token)
    {
        var folder = Folder(session.Id);
        using var import = await Creating.AcquireAsync(folder, CancellationToken.None).ConfigureAwait(false);
        CheckDirectory(root);
        CheckDirectory(folder);
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, "entries.tmp");
        try
        {
        await using (var writer = new StreamWriter(new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true), new UTF8Encoding(false)))
        {
            await foreach (var entry in entries.WithCancellation(token))
            {
                await writer.WriteLineAsync(JsonSerializer.Serialize(entry, Lines).AsMemory(), token);
                session.Entries.Add(entry); session.ById.Add(entry.Id, entry); session.ImportedCount++;
            }
            await writer.FlushAsync(token);
        }
        File.Move(temporary, Path.Combine(folder, "entries.jsonl"));
        await SaveSessionAsync(session, token); // Commit marker: incomplete imports are not discoverable.
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or BatchJsonFormatException || error is OperationCanceledException && token.IsCancellationRequested)
        {
            // No session is published to the caller and no queue handoff is possible
            // inside Create. Retain partial rows, but distinguish an explicit stop
            // from an unknown crash folder that still requires fail-closed recovery.
            await AtomicJsonFile.WriteAsync(Path.Combine(folder, "import-terminal.json"),
                new ImportTerminal(1, session.Id, error is OperationCanceledException ? "Cancelled" : "Rejected", false, DateTimeOffset.UtcNow),
                CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }
    private sealed record ImportTerminal(int SchemaVersion, Guid SessionId, string Outcome,
        [property: System.Text.Json.Serialization.JsonRequired] bool QueueAdmission, DateTimeOffset RecordedAt);

    private static async Task<bool> IsTerminalImportAsync(string directory, Guid id, CancellationToken token)
    {
        FileStream stream;
        try { stream = OpenRead(Path.Combine(directory, "import-terminal.json")); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        await using (stream)
        {
            if (stream.Length is <= 0 or > 4096) return false;
            var marker = await JsonSerializer.DeserializeAsync<ImportTerminal>(stream, JsonDefaults.Options, token).ConfigureAwait(false);
            return marker is { SchemaVersion: 1, QueueAdmission: false, Outcome: "Cancelled" or "Rejected" } &&
                marker.SessionId == id && marker.RecordedAt != default;
        }
    }
    public async Task SaveSessionAsync(BatchImportSession session, CancellationToken token = default)
    {
        await session.MetadataWriteGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(Folder(session.Id), "session.json");
            CheckDirectory(Folder(session.Id));
            CheckFile(path);
            CheckFile(path + ".tmp");
            await AtomicJsonFile.WriteAsync(path, session.MetadataSnapshot(), token).ConfigureAwait(false);
        }
        finally { session.MetadataWriteGate.Release(); }
    }
    internal static InvalidDataException InvalidSession(int code)
    {
        var error = new InvalidDataException("Batch.Error.Session");
        error.Data["BatchDiagnosticCode"] = code;
        return error;
    }

    internal async IAsyncEnumerable<BatchImportSession> UnfinishedSessionsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token, Action<Exception>? onUnreadable = null,
        Action<Guid>? onMissing = null)
    {
        foreach (var id in SessionIds())
        {
            token.ThrowIfCancellationRequested();
            BatchImportSession? value;
            try
            {
                using var import = await Creating.AcquireAsync(Folder(id), token).ConfigureAwait(false);
                value = await ReadHeaderAsync(id, token).ConfigureAwait(false);
                if (value is null && await IsTerminalImportAsync(Folder(id), id, token).ConfigureAwait(false)) continue;
                if (value is null && onMissing is not null) { onMissing(id); continue; }
                if (value is null) throw InvalidSession((int)BatchRecoveryReason.MissingManifest);
            }
            catch (Exception error) when (onUnreadable is not null && IsStorageError(error))
            { onUnreadable(error); continue; }
            if (value.WorkflowPhase != BatchWorkflowPhase.Completed && value.ImportedCount > 0) yield return value;
        }
    }

    public async Task<bool> HasUnfinishedSessionsAsync(CancellationToken token = default)
    {
        try
        {
            foreach (var id in SessionIds())
            {
                var result = await InspectAsync(id, token).ConfigureAwait(false);
                if (result.Reason != BatchRecoveryReason.TerminalImport &&
                    (!result.Actions.HasFlag(BatchRecoveryActions.Continue) ||
                        result.VerifiedRows > 0 && (result.Phase != BatchWorkflowPhase.Completed || result.State != BatchRecoveryState.Healthy)))
                    return true;
            }
            return false;
        }
        catch (Exception error) when (IsStorageError(error)) { return true; }
    }

    public async Task<IReadOnlyList<BatchImportSession>> FindImportsAsync(string? fingerprint, string? destination, CancellationToken token)
    {
        var result = new List<BatchImportSession>();
        foreach (var value in await ReadHeadersAsync(token).ConfigureAwait(false))
        {
            if (fingerprint is not null && value.SourceFingerprint == fingerprint || destination is not null &&
                string.Equals(value.OutputDirectory, destination, StringComparison.OrdinalIgnoreCase)) result.Add(value);
        }
        return result;
    }

    private async Task<List<BatchImportSession>> ReadHeadersAsync(CancellationToken token)
    {
        var result = new List<BatchImportSession>();
        foreach (var id in SessionIds())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (await ReadHeaderAsync(id, token).ConfigureAwait(false) is { } header) result.Add(header);
            }
            catch (Exception error) when (IsStorageError(error)) { /* A damaged header cannot hide its neighbors. */ }
        }
        return result;
    }

    public async Task SaveEntryAsync(BatchImportSession session, BatchImportEntry entry, CancellationToken token = default)
        => await SaveEntriesAsync(session, [entry], token).ConfigureAwait(false);

    public async Task SaveEntriesAsync(BatchImportSession session, IEnumerable<BatchImportEntry> entries, CancellationToken token = default, bool durable = false)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(Folder(session.Id), "updates.jsonl");
            CheckDirectory(Folder(session.Id));
            try
            {
                CheckFile(path);
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
                if (stream.Length > 0)
                {
                    stream.Position = LastLineStart(stream);
                    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                    _ = ParseRow(await reader.ReadLineAsync(token).ConfigureAwait(false) ?? "");
                    if (!EndsWithNewline(stream)) throw InvalidSession((int)BatchRecoveryReason.MissingJournalSeparator);
                }
            }
            catch (FileNotFoundException) { }
            await using var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 8192, true), new UTF8Encoding(false));
            foreach (var entry in entries)
                await writer.WriteLineAsync(JsonSerializer.Serialize(entry, Lines).AsMemory(), token).ConfigureAwait(false);
            await writer.FlushAsync(token).ConfigureAwait(false);
            if (durable) ((FileStream)writer.BaseStream).Flush(flushToDisk: true);
        }
        finally { gate.Release(); }
    }
    public async Task<IReadOnlyList<BatchImportSession>> RecentAsync(CancellationToken token = default)
        => (await ReadHeadersAsync(token).ConfigureAwait(false)).OrderByDescending(value => value.CreatedAt).Take(30).ToArray();

    public async Task<BatchImportSession> LoadAsync(Guid id, CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var session = await ReadHeaderAsync(id, token).ConfigureAwait(false) ?? throw InvalidSession((int)BatchRecoveryReason.MissingManifest);
            if (await ReadCommittedRowsAsync(session, token).ConfigureAwait(false))
                throw InvalidSession((int)BatchRecoveryReason.MissingJournalSeparator);
            session.Paused = true;
            if (session.LegacyAdmissionIds || session.WorkflowPhase == BatchWorkflowPhase.Queueing)
                foreach (var row in session.Entries.Where(row => row.Status == BatchEntryStatus.Ready && row.QueueItemId is null))
                    row.AdmissionPending = true;
            if (session.WorkflowPhase is BatchWorkflowPhase.Analyzing or BatchWorkflowPhase.Queueing)
                session.WorkflowPhase = BatchWorkflowPhase.Paused;
            foreach (var entry in session.Entries)
                if (entry.Status is BatchEntryStatus.Analyzing or BatchEntryStatus.Validating) entry.Status = BatchEntryStatus.Pending;
            return session;
        }
        finally { gate.Release(); }
    }

    private static long LastLineStart(FileStream stream)
    {
        var end = stream.Length;
        if (end == 0) return 0;
        stream.Position = end - 1;
        if (stream.ReadByte() == '\n') end--;
        Span<byte> buffer = stackalloc byte[4096];
        while (end > 0)
        {
            var start = Math.Max(0, end - buffer.Length); var length = (int)(end - start);
            stream.Position = start; stream.ReadExactly(buffer[..length]);
            for (var index = length - 1; index >= 0; index--)
                if (buffer[index] == '\n') return start + index + 1;
            end = start;
        }
        return 0;
    }
    public Task SaveMetadataAsync(Guid session, Guid entry, VideoMetadata metadata, CancellationToken token)
        => AtomicJsonFile.WriteRawJsonAsync(Path.Combine(Folder(session), entry.ToString("N") + ".json"),
            string.IsNullOrWhiteSpace(metadata.RawJson) ? JsonSerializer.Serialize(metadata, JsonDefaults.Options) : metadata.RawJson, token);
    public async Task<VideoMetadata?> MetadataAsync(Guid session, Guid entry, CancellationToken token = default)
    {
        var path = Path.Combine(Folder(session), entry.ToString("N") + ".json");
        if (!File.Exists(path)) return null;
        var json = await File.ReadAllTextAsync(path, token);
        var value = JsonSerializer.Deserialize<VideoMetadata>(json, JsonDefaults.Options);
        if (value is not null) value.RawJson = json;
        return value;
    }
}
