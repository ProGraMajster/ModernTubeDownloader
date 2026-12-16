using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal static partial class DownloadOutputArtifacts
{
    internal static IReadOnlyDictionary<string, string?> Fields(VideoMetadata? metadata, DownloadQueueItem? item = null,
        MediaProbeResult? probe = null) => new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["title"] = PublicText(item?.Title ?? metadata?.Title), ["id"] = PublicText(item?.VideoId ?? metadata?.Id),
        ["uploader"] = PublicText(metadata?.Uploader), ["channel"] = PublicText(metadata?.Channel ?? item?.Channel),
        ["upload_date"] = PublicText(metadata?.UploadDate), ["playlist_title"] = PublicText(item?.PlaylistTitle),
        ["playlist_index"] = item?.PlaylistIndex?.ToString(CultureInfo.InvariantCulture), ["height"] = probe?.Height,
        ["width"] = probe?.Width, ["vcodec"] = probe?.VideoCodec, ["acodec"] = probe?.AudioCodecs.FirstOrDefault(),
        ["fps"] = FramesPerSecond(probe?.FrameRate)
    };

    internal static async Task<IReadOnlyList<ArtifactInput>> PrepareAsync(DownloadQueueItem item, YtDlpOutputIntent intent,
        bool defaultMetadata, VideoMetadata? metadata, string workspace, string primary, IReadOnlyList<string> subtitles,
        CancellationToken token, PublicComments? comments = null)
    {
        var inputs = new List<ArtifactInput> { new(DownloadArtifactKind.PrimaryMedia, Path.GetExtension(primary)[1..], primary, true) };
        foreach (var subtitle in subtitles)
            inputs.Add(new(DownloadArtifactKind.Subtitle, Path.GetExtension(subtitle)[1..], subtitle,
                Qualifier: Path.GetFileNameWithoutExtension(subtitle)["subtitle.".Length..]));

        if (intent.Metadata ?? defaultMetadata)
        {
            // Written through the application's JSON owner. This intentionally omits raw extractor/format/url data.
            string? file = null;
            if (comments is null || !LocalVideoComments.RequiresRetry(comments))
            {
                var target = Path.Combine(workspace, "public-metadata.json");
                try
                {
                    await AtomicJsonFile.WriteRawJsonAsync(target, PublicJson(item, metadata, comments), token).ConfigureAwait(false);
                    file = target;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            inputs.Add(new(DownloadArtifactKind.Metadata, "json", file));
        }
        if (intent.Description == true)
        {
            var description = PublicText(metadata?.Description);
            string? file = null;
            if (!string.IsNullOrWhiteSpace(description))
            {
                file = Path.Combine(workspace, "public-description.txt");
                await File.WriteAllTextAsync(file, description, token).ConfigureAwait(false);
            }
            inputs.Add(new(DownloadArtifactKind.Description, "description", file));
        }
        if (intent.Thumbnail == true || intent.AllThumbnails)
        {
            var native = Path.Combine(workspace, "managed");
            var extension = intent.ThumbnailExtension();
            var expected = intent.ThumbnailFormat switch
            {
                YtDlpThumbnailFormat.Png => SkiaSharp.SKEncodedImageFormat.Png,
                YtDlpThumbnailFormat.Webp => SkiaSharp.SKEncodedImageFormat.Webp,
                _ => SkiaSharp.SKEncodedImageFormat.Jpeg
            };
            var candidates = intent.AllThumbnails && OrganizerPathSafety.CheckAncestors(native, directoriesOnly: true) is not null
                ? Directory.EnumerateFiles(native, $"source*.{extension}").Order(StringComparer.OrdinalIgnoreCase).Take(33).ToArray()
                : [Path.Combine(native, $"source.{extension}")];
            var count = 0;
            foreach (var file in candidates.Take(32))
            {
                token.ThrowIfCancellationRequested();
                if (OrganizerPathSafety.CheckAncestors(file) is not { } attributes || (attributes & FileAttributes.Directory) != 0) continue;
                using var input = File.OpenRead(file);
                using var image = input.Length is > 0 and <= 16_777_216 ? SkiaSharp.SKCodec.Create(input) : null;
                if (image is not null && image.EncodedFormat == expected &&
                    (long)image.Info.Width * image.Info.Height is > 0 and <= 16_000_000)
                    inputs.Add(new(DownloadArtifactKind.Thumbnail, extension, file,
                        Qualifier: intent.AllThumbnails ? $"thumbnail-{++count:D2}" : null));
            }
            if (count < candidates.Length && intent.AllThumbnails ||
                !intent.AllThumbnails && !inputs.Any(input => input.Kind == DownloadArtifactKind.Thumbnail))
                inputs.Add(new(DownloadArtifactKind.Thumbnail, extension, null));
            else if (candidates.Length == 0) inputs.Add(new(DownloadArtifactKind.Thumbnail, extension, null));
        }
        if (intent.Shortcut)
        {
            string? file = null;
            if (CanonicalSource(item.SourceUrl) is { } url)
            {
                file = Path.Combine(workspace, "source.url");
                await File.WriteAllTextAsync(file, "[InternetShortcut]\r\nURL=" + url + "\r\n", token).ConfigureAwait(false);
            }
            inputs.Add(new(DownloadArtifactKind.InternetShortcut, "url", file));
        }
        return inputs;
    }

    internal static string PublicJson(DownloadQueueItem item, VideoMetadata? metadata, PublicComments? comments = null) =>
        JsonSerializer.Serialize(new PublicVideoJson(PublicText(item.VideoId), PublicText(item.Title),
            PublicText(metadata?.Uploader), PublicText(item.Channel), PublicText(metadata?.UploadDate),
            item.DurationSeconds is { } duration && double.IsFinite(duration) ? duration : null,
            PublicText(item.PlaylistTitle), item.PlaylistIndex, CanonicalSource(item.SourceUrl), comments), JsonDefaults.Options);

    private sealed record PublicVideoJson(string? Id, string? Title, string? Uploader, string? Channel,
        [property: System.Text.Json.Serialization.JsonPropertyName("upload_date")] string? UploadDate, double? Duration,
        [property: System.Text.Json.Serialization.JsonPropertyName("playlist_title")] string? PlaylistTitle,
        [property: System.Text.Json.Serialization.JsonPropertyName("playlist_index")] int? PlaylistIndex,
        [property: System.Text.Json.Serialization.JsonPropertyName("webpage_url")] string? WebpageUrl,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        PublicComments? Comments);

    internal static string? PublicText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var maximum = Math.Min(value.Length, 16_384);
        if (maximum < value.Length && char.IsHighSurrogate(value[maximum - 1])) maximum--;
        value = value[..maximum];
        return PrivatePath().Replace(UrlOrCredential().Replace(LogSanitizer.Redact(value), "[redacted]"), "[redacted]");
    }

    internal static string? CanonicalSource(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        var id = uri.Host.ToLowerInvariant() switch
        {
            "youtu.be" => uri.AbsolutePath.Trim('/'),
            "www.youtube.com" or "youtube.com" when uri.AbsolutePath == "/watch" =>
                uri.Query.TrimStart('?').Split('&').FirstOrDefault(part => part.StartsWith("v=", StringComparison.Ordinal))?[2..],
            _ => null
        };
        return id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? "https://www.youtube.com/watch?v=" + id : null;
    }

    private static string? FramesPerSecond(string? value)
    {
        var parts = value?.Split('/');
        return parts is { Length: 2 } && int.TryParse(parts[0], out var top) && int.TryParse(parts[1], out var bottom) && bottom > 0
            ? ((double)top / bottom).ToString("0.###", CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"(?i)\b(?:https?://|ftp://)\S+|\b(?:cookie|authorization|password|signature|token)\s*[:=][^\r\n]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex UrlOrCredential();

    [GeneratedRegex("""(?i)(?:\b[A-Z]:[\\/]|\\\\)[^\r\n"<>]+""", RegexOptions.CultureInvariant)]
    private static partial Regex PrivatePath();
}
