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

    private static double? Number(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
}
