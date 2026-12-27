using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Batch;

public sealed partial class BatchSessionStore
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private const string JournalName = "updates.jsonl";

    private IEnumerable<Guid> SessionIds()
    {
        if (!CheckDirectory(root))
        {
            if (!Directory.Exists(Path.GetPathRoot(Path.GetFullPath(root))))
                throw new DriveNotFoundException();
            yield break;
        }
        foreach (var directory in Directory.EnumerateDirectories(root))
            if (Guid.TryParseExact(Path.GetFileName(directory), "N", out var id))
                yield return id;
    }

    private static bool CheckDirectory(string path) => CheckPath(path, directory: true);
    private static bool CheckFile(string path) => CheckPath(path, directory: false);

    private static bool CheckPath(string path, bool directory)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return false; }
        if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw InvalidSession((int)BatchRecoveryReason.UnsafePath);
        if (attributes.HasFlag(FileAttributes.Directory) != directory)
        {
            if (!directory) throw new UnauthorizedAccessException();
            throw InvalidSession((int)BatchRecoveryReason.UnsafePath);
        }
        return true;
    }

    private static FileStream OpenRead(string path)
    {
        CheckFile(path);
        return new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private async Task<BatchImportSession?> ReadHeaderAsync(Guid id, CancellationToken token)
    {
        CheckDirectory(root);
        CheckDirectory(Folder(id));
        var path = Path.Combine(Folder(id), "session.json");
        if (!CheckFile(path)) return null;
        BatchImportSession? header;
        try
        {
            using var document = await AtomicJsonFile.ReadAsync<JsonDocument>(path, token).ConfigureAwait(false);
            if (document?.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            var manifest = document.RootElement;
            var schema = manifest.EnumerateObject().FirstOrDefault(property => property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase));
            if (schema.Value.ValueKind == JsonValueKind.Undefined) throw new JsonException();
            var version = schema.Value.Deserialize<int>(Lines);
            if (version != 1)
            {
                var error = InvalidSession((int)BatchRecoveryReason.SchemaVersion);
                error.Data["BatchSchemaVersion"] = version;
                throw error;
            }
            header = manifest.Deserialize<BatchImportSession>(Lines) ?? throw new JsonException();
            // The candidate format preceded stable operation IDs and workflow phases.
            header.LegacyAdmissionIds = !manifest.EnumerateObject().Any(property =>
                property.Name.Equals("workflowPhase", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException) { throw InvalidSession((int)BatchRecoveryReason.ManifestJson); }

        if (header.Id != id) throw InvalidSession((int)BatchRecoveryReason.SessionId);
        if (!Enum.IsDefined(header.WorkflowPhase)) throw InvalidSession((int)BatchRecoveryReason.WorkflowPhase);
        if (header.ImportedCount is < 0 or > BatchImportParser.MaximumEntries)
            throw InvalidSession((int)BatchRecoveryReason.RowCount);
        return header;
    }

    private async Task<bool> ReadCommittedRowsAsync(BatchImportSession session, CancellationToken token)
    {
        var folder = Folder(session.Id);
        await ReadRowsAsync(session, Path.Combine(folder, "entries.jsonl"), journal: false, optional: false, token).ConfigureAwait(false);
        if (session.Entries.Count != session.ImportedCount) throw InvalidSession((int)BatchRecoveryReason.RowCount);
        var missingSeparator = await ReadRowsAsync(session, Path.Combine(folder, JournalName), journal: true, optional: true, token).ConfigureAwait(false);
        if (session.WorkflowPhase == BatchWorkflowPhase.Completed &&
            session.Entries.Any(row => !row.Removed && row.Status is not (BatchEntryStatus.Completed or BatchEntryStatus.Duplicate or BatchEntryStatus.Skipped)))
            throw InvalidSession((int)BatchRecoveryReason.MissingUpdates);
        return missingSeparator;
    }

    private static async Task<bool> ReadRowsAsync(BatchImportSession session, string path, bool journal, bool optional, CancellationToken token)
    {
        FileStream stream;
        try { stream = OpenRead(path); }
        catch (FileNotFoundException)
        {
            if (optional) return false;
            throw InvalidSession((int)BatchRecoveryReason.MissingEntries);
        }
        await using (stream.ConfigureAwait(false))
        {
            var terminated = EndsWithNewline(stream);
            stream.Position = 0;
            using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
            while (true)
            {
                BatchImportEntry row;
                try
                {
                    if (await reader.ReadLineAsync(token).ConfigureAwait(false) is not { } line) break;
                    row = ParseRow(line);
                }
                catch (JsonException)
                {
                    if (!journal) throw InvalidSession((int)BatchRecoveryReason.BaseRecord);
                    if (!terminated)
                    {
                        try
                        {
                            if (await reader.ReadLineAsync(token).ConfigureAwait(false) is null)
                                throw InvalidSession((int)BatchRecoveryReason.TornJournal);
                        }
                        catch (DecoderFallbackException) { /* Invalid UTF-8 cannot prove a clean journal prefix. */ }
                    }
                    throw InvalidSession((int)BatchRecoveryReason.JournalRecord);
                }
                catch (DecoderFallbackException)
                { throw InvalidSession((int)(journal ? BatchRecoveryReason.JournalRecord : BatchRecoveryReason.BaseRecord)); }

                if (session.ById.TryGetValue(row.Id, out var previous))
                {
                    if (!journal) throw InvalidSession((int)BatchRecoveryReason.DuplicateRow);
                    if (row.Ordinal != previous.Ordinal || row.Url != previous.Url || row.Identity != previous.Identity || row.Source != previous.Source)
                        throw InvalidSession((int)BatchRecoveryReason.RowIdentity);
                    if (row.Revision < previous.Revision ||
                        row.Revision == previous.Revision && !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(row, Lines), JsonSerializer.SerializeToElement(previous, Lines)))
                        throw InvalidSession((int)BatchRecoveryReason.RowRevision);
                    if (row.Revision == previous.Revision) continue;
                    session.Entries[row.Ordinal - 1] = row;
                    session.ById[row.Id] = row;
                }
                else
                {
                    if (journal || row.Ordinal != session.Entries.Count + 1)
                        throw InvalidSession((int)BatchRecoveryReason.RowIdentity);
                    if (session.Entries.Count >= BatchImportParser.MaximumEntries)
                        throw InvalidSession((int)BatchRecoveryReason.RowCount);
                    session.Entries.Add(row);
                    session.ById.Add(row.Id, row);
                }
            }
            return journal && !terminated;
        }
    }

    private static BatchImportEntry ParseRow(string line)
    {
        var row = JsonSerializer.Deserialize<BatchImportEntry>(line, Lines);
        if (row is null || row.Id == Guid.Empty || row.Url is null || row.Url.Length > 4096 ||
            row.Identity is null || row.Source is null || row.Title is null || row.Quality is null || row.Range is null ||
            !Enum.IsDefined(row.Status) || !Enum.IsDefined(row.Container) || !Enum.IsDefined(row.Range.Mode) ||
            row.QueueItemId == Guid.Empty)
            throw new JsonException();
        if (row.Revision < 0) throw InvalidSession((int)BatchRecoveryReason.RowRevision);
        return row;
    }

    private static bool EndsWithNewline(FileStream stream)
    {
        if (stream.Length == 0) return true;
        stream.Position = stream.Length - 1;
        return stream.ReadByte() == '\n';
    }

    internal static bool IsStorageError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    internal static BatchRecoveryReason ErrorReason(Exception error) =>
        error.Data["BatchDiagnosticCode"] is int code ? (BatchRecoveryReason)code : error switch
        {
            UnauthorizedAccessException => BatchRecoveryReason.AccessDenied,
            DriveNotFoundException or DirectoryNotFoundException => BatchRecoveryReason.VolumeUnavailable,
            IOException when error.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) => BatchRecoveryReason.StorageFull,
            IOException when error.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) => BatchRecoveryReason.FileLocked,
            JsonException => BatchRecoveryReason.ManifestJson,
            _ => BatchRecoveryReason.StorageIo
        };

    private static BatchRecoveryState ErrorState(BatchRecoveryReason reason, int verified) => reason switch
    {
        BatchRecoveryReason.SchemaVersion => BatchRecoveryState.UnsupportedSchema,
        BatchRecoveryReason.AccessDenied => BatchRecoveryState.AccessDenied,
        BatchRecoveryReason.VolumeUnavailable or BatchRecoveryReason.StorageIo or BatchRecoveryReason.FileLocked or BatchRecoveryReason.StorageFull
            => BatchRecoveryState.StorageUnavailable,
        BatchRecoveryReason.UnsafePath => BatchRecoveryState.ManualRecoveryRequired,
        _ => verified > 0 ? BatchRecoveryState.PartiallyRecoverable : BatchRecoveryState.Corrupted
    };

    public async Task<IReadOnlyList<BatchRecoveryResult>> ScanAsync(IProgress<BatchRecoveryProgress>? progress, CancellationToken token)
    {
        Guid[] ids;
        try { ids = SessionIds().ToArray(); }
        catch (Exception error) when (IsStorageError(error))
        {
            var reason = ErrorReason(error);
            return [new(null, ErrorState(reason, 0), reason, BatchRecoveryActions.None)];
        }
        var results = new List<BatchRecoveryResult>(ids.Length);
        progress?.Report(new(0, ids.Length));
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            var result = await InspectAsync(id, token).ConfigureAwait(false);
            results.Add(result);
            progress?.Report(new(results.Count, ids.Length, result));
        }
        return results;
    }

    public async Task<BatchRecoveryResult> InspectAsync(Guid id, CancellationToken token = default)
    {
        using var import = await Creating.AcquireAsync(Folder(id), token).ConfigureAwait(false);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { return (await InspectCoreAsync(id, token).ConfigureAwait(false)).Result; }
        finally { gate.Release(); }
    }

    private async Task<(BatchRecoveryResult Result, BatchImportSession? Data)> InspectCoreAsync(Guid id, CancellationToken token)
    {
        BatchImportSession? header = null;
        BatchImportSession? rows = null;
        bool location = false;
        var manifestReason = BatchRecoveryReason.MissingManifest;
        try
        {
            CheckDirectory(root);
            location = CheckDirectory(Folder(id));
            try { header = await ReadHeaderAsync(id, token).ConfigureAwait(false); }
            catch (InvalidDataException error) when (ErrorReason(error) == BatchRecoveryReason.ManifestJson)
            { manifestReason = BatchRecoveryReason.ManifestJson; }

            if (header is null)
            {
                var folder = Folder(id);
                var terminal = manifestReason == BatchRecoveryReason.MissingManifest &&
                    await IsTerminalImportAsync(folder, id, token).ConfigureAwait(false);
                var source = Path.Combine(folder, "entries.jsonl");
                if (!CheckFile(source)) source = Path.Combine(folder, "entries.tmp");
                rows = new BatchImportSession { Id = id };
                try { await ReadRowsAsync(rows, source, journal: false, optional: true, token).ConfigureAwait(false); }
                catch (InvalidDataException) when (terminal) { /* The marker already establishes no queue admission. */ }
                return Result(terminal ? BatchRecoveryState.Interrupted : ErrorState(manifestReason, rows.Entries.Count),
                    terminal ? BatchRecoveryReason.TerminalImport : manifestReason);
            }

            rows = header;
            var missingSeparator = await ReadCommittedRowsAsync(header, token).ConfigureAwait(false);
            var active = header.WorkflowPhase;
            if (missingSeparator) return Result(BatchRecoveryState.Recoverable, BatchRecoveryReason.MissingJournalSeparator,
                BatchRecoveryActions.Repair);
            var pending = header.Entries.Count(row => row.AdmissionPending ||
                (header.LegacyAdmissionIds || active == BatchWorkflowPhase.Queueing) && row.Status == BatchEntryStatus.Ready && row.QueueItemId is null);
            if (pending > 0) return Result(active == BatchWorkflowPhase.Attention ? BatchRecoveryState.ManualRecoveryRequired : BatchRecoveryState.ReconciliationRequired,
                BatchRecoveryReason.UncertainAdmission,
                BatchRecoveryActions.Continue, pending);
            if (active is BatchWorkflowPhase.Analyzing or BatchWorkflowPhase.Queueing or BatchWorkflowPhase.Paused or BatchWorkflowPhase.Cancelled ||
                header.Entries.Any(row => row.Status is BatchEntryStatus.Analyzing or BatchEntryStatus.Validating))
                return Result(BatchRecoveryState.Interrupted, BatchRecoveryReason.InterruptedWork, BatchRecoveryActions.Continue);
            if (active != BatchWorkflowPhase.Completed && header.Entries.Any(row => row.QueueItemId is not null))
                return Result(BatchRecoveryState.ReconciliationRequired, BatchRecoveryReason.QueueLinks, BatchRecoveryActions.Continue);
            return Result(BatchRecoveryState.Healthy, BatchRecoveryReason.None, BatchRecoveryActions.Continue);
        }
        catch (Exception error) when (IsStorageError(error))
        {
            var reason = ErrorReason(error);
            return Result(ErrorState(reason, rows?.Entries.Count ?? 0), reason, version: error.Data["BatchSchemaVersion"] as int?);
        }

        (BatchRecoveryResult, BatchImportSession?) Result(BatchRecoveryState state, BatchRecoveryReason reason,
            BatchRecoveryActions actions = BatchRecoveryActions.None, int? review = null, int? version = null)
        {
            var verified = rows?.Entries.Count ?? 0;
            var export = state == BatchRecoveryState.PartiallyRecoverable || state == BatchRecoveryState.Interrupted &&
                reason == BatchRecoveryReason.TerminalImport;
            var exportable = export && verified > 0 ? verified : 0;
            if (exportable > 0) actions |= BatchRecoveryActions.Export;
            if (location && reason != BatchRecoveryReason.UnsafePath) actions |= BatchRecoveryActions.OpenLocation;
            return (new(id, state, reason, actions, verified, exportable,
                review ?? (header is null ? null : actions.HasFlag(BatchRecoveryActions.Continue) ? 0 : header.ImportedCount),
                version ?? header?.SchemaVersion, header?.WorkflowPhase, Path.GetFileName(header?.FileName)), rows);
        }
    }

    internal string RecoveryLocation(Guid id)
    {
        CheckDirectory(root);
        var folder = Path.GetFullPath(Folder(id));
        if (!CheckDirectory(folder)) throw new DirectoryNotFoundException();
        return folder;
    }

    internal async Task<BatchRecoveryResult> RepairAsync(Guid id, Action<DiagnosticStage> report, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(RecoveryLocation(id), JournalName);
            report(DiagnosticStage.Plan);
            byte[] original;
            string backup;
            using (var source = OpenRead(path))
            {
                var (plan, _) = await InspectCoreAsync(id, token).ConfigureAwait(false);
                if (!plan.Actions.HasFlag(BatchRecoveryActions.Repair)) return plan;
                original = await SHA256.HashDataAsync(source, token).ConfigureAwait(false);
                backup = path + ".backup-" + Convert.ToHexString(original);
                report(DiagnosticStage.Backup);
                if (!CheckFile(backup))
                    await PublishCopyAsync(source, backup, appendNewline: false, overwrite: false, original, token).ConfigureAwait(false);
                report(DiagnosticStage.VerifyBackup);
                await VerifyHashAsync(backup, original, token).ConfigureAwait(false);
            }
            using var verified = OpenRead(backup);
            report(DiagnosticStage.Replace);
            await PublishCopyAsync(verified, path, appendNewline: true, overwrite: true, original, token).ConfigureAwait(false);
            report(DiagnosticStage.VerifyInstallation);
            var (result, _) = await InspectCoreAsync(id, CancellationToken.None).ConfigureAwait(false);
            if (!result.Actions.HasFlag(BatchRecoveryActions.Continue) || result.Reason == BatchRecoveryReason.MissingJournalSeparator)
                throw InvalidSession((int)BatchRecoveryReason.JournalRecord);
            return result;
        }
        finally { gate.Release(); }
    }

    private static async Task PublishCopyAsync(FileStream source, string target, bool appendNewline, bool overwrite, byte[] expected, CancellationToken token)
    {
        var temporary = target + ".repair-" + Guid.NewGuid().ToString("N");
        using var expectedOutput = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                source.Position = 0;
                var buffer = new byte[81920];
                while (await source.ReadAsync(buffer, token).ConfigureAwait(false) is var count && count > 0)
                {
                    expectedOutput.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                }
                if (!expectedOutput.GetCurrentHash().AsSpan().SequenceEqual(expected)) throw new IOException();
                if (appendNewline)
                {
                    byte[] newline = [10];
                    expectedOutput.AppendData(newline);
                    await output.WriteAsync(newline, token).ConfigureAwait(false);
                }
                await output.FlushAsync(token).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }
            var digest = expectedOutput.GetHashAndReset();
            await VerifyHashAsync(temporary, digest, token).ConfigureAwait(false);
            if (overwrite) await VerifyHashAsync(target, expected, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite);
            await VerifyHashAsync(target, digest, CancellationToken.None).ConfigureAwait(false);
        }
        finally { RemoveTemporary(temporary); }
    }

    private static async Task VerifyHashAsync(string file, byte[] expected, CancellationToken token)
    {
        await using var source = OpenRead(file);
        var digest = await SHA256.HashDataAsync(source, token).ConfigureAwait(false);
        if (!digest.AsSpan().SequenceEqual(expected)) throw new IOException();
    }

    internal async Task<BatchRecoveryResult> ExportRecoveryAsync(Guid id, string target, CancellationToken token)
    {
        target = Path.GetFullPath(target);
        var dataRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (target.StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
            throw InvalidSession((int)BatchRecoveryReason.UnsafePath);
        BatchRecoveryResult result;
        BatchImportSession? data;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { (result, data) = await InspectCoreAsync(id, token).ConfigureAwait(false); }
        finally { gate.Release(); }
        if (!result.Actions.HasFlag(BatchRecoveryActions.Export) || data is null) return result;

        // Create a new file only. In particular, never replace a profile file chosen in the picker.
        var temporary = target + ".export-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var writer = new StreamWriter(new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true), StrictUtf8))
                foreach (var row in data.Entries)
                    await writer.WriteLineAsync(JsonSerializer.Serialize(row, Lines).AsMemory(), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target);
        }
        finally { RemoveTemporary(temporary); }
        return result;
    }

    private static void RemoveTemporary(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (IsStorageError(error)) { }
    }
}
