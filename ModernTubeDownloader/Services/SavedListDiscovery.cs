using System.Globalization;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal sealed record SavedListPage(string Title, SavedListItem[] Items, int? Total, bool More, SavedListItem? Lookahead = null);
internal sealed class SavedListProviderException(SavedListStatus status, TimeSpan? wait = null) : Exception
{
    internal SavedListStatus Status => status;
    internal TimeSpan? Wait => wait;
}

internal static class SavedListDiscovery
{
    internal const int PageSize = 500;
    private const int CaptureLimit = 8 * 1024 * 1024;

    private static bool IsId(string id) => id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    internal static bool IsVideo(string? id) => id is { Length: 11 } && IsId(id);

    internal static string Normalize(string url)
    {
        if (url is not { Length: > 0 and <= 200 } || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Host is not ("youtube.com" or "www.youtube.com" or "m.youtube.com") ||
            url != $"https://{uri.Host}{uri.PathAndQuery}" || uri.UserInfo.Length != 0)
            throw new InvalidDataException("Discovery.Identity");
        if (uri.AbsolutePath == "/playlist" && uri.Query.StartsWith("?list=PL", StringComparison.Ordinal) &&
            uri.Query[6..] is { Length: >= 10 and <= 64 } playlist && IsId(playlist))
            return "https://www.youtube.com/playlist?list=" + playlist;
        if (uri.Query.Length == 0 && uri.AbsolutePath.TrimEnd('/').Split('/') is ["", "channel", var channel, .. var tail] &&
            channel is { Length: 24 } && channel.StartsWith("UC", StringComparison.Ordinal) && IsId(channel) &&
            (tail is [] or ["videos"]))
            return "https://www.youtube.com/channel/" + channel + "/videos";
        throw new InvalidDataException("Discovery.Identity");
    }

    internal static ProcessRunRequest Request(string executable, string url, int offset, int limit)
    {
        // Keep the head and the last confirmed row as anchors. Request one extra
        // slot for pagination even if the extractor does not publish a count.
        var range = FormattableString.Invariant($"{Math.Max(1, offset)}:{offset + limit + 1}");
        return new(executable,
            ["--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes",
             "--no-cache-dir", "--no-cookies", "--no-cookies-from-browser", "--flat-playlist",
             "--skip-download", "--simulate", "--abort-on-error", "--dump-single-json",
             "--encoding", "utf-8", "--socket-timeout", "8", "--retries", "0", "--extractor-retries", "0",
             "--sleep-requests", "0.35",
             "--use-extractors", "youtube:tab,youtube:playlist,youtube", "--playlist-items", offset > 1 ? "1," + range : range,
             "--", Normalize(url)])
        {
            CaptureCharactersPerStream = CaptureLimit, StopOnCaptureLimit = true,
            EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" }
        };
    }

    internal static async Task<SavedListPage> ReadAsync(AppServices app, YtDlpProcessRunner runner,
        string url, IReadOnlyList<SavedListItem> prefix, int count, CancellationToken token)
    {
        await using var executable = await app.Tools.AcquireAsync(ExternalToolKind.YtDlp, token).ConfigureAwait(false);
        var result = await runner.Invocations.RunAsync(Request(executable.ExecutablePath, url, prefix.Count, count), token)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Parse(url, prefix, count, result, DateTimeOffset.UtcNow);
    }

    internal static async Task<bool> VerifyPublicAsync(YtDlpProcessRunner runner, string id, CancellationToken token)
    {
        var url = LocalVodSearch.YoutubeUrl(id);
        var result = await runner.ReadLocalCommentsAsync(new(url, id, null, IncludeComments: false), token).ConfigureAwait(false);
        if (result is null) return false;
        ThrowIfRestricted(result, DateTimeOffset.UtcNow);
        if (result.OutputTruncated || !result.IsSuccess) return false;
        var metadata = YtDlpMetadataReader.ReadVideo(result.StandardOutput, url, allowMetadataOnly: true);
        return LocalVideoComments.IsPublicVideo(metadata, id) && MediaAvailabilityPolicy.Classify(metadata) == MediaAvailabilityKind.Ready;
    }

