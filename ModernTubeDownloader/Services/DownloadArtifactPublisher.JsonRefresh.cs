using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class DownloadArtifactPublisher
{
    internal static Task<AtomicJsonFile.PathGateRegistry.Lease> LockReferencesAsync(AppPaths profile, CancellationToken token) =>
        gates.AcquireAsync(profile.RootDirectory, token);

    private static string SourceBinding(DownloadQueueItem item) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { item.Id, item.JobSessionId, item.VideoId, item.SourceUrl,
            item.YtDlpOptionSnapshot, item.LocalJsonSource }, JsonDefaults.Options)));

    private static byte[] Receipt(Journal journal) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(journal with { Proof = null }, JsonDefaults.Options));

    private static Journal Seal(Journal journal) => journal with
    {
        Proof = Convert.ToBase64String(ProtectedData.Protect(Receipt(journal), null, DataProtectionScope.CurrentUser))
    };

    private static InvalidDataException Reject(string key = "Refresh.Changed") => new(key);

    private static void CheckSeal(Journal journal)
    {
        if (journal.Proof is not { Length: > 0 and < 4096 }) throw Reject("Refresh.Legacy");
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(Receipt(journal),
                ProtectedData.Unprotect(Convert.FromBase64String(journal.Proof), null, DataProtectionScope.CurrentUser)))
                throw Reject();
        }
        catch (Exception e) when (e is CryptographicException or FormatException) { throw Reject(); }
    }

    private static FileStream OpenVerified(string file, Entry entry, bool rename, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stream = new FileStream(ToolCleanupFile.Open(file, false, rename), FileAccess.Read);
        try
        {
            if (entry.Identity is null || PublicationFileIdentity.Read(stream.SafeFileHandle) != entry.Identity ||
                !ToolCleanupFile.HasSingleLink(stream.SafeFileHandle) || stream.Length != entry.Artifact.Bytes)
                throw Reject();
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private static async Task VerifyHandleAsync(FileStream file, Entry entry, CancellationToken token)
    {
        file.Position = 0;
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
        if (hash != entry.Artifact.Sha256 || !ToolCleanupFile.HasSingleLink(file.SafeFileHandle)) throw Reject();
        file.Position = 0;
    }

    private sealed record RefreshIntent(Guid Operation, Journal Before, Journal After, DateTimeOffset CompletedAt);
    private static Entry JsonEntry(Journal journal) => journal.Entries.Single(e => e.Artifact.Kind == DownloadArtifactKind.Metadata);
    private static Entry VideoEntry(Journal journal) => journal.Entries.Single(e => e.Artifact.Kind == DownloadArtifactKind.PrimaryMedia);

    internal sealed class JsonRefresh(AppPaths profile, DownloadQueueService queue, HistoryService history,
        SettingsService settings, YtDlpProcessRunner runner, IAppLogger logger)
    {
        private readonly DownloadArtifactPublisher publisher = new(profile, queue.Storage);
        private readonly string pending = Path.Combine(profile.RootDirectory, "JsonRefresh");
        private string IntentPath(Guid id) => Path.Combine(pending, $"{id:N}.pending");

        internal sealed class Review
        {
            internal required Guid Job { get; init; }
            internal required string Name { get; init; }
            internal required int? OldCount { get; init; }
            internal required int? NewCount { get; init; }
            internal required string[] Changes { get; init; }
            internal required int RemovedComments { get; init; }
            internal required string[] Removed { get; init; }
            internal required string Json { get; init; }
            internal required string Proof { get; init; }
            internal required long Location { get; init; }
            internal required DateTimeOffset CompletedAt { get; init; }
            internal required bool Unchanged { get; init; }
        }

        internal static bool Offered(DownloadQueueItem item) => item.Status == DownloadStatus.Completed &&
            item.Artifacts?.Any(a => a.Kind == DownloadArtifactKind.Metadata && a.State == DownloadArtifactState.Published) == true;

        private DownloadQueueItem RequireJob(Guid id)
        {
            var item = queue.Find(id);
            if (item is null || !Offered(item) || !item.LocalJsonSource) throw Reject("Refresh.Legacy");
            if (queue.IsReadOnly || item.ScheduledStart is not null || item.PlaylistImportId is not null ||
                item.SelectionScopeId is not null || item.RequestedRange.Mode != MediaRangeMode.Full ||
                !LocalVideoComments.CanApplyOptions(item)) throw Reject("Refresh.Scope");
            queue.Storage.ThrowIfBlocked();
            return item;
        }

        private LocalCommentRequest Request(DownloadQueueItem item)
        {
            var legacy = settings.Current.LegacyArguments;
            if (legacy.IsActive || YtDlpJobOptions.Read(item, legacy)?.Media is not { Output.Metadata: true } media ||
                media.Workflow?.Network?.Extractor == YtDlpExtractorProfile.Generic) throw Reject("Refresh.Scope");
            return new(LocalVideoComments.VerifiedUrl(item)!, item.VideoId, media.Output.CommentOptions,
                media.Output.Comments == true, media.Workflow?.Network);
        }

        private async Task<Journal> LoadAsync(DownloadQueueItem item, CancellationToken token)
        {
            var path = publisher.JournalPath(item);
            if (OrganizerPathSafety.CheckAncestors(path) is null) throw Reject("Refresh.Legacy");
            var journal = await AtomicJsonFile.ReadAsync<Journal>(path, token).ConfigureAwait(false) ?? throw Reject("Refresh.Legacy");
            CheckSeal(journal);
            if (journal is not { Version: Version, Lead: DownloadArtifactKind.PrimaryMedia, Partial: false } ||
                journal.RefreshSource != SourceBinding(item) || journal.JobId != item.Id || journal.SessionId != item.JobSessionId)
                throw Reject();
            var primary = VideoEntry(journal);
            var side = JsonEntry(journal);
            if (primary.Identity is null || side.Identity is null || primary.Artifact.Path != item.FinalFile ||
                primary.Artifact is not { State: DownloadArtifactState.Published, Required: true, Path: { } pathVideo } ||
                side.Artifact is not { State: DownloadArtifactState.Published, Format: "json", Path: { } pathJson, Bytes: > 0 and <= 2097152 } ||
                !new[] { ".mp4", ".mkv", ".webm", ".mov" }.Contains(Path.GetExtension(pathVideo), StringComparer.OrdinalIgnoreCase) ||
                pathJson != Path.ChangeExtension(pathVideo, ".json") || Path.GetDirectoryName(pathJson) != journal.Destination)
                throw Reject();
            return journal;
        }

        private DateTimeOffset CheckReferences(DownloadQueueItem item, Journal before, Journal? after = null)
        {
            var row = history.Find(item.Id);
            if (row is not { Status: "Completed", WasLiveRecording: false, WasPartial: false } ||
                row.FinalPath != item.FinalFile || row.SourceUrl != item.SourceUrl || row.VideoId != item.VideoId ||
                item.Artifacts is not { } current || row.Artifacts is not { } saved ||
                !Matches(current) || !Matches(saved)) throw Reject();
            return row.CompletedAt;

            bool Matches(IEnumerable<DownloadArtifact> entries) =>
                entries.SequenceEqual(before.Entries.Select(e => e.Artifact)) ||
                after is not null && entries.SequenceEqual(after.Entries.Select(e => e.Artifact));
        }

        internal Task<Review> PreviewAsync(Guid id, CancellationToken token) => Task.Run(async () =>
        {
            string original;
            LocalCommentRequest request;
            DateTimeOffset completed;
            long location;
            Journal journal;
            using (await LockReferencesAsync(profile, token).ConfigureAwait(false))
            {
                var job = RequireJob(id);
                if (OrganizerPathSafety.CheckAncestors(IntentPath(id)) is not null) throw Reject("Refresh.Pending");
                using var jobGate = await gates.AcquireAsync(publisher.JournalPath(job), token).ConfigureAwait(false);
                journal = await LoadAsync(job, token).ConfigureAwait(false);
                request = Request(job);
                completed = CheckReferences(job, journal);
                location = queue.LocationRevision;
                using var directory = HoldDirectory(journal.Destination, false);
                var media = VideoEntry(journal);
                var side = JsonEntry(journal);
                using var video = OpenVerified(media.Artifact.Path!, media, false, token);
                using var file = OpenVerified(side.Artifact.Path!, side, false, token);
                await VerifyHandleAsync(video, media, token).ConfigureAwait(false);
                await VerifyHandleAsync(file, side, token).ConfigureAwait(false);
                using var reader = new StreamReader(file, new UTF8Encoding(false, true));
                original = await reader.ReadToEndAsync(token).ConfigureAwait(false);
            }
            var old = JsonSerializer.Deserialize<PublicVideoMetadata>(original, JsonDefaults.Options);
            if (old is null || old.Id != request.VideoId || old.WebpageUrl != request.Source ||
                (old.Comments is not null) != request.IncludeComments) throw Reject();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var response = await runner.ReadLocalCommentsAsync(request, timeout.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (response is not { IsSuccess: true, OutputTruncated: false } ||
                response.StandardError.Any(line => line.Contains("comment", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("WARNING", StringComparison.OrdinalIgnoreCase))) throw Reject("Refresh.Incomplete");
            var updated = Project(response.StandardOutputText, request, old);
            var json = JsonSerializer.Serialize(updated, JsonDefaults.Options);
            if (Encoding.UTF8.GetByteCount(json) > 2097152) throw Reject("Refresh.Incomplete");
            using var prior = JsonDocument.Parse(original);
            using var next = JsonDocument.Parse(json);
            var changes = new List<string>();
            var removed = new List<string>();
            foreach (var key in new[] { "title", "channel", "upload_date", "uploader", "comments" })
            {
                var had = prior.RootElement.TryGetProperty(key, out var a);
                var has = next.RootElement.TryGetProperty(key, out var b);
                if (had && !has) removed.Add(key);
                else if (has && (!had || !JsonElement.DeepEquals(a, b))) changes.Add(key);
            }
            return new Review { Name = Path.GetFileName(JsonEntry(journal).Artifact.Path!), Job = id,
                OldCount = old.Comments?.Count, NewCount = updated.Comments?.Count, Json = json,
                Changes = [.. changes], Removed = [.. removed], Proof = journal.Proof!, Location = location,
                RemovedComments = RemovedCount(old.Comments, updated.Comments),
                CompletedAt = completed, Unchanged = JsonElement.DeepEquals(prior.RootElement, next.RootElement) };
        }, token);

        private static int RemovedCount(PublicComments? prior, PublicComments? current)
        {
            var remaining = current?.Entries.ToList() ?? [];
            return prior?.Entries.Count(entry => !remaining.Remove(entry)) ?? 0;
        }

        internal static PublicVideoMetadata Project(string response, LocalCommentRequest request, PublicVideoMetadata old)
        {
            using var doc = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 48, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            string? Text(string key) => PublicVideoMetadata.ReadString(root, key);
            if (Text("id") != request.VideoId || Text("extractor_key") != "Youtube" || Text("availability") != "public" ||
                !LocalVodSearch.IsYoutubeUrl(Text("webpage_url"), request.VideoId) || Text("_type") is not (null or "video") ||
                Text("live_status") is not (null or "not_live" or "was_live") ||
                root.TryGetProperty("is_live", out var live) && live.ValueKind != JsonValueKind.False)
                throw Reject("Refresh.Identity");
            var result = PublicVideoMetadata.FromJson(root, request.Source);
            if (result.Title is null) throw Reject("Refresh.Incomplete");
            PublicComments? comments = null;
            if (request.IncludeComments)
            {
                if (!root.TryGetProperty("comments", out var rows) || rows.ValueKind != JsonValueKind.Array ||
                    !root.TryGetProperty("comment_count", out var count) || count.ValueKind != JsonValueKind.Number ||
                    !count.TryGetInt32(out var declared) ||
                    declared < rows.GetArrayLength() || declared > rows.GetArrayLength() &&
                    rows.GetArrayLength() < (request.Options ?? YtDlpCommentOptions.Defaults).Total)
                    throw Reject("Refresh.Incomplete");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var parents = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in rows.EnumerateArray())
                {
                    var id = PublicVideoMetadata.ReadString(row, "id");
                    var parent = PublicVideoMetadata.ReadString(row, "parent");
                    if (string.IsNullOrWhiteSpace(id) || !ids.Add(id) ||
                        DownloadOutputArtifacts.PublicText(PublicVideoMetadata.ReadString(row, "text")) is null ||
                        parent is not (null or "root") && !parents.Contains(parent))
                        throw Reject("Refresh.Incomplete");
                    if (parent is null or "root") parents.Add(id);
                }
                comments = LocalVideoComments.Parse(response, request.VideoId, request.Options);
                if (comments.Count == 0 && comments.Status != "complete") throw Reject("Refresh.Incomplete");
            }
            // Source duration and playlist fields cannot replace local publication facts.
            return old with { Title = result.Title, Channel = result.Channel, Uploader = result.Uploader,
                UploadDate = result.UploadDate, Comments = comments };
        }

        internal Task CommitAsync(Review review, CancellationToken token) => Task.Run(async () =>
        {
            using var references = await LockReferencesAsync(profile, token).ConfigureAwait(false);
            var id = review.Job;
            var job = RequireJob(id);
            using var edit = queue.HoldCompleted(job);
            using var jobGate = await gates.AcquireAsync(publisher.JournalPath(job), token).ConfigureAwait(false);
            using var ledger = HoldDirectory(pending, true);
            if (FindDestination(IntentPath(id))) throw Reject("Refresh.Pending");
            var journal = await LoadAsync(job, token).ConfigureAwait(false);
            Request(job);
            if (review.Location != queue.LocationRevision || review.Proof != journal.Proof ||
                review.CompletedAt != CheckReferences(job, journal)) throw Reject();
            using var gate = await gates.AcquireAsync(journal.Destination, token).ConfigureAwait(false);
            using var directory = HoldDirectory(journal.Destination, false);
            var media = VideoEntry(journal);
            var side = JsonEntry(journal);
            using var video = OpenVerified(media.Artifact.Path!, media, false, token);
            await VerifyHandleAsync(video, media, token).ConfigureAwait(false);
            using var original = OpenVerified(side.Artifact.Path!, side, true, token);
            await VerifyHandleAsync(original, side, token).ConfigureAwait(false);
            if (review.Unchanged) return;

            var operation = Guid.NewGuid();
            var stage = PrivatePath(journal, operation, "new");
            var bytes = Encoding.UTF8.GetBytes(review.Json);
            queue.Storage.Preflight(journal.Destination, bytes.Length);
            queue.Storage.Preflight(profile.RootDirectory, 65536);
            var replacement = side with { Artifact = side.Artifact with { Bytes = bytes.Length,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) } };
            using var fresh = ToolCleanupFile.CreateExclusive(stage);
            var durable = false;
            try
            {
                fresh.Write(bytes);
                fresh.Flush(true);
                replacement = replacement with { Identity = PublicationFileIdentity.Read(fresh.SafeFileHandle) ?? throw Reject() };
                await VerifyHandleAsync(fresh, replacement, token).ConfigureAwait(false);
                var after = Seal(journal with { Revision = operation,
                    OriginalJsonSha256 = journal.OriginalJsonSha256 ?? side.Artifact.Sha256,
                    Entries = [.. journal.Entries.Select(e => e == side ? replacement : e)] });
                var intent = new RefreshIntent(operation, journal, after, review.CompletedAt);
                var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(intent, JsonDefaults.Options),
                    null, DataProtectionScope.CurrentUser);
                token.ThrowIfCancellationRequested();
                if (CheckReferences(job, journal) != review.CompletedAt) throw Reject();
                if (data.Length > 2097152) throw Reject();
                queue.Storage.Preflight(profile.RootDirectory, data.Length);
                using var record = ToolCleanupFile.CreateExclusive(Path.Combine(pending, $"{operation:N}.tmp"));
                try
                {
                    record.Write(data);
                    record.Flush(true);
                    record.Position = 0;
                    var saved = new byte[data.Length];
                    record.ReadExactly(saved);
                    if (!data.AsSpan().SequenceEqual(saved) || !ToolCleanupFile.HasSingleLink(record.SafeFileHandle))
                        throw Reject();
                    token.ThrowIfCancellationRequested();
                    if (!PublicationFileIdentity.TryRename(record.SafeFileHandle, IntentPath(id))) throw Reject("Refresh.Pending");
                    durable = true;
                }
                finally
                {
                    if (!durable && ToolCleanupFile.HasSingleLink(record.SafeFileHandle))
                        ToolCleanupFile.MarkForDeletion(record.SafeFileHandle);
                }
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JsonRefreshIntent);
                await PublishRefreshAsync(job, intent, record, original, fresh, false, false).ConfigureAwait(false);
            }
            finally
            {
                if (!durable && ToolCleanupFile.HasSingleLink(fresh.SafeFileHandle))
                    ToolCleanupFile.MarkForDeletion(fresh.SafeFileHandle);
            }
        }, token);

        private static string PrivatePath(Journal journal, Guid operation, string role) =>
            Path.Combine(journal.Destination, $".mtd-{operation:N}.{role}");

        private FileStream OpenIntent(Guid id, out byte[] data)
        {
            var stream = new FileStream(ToolCleanupFile.Open(IntentPath(id), false), FileAccess.Read);
            try
            {
                if (stream.Length is <= 0 or > 2097152 || !ToolCleanupFile.HasSingleLink(stream.SafeFileHandle)) throw Reject();
                data = new byte[checked((int)stream.Length)];
                stream.ReadExactly(data);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        // All participating files stay open without write/delete sharing through the last reference update.
        private async Task PublishRefreshAsync(DownloadQueueItem item, RefreshIntent change, FileStream record,
            FileStream? original, FileStream current, bool secured, bool published)
        {
            var before = change.Before;
            var after = change.After;
            if (!secured && !published)
            {
                if (original is null || !ToolCleanupFile.HasSingleLink(original.SafeFileHandle) ||
                    !PublicationFileIdentity.TryRename(original.SafeFileHandle, PrivatePath(before, change.Operation, "old")))
                    throw Reject("Refresh.Pending");
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JsonRefreshSecured);
            }
            if (!published)
            {
                if (!ToolCleanupFile.HasSingleLink(current.SafeFileHandle) ||
                    !PublicationFileIdentity.TryRename(current.SafeFileHandle, JsonEntry(after).Artifact.Path!))
                    throw Reject("Refresh.Pending");
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JsonRefreshRenamed);
            }
            await WriteJournalAsync(publisher.JournalPath(item), after, CancellationToken.None).ConfigureAwait(false);
            var receipts = after.Entries.Select(e => e.Artifact).ToArray();
            await history.RefreshJsonAsync(item.Id, change.CompletedAt, before.Entries.Select(e => e.Artifact).ToArray(),
                receipts).ConfigureAwait(false);
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.JsonRefreshReferences);
            queue.Update(item.Id, row => row.Artifacts = [.. receipts], persist: true, saveInBackground: false);
            await queue.SaveAsync().ConfigureAwait(false);
            if (original is not null)
            {
                if (!ToolCleanupFile.HasSingleLink(original.SafeFileHandle)) throw Reject();
                ToolCleanupFile.MarkForDeletion(original.SafeFileHandle);
                original.Dispose();
            }
            ToolCleanupFile.MarkForDeletion(record.SafeFileHandle);
        }

        internal async Task RecoverAsync(Guid id, CancellationToken token)
        {
            using var references = await LockReferencesAsync(profile, token).ConfigureAwait(false);
            var job = RequireJob(id);
            using var edit = queue.HoldCompleted(job);
            using var ledger = HoldDirectory(pending, false);
            using var record = OpenIntent(id, out var data);
            var intent = JsonSerializer.Deserialize<RefreshIntent>(
                ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser), JsonDefaults.Options) ?? throw Reject();
            var before = intent.Before;
            var after = intent.After;
            CheckSeal(before);
            CheckSeal(after);
            using var jobGate = await gates.AcquireAsync(publisher.JournalPath(job), token).ConfigureAwait(false);
            var journal = await LoadAsync(job, token).ConfigureAwait(false);
            if (journal.Proof != before.Proof && journal.Proof != after.Proof ||
                intent.CompletedAt != CheckReferences(job, before, after)) throw Reject();
            using var gate = await gates.AcquireAsync(journal.Destination, token).ConfigureAwait(false);
            using var directory = HoldDirectory(journal.Destination, false);
            var media = VideoEntry(journal);
            using var video = OpenVerified(media.Artifact.Path!, media, false, token);
            await VerifyHandleAsync(video, media, token).ConfigureAwait(false);

            var backup = PrivatePath(before, intent.Operation, "old");
            var stage = PrivatePath(before, intent.Operation, "new");
            var secured = FindDestination(backup);
            var published = !FindDestination(stage);
            var name = JsonEntry(before).Artifact.Path!;
            if (published && !secured && journal.Proof != after.Proof || !published && journal.Proof == after.Proof)
                throw Reject("Refresh.Pending");
            using var original = published && !secured ? null :
                OpenVerified(secured ? backup : name, JsonEntry(before), true, token);
            if (original is not null) await VerifyHandleAsync(original, JsonEntry(before), token).ConfigureAwait(false);
            using var current = OpenVerified(published ? name : stage, JsonEntry(after), true, token);
            await VerifyHandleAsync(current, JsonEntry(after), token).ConfigureAwait(false);
            await PublishRefreshAsync(job, intent, record, original, current, secured, published).ConfigureAwait(false);
        }

        internal async Task RecoverPendingAsync()
        {
            if (queue.IsReadOnly) return;
            try
            {
                if (OrganizerPathSafety.CheckAncestors(pending, true) is null) return;
                using var folder = HoldDirectory(pending, false);
                foreach (var file in Directory.EnumerateFiles(pending, "*.pending"))
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
                    try { await RecoverAsync(id, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception e) when (IsRecoverable(e))
                    { logger.Info("JSON refresh pending review for job " + id); }
                }
            }
            catch (Exception e) when (IsRecoverable(e)) { logger.Info("JSON refresh ledger unavailable."); }
        }

        internal static bool IsRecoverable(Exception e) => e is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or CryptographicException or JsonException or InvalidDataException
            or ExternalProcessException or FormatException or StoragePausedException;
    }
}
