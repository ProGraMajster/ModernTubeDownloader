using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Services;

internal sealed record PublicVideoMetadata(string? Id, string? Title, string? Uploader, string? Channel,
    [property: JsonPropertyName("upload_date")] string? UploadDate, double? Duration,
    [property: JsonPropertyName("playlist_title")] string? PlaylistTitle,
    [property: JsonPropertyName("playlist_index")] int? PlaylistIndex,
    [property: JsonPropertyName("webpage_url")] string? WebpageUrl,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublicComments? Comments = null)
{
    internal static PublicVideoMetadata FromJson(JsonElement root, string? approvedUrl)
    {
        return new(Public("id"), Public("title"), Public("uploader"), Public("channel"), Public("upload_date"),
            Number(root, "duration"), Public("playlist_title"),
            Number(root, "playlist_index") is >= 1 and <= 50000 and { } index && Math.Truncate(index) == index ? (int)index : null,
            approvedUrl);

        string? Public(string field) => DownloadOutputArtifacts.PublicText(ReadString(root, field));
    }

    internal static string? ReadString(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Do not mistake a malformed declaration for an omitted optional field. These
    // checks gate an action (link export, refresh or comments), not the local preview.
    internal static bool IsVideoOrUnspecified(JsonElement node) =>
        Optional(node, "_type", "video") && Optional(node, "live_status", "not_live", "was_live") &&
        (!node.TryGetProperty("is_live", out var live) || live.ValueKind == JsonValueKind.False);

    private static bool Optional(JsonElement node, string field, params ReadOnlySpan<string> allowed) =>
        !node.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null ||
        value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString()!);

    private static double? Number(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
}