    private static void ThrowIfRestricted(ProcessRunResult result, DateTimeOffset now)
    {
        var problem = result.StandardErrorText;
        if (problem.Contains("429", StringComparison.Ordinal) || problem.Contains("Too Many Requests", StringComparison.OrdinalIgnoreCase))
            throw new SavedListProviderException(SavedListStatus.RateLimited, RetryDelay(result.StandardError, now));
        if (problem.Contains("403", StringComparison.Ordinal) || problem.Contains("private", StringComparison.OrdinalIgnoreCase) ||
            problem.Contains("sign in", StringComparison.OrdinalIgnoreCase))
            throw new SavedListProviderException(SavedListStatus.Unavailable, RetryDelay(result.StandardError, now));
        if (problem.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            throw new SavedListProviderException(SavedListStatus.TimedOut);
    }

    internal static SavedListPage Parse(string url, IReadOnlyList<SavedListItem> prefix, int limit, ProcessRunResult result,
        DateTimeOffset now)
    {
        ThrowIfRestricted(result, now);
        if (!result.IsSuccess || result.OutputTruncated || !string.IsNullOrWhiteSpace(result.StandardErrorText))
            throw new SavedListProviderException(result.OutputTruncated || result.IsSuccess ? SavedListStatus.Partial : SavedListStatus.Offline);
        using var document = JsonDocument.Parse(result.StandardOutputText, new JsonDocumentOptions
            { MaxDepth = 32, AllowDuplicateProperties = false });
        var root = document.RootElement;
        var source = new Uri(Normalize(url));
        var channel = source.Query.Length == 0;
        var key = channel ? source.AbsolutePath.Split('/')[2] : source.Query[6..];
        if (Field(root, "_type") != "playlist" || Field(root, "extractor_key") is not ("YoutubeTab" or "YoutubePlaylist") ||
            (channel ? Field(root, "channel_id") : Field(root, "id")) != key ||
            Field(root, "availability") is not (null or "public") || Field(root, "error") is not null ||
            !root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new SavedListProviderException(SavedListStatus.Unavailable);
        var anchors = Math.Min(prefix.Count, 2);
        var size = entries.GetArrayLength() - anchors;
        if (size < 0 || size > limit + 1 || root.TryGetProperty("is_partial", out var partial) && partial.ValueKind == JsonValueKind.True)
            throw new SavedListProviderException(SavedListStatus.Partial);
        var indexed = root.TryGetProperty("requested_entries", out var requested) && requested.ValueKind != JsonValueKind.Null;
        if (indexed && (requested.ValueKind != JsonValueKind.Array || requested.GetArrayLength() != entries.GetArrayLength()))
            throw new SavedListProviderException(SavedListStatus.Partial);
        var total = Number(root, "playlist_count");
        var end = prefix.Count + size;
        if (total < end || total > end && size <= limit ||
            size <= limit && root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True ||
            size <= limit && total is null)
            throw new SavedListProviderException(SavedListStatus.Partial);
        var items = new SavedListItem[Math.Min(limit, size)];
        SavedListItem? lookahead = null;
        for (var i = 0; i < entries.GetArrayLength(); i++)
        {
            var entry = entries[i];
            var slot = i < anchors ? i == 0 ? 1 : prefix.Count : prefix.Count + i - anchors + 1;
            if (entry.ValueKind != JsonValueKind.Object || Field(entry, "error") is not null ||
                Number(entry, "playlist_index") is { } position && position != slot ||
                indexed && (requested[i].ValueKind != JsonValueKind.Number || !requested[i].TryGetInt32(out var index) || index != slot))
                throw new SavedListProviderException(SavedListStatus.Partial);
            var id = Field(entry, "id");
            var link = Field(entry, "url") ?? Field(entry, "webpage_url");
            var title = Label(Field(entry, "title"), id ?? "");
            var unavailable = Field(entry, "availability") is not (null or "public") ||
                Field(entry, "live_status") is "is_live" or "is_upcoming" or "post_live" ||
                entry.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True ||
                title is "[Private video]" or "[Deleted video]";
            bool Matches(string? value) => LocalVodSearch.IsYoutubeUrl(value, id) ||
                value == "https://www.youtube.com/shorts/" + id;
            if (!IsVideo(id) || (Field(entry, "ie_key") ?? Field(entry, "extractor_key")) != "Youtube" ||
                Field(entry, "_type") is not (null or "url" or "url_transparent" or "video") ||
                !(unavailable && link is null || link == id || Matches(link)) ||
                Field(entry, "webpage_url") is { } page && !Matches(page))
                throw new SavedListProviderException(SavedListStatus.Partial);
            var vod = !unavailable && Field(entry, "availability") == "public" &&
                Field(entry, "live_status") is "not_live" or "was_live";
            var row = new SavedListItem(id!, title, unavailable, vod);
            if (i < anchors)
            {
                if (prefix[slot - 1] != row) throw new SavedListProviderException(SavedListStatus.Partial);
            }
            else if (i - anchors < limit) items[i - anchors] = row;
            else lookahead = row;
        }
        return new(Label(Field(root, "title"), key), items, total, size > limit, lookahead);
    }

    private static TimeSpan? RetryDelay(IReadOnlyList<string> lines, DateTimeOffset now)
    {
        foreach (var line in lines)
        {
            var offset = line.IndexOf("Retry-After:", StringComparison.OrdinalIgnoreCase);
            if (offset < 0) continue;
            var value = line[(offset + 12)..].Trim();
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
                return TimeSpan.FromSeconds(seconds);
            if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date > now)
                return date - now;
        }
        return null;
    }

    private static string Label(string? text, string fallback)
    {
        var clean = DownloadOutputArtifacts.PublicText(text);
        if (string.IsNullOrWhiteSpace(clean) || clean.Any(char.IsControl)) return fallback;
        return clean.Length > 160 ? clean[..(char.IsHighSurrogate(clean[159]) ? 159 : 160)] : clean;
    }

    private static string? Field(JsonElement element, string field) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static int? Number(JsonElement element, string field)
    {
        if (!element.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= 0
            ? number : throw new SavedListProviderException(SavedListStatus.Partial);
    }
}
