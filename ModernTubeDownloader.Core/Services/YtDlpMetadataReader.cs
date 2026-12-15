using System.Text.Json;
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
}
