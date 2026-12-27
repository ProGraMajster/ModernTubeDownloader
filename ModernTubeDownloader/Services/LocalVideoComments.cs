using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal enum CommentStatus { Complete, Limited, Disabled, Unsupported, Unknown, Failed, TimedOut }

internal sealed record PublicComment(string Text, long? Timestamp, int? ReplyTo);
internal sealed record PublicComments(string Status, int Count, bool? Limited, IReadOnlyList<PublicComment> Entries);

internal sealed record LocalCommentRequest(string Source, string VideoId, YtDlpCommentOptions? Options,
    bool IncludeComments = true, YtDlpNetworkIntent? Network = null);

internal sealed class LocalVideoComments(Func<LocalCommentRequest, CancellationToken, Task<ProcessRunResult?>> read, TimeSpan? timeout = null)
{
    internal const int MaximumBytes = 1024 * 1024;
    internal const int CaptureLimit = 2 * 1024 * 1024;
    private readonly SemaphoreSlim concurrency = new(1, 1);

    internal static IReadOnlyList<string> Arguments(string source, YtDlpCommentOptions? options = null)
    {
        if (string.IsNullOrEmpty(source) || DownloadOutputArtifacts.CanonicalSource(source) != source)
            throw new ArgumentException("CommentOptions.Scope");
        var limits = options ?? YtDlpCommentOptions.Defaults;
        limits.Validate();
        var sort = limits.Order switch
        {
            YtDlpCommentOrder.Top => "comment_sort=top;",
            YtDlpCommentOrder.New => "comment_sort=new;",
            _ => ""
        };
        // Inline replies bypass the pagination slice. Stop at root depth for a parents-only request.
        var n = limits.Total;
        var r = limits.RepliesPerThread;
        var args = FormattableString.Invariant($"youtube:{sort}max_comments={n},{n},{(r == 0 ? 0 : n)},{r},{(r == 0 ? 1 : 2)}");
        return
        [
            "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes", "--no-cache-dir",
            "--no-playlist", "--skip-download", "--dump-single-json", "--ignore-no-formats-error",
            "--no-write-info-json", "--no-embed-info-json", "--write-comments", "--no-ignore-errors",
            "--encoding", "utf-8", "--socket-timeout", "5", "--retries", "0", "--extractor-retries", "0",
            "--sleep-requests", "0.35", "--extractor-args", args,
            "--use-extractors", "youtube", "--", source
        ];
    }

    internal static bool SupportsRoute(YtDlpNetworkIntent? network) =>
        network is not { Extractor: YtDlpExtractorProfile.Generic } and not { RequiresRouteReview: true };

    internal static bool IsPublicVideo(VideoMetadata metadata, string id) =>
        metadata.Id == id && metadata.ExtractorKey == "Youtube" && metadata.Availability == "public" &&
        metadata.MediaType is null or "video" && metadata.IsLive != true && metadata.LiveStatus is null or "not_live" or "was_live" &&
        LocalVodSearch.IsYoutubeUrl(metadata.WebpageUrl, id);

    internal static bool CanApplyOptions(DownloadQueueItem item) =>
        LocalVodSearch.IsYoutubeUrl(item.SourceUrl, item.VideoId) && VerifiedUrl(item) is not null;

    internal static string? VerifiedUrl(DownloadQueueItem item)
    {
        if (item.LiveSession is not null || item.PlaylistId is not null || item.PlaylistJoin is not null ||
            item.VerifyForPlaylistJoin || item.ExpectedYoutubeMediaId is { } expected && expected != item.VideoId)
            return null;
        var source = DownloadOutputArtifacts.CanonicalSource(item.SourceUrl);
        return LocalVodSearch.IsYoutubeUrl(source, item.VideoId) ? source : null;
    }

