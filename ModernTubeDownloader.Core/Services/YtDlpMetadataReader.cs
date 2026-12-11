using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public static class YtDlpMetadataReader
{
    public static VideoMetadata ReadVideo(IEnumerable<string> output, string sourceUrl)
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
            return metadata;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("yt-dlp returned malformed metadata JSON.", ex);
        }
    }
}
