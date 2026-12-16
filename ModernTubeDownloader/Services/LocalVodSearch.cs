using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal sealed class LocalVodSearch(Func<string, CancellationToken, Task<string>> read)
{
    internal const int ResultLimit = 10;
    internal const int BatchLimit = 3;
    internal const int CaptureLimit = 256 * 1024;
    internal const string InvalidPhrase = "Discovery.InvalidPhrase";
    internal const string InvalidResult = "Discovery.InvalidResult";

    internal static bool TryPhrase(string? input, out string phrase)
    {
        phrase = input?.Trim() ?? "";
        return phrase.Length is > 0 and <= 200 && !phrase.Any(char.IsControl) &&
            !phrase.Contains(':') && !phrase.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
            !phrase.StartsWith("\\\\", StringComparison.Ordinal);
    }

    internal static string[] ReadMarkedRows(string input)
    {
        if (input.Length > BatchLimit * 204) throw new ArgumentException("Discovery.BatchLimit");
        var marked = input.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (marked.Length is < 1 or > BatchLimit) throw new ArgumentException("Discovery.BatchLimit");
        return marked.Select(row => row.StartsWith("? ", StringComparison.Ordinal) && TryPhrase(row[2..], out var phrase)
            ? phrase : throw new ArgumentException("Discovery.MarkRows")).ToArray();
    }

    internal Task<PlaylistMetadata> SearchAsync(string phrase, CancellationToken token) =>
        SearchCoreAsync([phrase], token);

    internal Task<PlaylistMetadata> SearchBatchAsync(string markedRows, CancellationToken token) =>
        SearchCoreAsync(ReadMarkedRows(markedRows), token);

    private async Task<PlaylistMetadata> SearchCoreAsync(IReadOnlyList<string> phrases, CancellationToken token)
    {
        var rows = new List<PlaylistEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in phrases)
        {
            token.ThrowIfCancellationRequested();
            if (!TryPhrase(value, out var phrase)) throw new ArgumentException(InvalidPhrase);
            var json = await read(phrase, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            rows.AddRange(ReadResults(json, rows.Count, seen));
        }
        return new("", "", "YouTube", "", null, rows.AsReadOnly());
    }

    private static IReadOnlyList<PlaylistEntry> ReadResults(string json, int offset, HashSet<string> seen)
    {
        if (json.Length > CaptureLimit) throw new InvalidDataException(InvalidResult);
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Field(root, "_type") != "playlist" ||
                !string.Equals(Field(root, "extractor_key"), "YoutubeSearch", StringComparison.OrdinalIgnoreCase) ||
                !root.TryGetProperty("entries", out var items) || items.ValueKind != JsonValueKind.Array ||
                items.GetArrayLength() > ResultLimit)
                throw new InvalidDataException(InvalidResult);
            var rows = new List<PlaylistEntry>(items.GetArrayLength());
            foreach (var item in items.EnumerateArray())
            {
                var id = Field(item, "id");
                var url = Field(item, "url") ?? Field(item, "webpage_url");
                var page = Field(item, "webpage_url");
                var provider = Field(item, "ie_key") ?? Field(item, "extractor_key");
                var type = Field(item, "_type");
                var valid = type is ("url" or "url_transparent" or "video" or null) &&
                    string.Equals(provider, "Youtube", StringComparison.OrdinalIgnoreCase) &&
                    IsYoutubeUrl(url, id) && (page is null || IsYoutubeUrl(page, id));
                var reason = !valid ? "Discovery.Identity" : !seen.Add(id!) ? "Discovery.Duplicate" : null;
                var duration = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("duration", out var value) &&
                    value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var seconds) && double.IsFinite(seconds) &&
                    seconds is >= 0 and < 86_400_000 ? (double?)seconds : null;
                var title = DownloadOutputArtifacts.PublicText(Field(item, "title")) ?? "";
                var author = DownloadOutputArtifacts.PublicText(Field(item, "channel") ?? Field(item, "uploader"));
                var availability = Field(item, "availability")?.ToLowerInvariant();
                if (Field(item, "live_status") is "is_live" or "is_upcoming") availability = "unavailable";
                rows.Add(new(valid ? id! : "", title, valid ? YoutubeUrl(id!) : "", offset + rows.Count + 1,
                    duration, author, null, availability, reason));
            }
            return rows;
        }
        catch (JsonException) { throw new InvalidDataException(InvalidResult); }
    }

    internal static string YoutubeUrl(string id) => "https://www.youtube.com/watch?v=" + id;

    internal static bool IsYoutubeUrl(string? url, string? id)
    {
        if (id is not { Length: 11 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
            !YtDlpMetadataService.TryValidateSourceUrl(url, out var normalized, out _))
            return false;
        var uri = new Uri(normalized);
        if (uri.Scheme != "https" || uri.UserInfo.Length != 0 || !uri.IsDefaultPort || uri.Fragment.Length != 0)
            return false;
        return uri.Host switch
        {
            "www.youtube.com" or "youtube.com" or "m.youtube.com" =>
                uri.AbsolutePath == "/watch" && uri.Query == "?v=" + id,
            "youtu.be" => uri.AbsolutePath == "/" + id && uri.Query.Length == 0,
            _ => false
        };
    }

    internal static void RequireYoutubeIdentity(string? expected, string requestedUrl, VideoMetadata metadata)
    {
        if (expected is not null && (!IsYoutubeUrl(requestedUrl, expected) || !IsYoutubeUrl(metadata.WebpageUrl, expected) ||
            YtDlpArchivePolicy.Identify(metadata) != new DownloadArchiveIdentity("youtube", expected)))
            throw new InvalidDataException("Discovery.Identity");
    }

    private static string? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
