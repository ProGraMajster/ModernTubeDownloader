using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal enum CommentStatus { Complete, Limited, Disabled, Unsupported, Unknown, Failed, TimedOut }

internal sealed record PublicComment(string Text, long? Timestamp, int? ReplyTo);
internal sealed record PublicComments(string Status, int Count, bool? Limited, IReadOnlyList<PublicComment> Entries);

internal sealed class LocalVideoComments(Func<string, CancellationToken, Task<ProcessRunResult?>> read, TimeSpan? timeout = null)
{
    internal const int MaximumComments = 100;
    internal const int MaximumBytes = 1024 * 1024;
    internal const int CaptureLimit = 2 * 1024 * 1024;
    private readonly SemaphoreSlim concurrency = new(1, 1);

    internal static IReadOnlyList<string> Arguments(string source) =>
    [
        "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes", "--no-cache-dir",
        "--no-playlist", "--skip-download", "--dump-single-json", "--ignore-no-formats-error",
        "--no-write-info-json", "--no-embed-info-json", "--write-comments", "--no-ignore-errors",
        "--encoding", "utf-8", "--socket-timeout", "5", "--retries", "0", "--extractor-retries", "0",
        "--sleep-requests", "0.35", "--extractor-args", "youtube:max_comments=100,100,100,5,2",
        "--use-extractors", "youtube", "--", source
    ];

    internal static string? VerifiedUrl(DownloadQueueItem item)
    {
        var source = DownloadOutputArtifacts.CanonicalSource(item.SourceUrl);
        return LocalVodSearch.IsYoutubeUrl(source, item.VideoId) ? source : null;
    }

    internal async Task<PublicComments> FetchAsync(DownloadQueueItem item, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (VerifiedUrl(item) is not { } source) return Empty(CommentStatus.Unsupported);
        await concurrency.WaitAsync(token).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        try
        {
            var result = await read(source, limit.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result is null) return Empty(CommentStatus.Unsupported);
            if (result.OutputTruncated) return Empty(CommentStatus.Limited);
            if (!result.IsSuccess) return Empty(CommentStatus.Failed);
            return Parse(result.StandardOutputText, item.VideoId);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Empty(CommentStatus.TimedOut); }
        catch (Exception error) when (error is JsonException or IOException or ExternalProcessException or UnauthorizedAccessException or InvalidOperationException)
        { return Empty(CommentStatus.Failed); }
        finally { concurrency.Release(); }
    }

    internal static PublicComments Parse(string response, string expectedId)
    {
        if (response.Length > CaptureLimit) return Empty(CommentStatus.Limited);
        using var json = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 48, AllowDuplicateProperties = false });
        var root = json.RootElement;
        if (Text(root, "extractor_key") != "Youtube" || Text(root, "id") != expectedId ||
            !LocalVodSearch.IsYoutubeUrl(Text(root, "webpage_url"), expectedId)) return Empty(CommentStatus.Failed);
        if (!root.TryGetProperty("comments", out var rows)) return Empty(CommentStatus.Unknown);
        if (rows.ValueKind == JsonValueKind.Null) return Empty(CommentStatus.Disabled);
        if (rows.ValueKind != JsonValueKind.Array) return Empty(CommentStatus.Failed);
        var entries = new List<PublicComment>();
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        // The serialized section includes a short status envelope. Budget it separately from each UTF-8 entry.
        var bytes = 128;
        var limited = rows.GetArrayLength() >= MaximumComments;
        foreach (var row in rows.EnumerateArray().Take(MaximumComments))
        {
            var id = Text(row, "id");
            if (id is not null && ids.ContainsKey(id)) continue;
            if (Text(row, "text") is not { } text) continue;
            bool clipped = text.Length > 16_384;
            var value = DownloadOutputArtifacts.PublicText(text);
            if (value is null) continue;
            var parent = Text(row, "parent");
            int? replyTo = parent is not (null or "root") && ids.TryGetValue(parent, out var index) ? index : null;
            var entry = new PublicComment(value, Integer(row, "timestamp"), replyTo);
            // Allow for nesting indentation and the array separator in the public document.
            bytes += JsonSerializer.SerializeToUtf8Bytes(entry, JsonDefaults.Options).Length + 64;
            if (bytes > MaximumBytes) { limited = true; break; }
            limited |= clipped;
            entries.Add(entry);
            if (id is not null) ids.Add(id, entries.Count);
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
