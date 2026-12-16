using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public static class YtDlpMetadataReader
{
    public static VideoMetadata ReadVideo(IEnumerable<string> output, string sourceUrl, bool allowMetadataOnly = false)
    {
        var json = output.LastOrDefault(line => !string.IsNullOrWhiteSpace(line));
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("yt-dlp completed without returning metadata JSON.");

        try
        {
            json = ExcludeComments(json);
            var metadata = JsonSerializer.Deserialize<VideoMetadata>(json, JsonDefaults.Options)
                ?? throw new InvalidDataException("yt-dlp returned an empty metadata object.");
            metadata.RawJson = json;
            metadata.OriginalUrl ??= sourceUrl;
            if (string.IsNullOrWhiteSpace(metadata.WebpageUrl))
                metadata.WebpageUrl = sourceUrl;
            if (allowMetadataOnly && metadata.MediaType is not ("playlist" or "multi_video" or "url" or "url_transparent") &&
                MediaAvailabilityPolicy.Classify(metadata) == MediaAvailabilityKind.Ready &&
                metadata.Formats.Count == 0 && string.IsNullOrWhiteSpace(metadata.MediaUrl))
            {
                if (string.IsNullOrWhiteSpace(metadata.Id) || string.IsNullOrWhiteSpace(metadata.Title))
                    throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete);
                metadata.MetadataOnly = true;
            }
            return metadata;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("yt-dlp returned malformed metadata JSON.", ex);
        }
    }

    public static string ExcludeComments(string json)
    {
        // Avoid allocating another DOM for the normal large-format response.
        if (!json.Contains("\"comments\"", StringComparison.OrdinalIgnoreCase) && !json.Contains("\\u", StringComparison.Ordinal))
            return json;
        using var document = JsonDocument.Parse(json);
        if (!ContainsComments(document.RootElement)) return json;
        var root = JsonNode.Parse(json);
        RemoveComments(root);
        return root!.ToJsonString();
    }

    private static bool IsCommentField(string name) => name.Equals("comments", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsComments(JsonElement node) => node.ValueKind switch
    {
        JsonValueKind.Object => node.EnumerateObject().Any(property => IsCommentField(property.Name) || ContainsComments(property.Value)),
        JsonValueKind.Array => node.EnumerateArray().Any(ContainsComments),
        _ => false
    };

    private static void RemoveComments(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var (key, value) in obj.ToArray())
            {
                if (IsCommentField(key)) obj.Remove(key);
                else RemoveComments(value);
            }
        }
        else if (node is JsonArray array)
            foreach (var child in array) RemoveComments(child);
    }
}