    internal async Task<PublicComments> FetchAsync(DownloadQueueItem item, CancellationToken token,
        Settings.LegacyYtDlpConfiguration? legacy = null)
    {
        token.ThrowIfCancellationRequested();
        if (VerifiedUrl(item) is not { } source) return Empty(CommentStatus.Unsupported);
        var media = YtDlpJobOptions.Read(item, legacy ?? new("", Guid.Empty))?.Media;
        var output = media?.Output;
        var network = media?.Workflow?.Network;
        if (item.YtDlpOptionSnapshot is not null && output?.Comments != true ||
            item.YtDlpOptionSnapshot is null && item.MediaIntent?.Output is not null)
            return Empty(CommentStatus.Unsupported);
        if (!SupportsRoute(network)) return Empty(CommentStatus.Unsupported);
        var request = new LocalCommentRequest(source, item.VideoId, output?.CommentOptions, Network: network);
        await concurrency.WaitAsync(token).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        try
        {
            var result = await read(request, limit.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result is null) return Empty(CommentStatus.Unsupported);
            if (result.OutputTruncated) return Empty(CommentStatus.Limited);
            if (!result.IsSuccess) return Empty(CommentStatus.Failed);
            return Parse(result.StandardOutputText, request.VideoId, request.Options);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Empty(CommentStatus.TimedOut); }
        catch (Exception error) when (error is JsonException or IOException or ExternalProcessException or UnauthorizedAccessException or InvalidOperationException)
        { return Empty(CommentStatus.Failed); }
        finally { concurrency.Release(); }
    }

    internal static PublicComments Parse(string response, string expectedId, YtDlpCommentOptions? options = null)
    {
        var limits = options ?? YtDlpCommentOptions.Defaults;
        limits.Validate();
        if (response.Length > CaptureLimit) return Empty(CommentStatus.Limited);
        using var json = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 48, AllowDuplicateProperties = false });
        var root = json.RootElement;
        if (Text(root, "extractor_key") != "Youtube" || Text(root, "id") != expectedId ||
            !LocalVodSearch.IsYoutubeUrl(Text(root, "webpage_url"), expectedId)) return Empty(CommentStatus.Failed);
        if (options is not null && (Text(root, "availability") != "public" ||
            !PublicVideoMetadata.IsVideoOrUnspecified(root)))
            return Empty(CommentStatus.Unsupported);
        if (!root.TryGetProperty("comments", out var rows)) return Empty(CommentStatus.Unknown);
        if (rows.ValueKind == JsonValueKind.Null) return Empty(CommentStatus.Disabled);
        if (rows.ValueKind != JsonValueKind.Array) return Empty(CommentStatus.Failed);
        var entries = new List<PublicComment>();
        var seen = new Dictionary<string, bool>(StringComparer.Ordinal);
        var parents = new Dictionary<string, int>(StringComparer.Ordinal);
        var replies = new Dictionary<string, int>(StringComparer.Ordinal);
        // The serialized section includes a short status envelope. Budget it separately from each UTF-8 entry.
        var bytes = 128;
        var limited = rows.GetArrayLength() >= limits.Total;
        foreach (var row in rows.EnumerateArray())
        {
            if (entries.Count == limits.Total) break;
            var id = Text(row, "id");
            var parent = Text(row, "parent");
            // Remember rejected replies too. A duplicate cannot reappear under a different parent.
            if (id is not null && !seen.TryAdd(id, parent is not (null or "root"))) continue;
            if (Text(row, "text") is not { } text) continue;
            bool clipped = text.Length > 16_384;
            var value = DownloadOutputArtifacts.PublicText(text);
            if (value is null) continue;
            int? replyTo = null;
            if (parent is not (null or "root"))
            {
                var previous = replies.GetValueOrDefault(parent);
                if (previous >= limits.RepliesPerThread || seen.GetValueOrDefault(parent))
                {
                    limited = true;
                    continue;
                }
                replies[parent] = previous + 1;
                if (parents.TryGetValue(parent, out var index)) replyTo = index;
            }
            var entry = new PublicComment(value, Integer(row, "timestamp"), replyTo);
            // Allow for nesting indentation and the array separator in the public document.
            bytes += JsonSerializer.SerializeToUtf8Bytes(entry, JsonDefaults.Options).Length + 64;
            if (bytes > MaximumBytes) { limited = true; break; }
            limited |= clipped;
            entries.Add(entry);
            if (id is not null && parent is null or "root") parents.Add(id, entries.Count);
        }
        var status = limited ? CommentStatus.Limited : rows.GetArrayLength() == 0 && Integer(root, "comment_count") == 0
            ? CommentStatus.Complete : CommentStatus.Unknown;
        return new(Name(status), entries.Count, status == CommentStatus.Unknown ? null : limited, entries);
    }

    internal static bool RequiresRetry(PublicComments comments) =>
        comments.Status is "failed" or "timedOut";

    private static PublicComments Empty(CommentStatus status) => new(Name(status), 0,
        status == CommentStatus.Limited ? true : status == CommentStatus.Disabled ? false : null, []);

    private static string Name(CommentStatus status) => JsonNamingPolicy.CamelCase.ConvertName(status.ToString());
    private static string? Text(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? Integer(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out var number) && number >= 0 ? number : null;
}
