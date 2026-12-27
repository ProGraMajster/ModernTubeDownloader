using System.Globalization;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal enum ExpertVideoSchema { Mtd, YtDlp }

internal sealed class ExpertVideoPreview
{
    internal ExpertVideoSchema Schema { get; }
    internal PublicVideoMetadata Fields { get; }
    internal string? SourceIssue { get; }

    internal ExpertVideoPreview(ExpertVideoSchema schema, PublicVideoMetadata fields, string? sourceIssue)
        => (Schema, Fields, SourceIssue) = (schema, fields, sourceIssue);
}

internal sealed partial class YtDlpExpertService
{
    internal const int VideoJsonBytes = 2 * LocalVideoComments.MaximumBytes;
    internal const int VideoJsonDepth = 32;
    internal const int VideoJsonTokens = 160_000;

    internal static async Task<ExpertVideoPreview> OpenVideoMetadataAsync(string file, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try { return await Task.Run(() => ReadVideoMetadata(file, limit.Token), limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("Expert.Timeout"); }
    }

    private static ExpertVideoPreview ReadVideoMetadata(string file, CancellationToken token)
    {
        var path = OrganizerPathSafety.LocalPath(file);
        using var parent = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path)!, false, "ExpertVideo.ReadFailed");
        using var handle = OrganizerPathSafety.CreateFile(path, 0x80000000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid || (File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
            throw new IOException("ExpertVideo.ReadFailed");
        using var input = new FileStream(handle, FileAccess.Read);
        if (input.Length > VideoJsonBytes) throw new InvalidDataException("ExpertVideo.Bounds");
        var data = new byte[(int)input.Length];
        for (var offset = 0; offset < data.Length; offset += 64 * 1024)
        {
            token.ThrowIfCancellationRequested();
            input.ReadExactly(data.AsSpan(offset, Math.Min(64 * 1024, data.Length - offset)));
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("ExpertVideo.Bounds");
        var json = data.AsMemory(data.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0);
        try
        {
            var scan = new Utf8JsonReader(json.Span, new JsonReaderOptions { MaxDepth = VideoJsonDepth + 1 });
            for (var count = 0; scan.Read(); count++)
            {
                if (scan.CurrentDepth >= VideoJsonDepth || count >= VideoJsonTokens)
                    throw new InvalidDataException("ExpertVideo.Bounds");
                if ((count & 1023) == 0) token.ThrowIfCancellationRequested();
            }
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = VideoJsonDepth, AllowDuplicateProperties = false });
            token.ThrowIfCancellationRequested();
            return ReviewVideoMetadata(document.RootElement);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or DecoderFallbackException)
        { throw new InvalidDataException("ExpertVideo.InvalidJson"); }
    }

    private static ExpertVideoPreview ReviewVideoMetadata(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("ExpertVideo.Schema");
        var type = PublicVideoMetadata.ReadString(root, "_type");
        if (type is "playlist" or "multi_video" || root.TryGetProperty("entries", out _))
            throw new InvalidDataException("ExpertVideo.Playlist");
        var native = root.TryGetProperty("extractor_key", out _) || root.TryGetProperty("extractor", out _) ||
            root.TryGetProperty("_version", out _) || root.TryGetProperty("formats", out _) || root.TryGetProperty("_type", out _);
        if (native && (type is not (null or "video") ||
            PublicVideoMetadata.ReadString(root, "extractor_key") is null &&
                !(type == "video" && PublicVideoMetadata.ReadString(root, "extractor") is { Length: > 0 } &&
                  PublicVideoMetadata.ReadString(root, "id") is { Length: > 0 } && PublicVideoMetadata.ReadString(root, "title") is { Length: > 0 })) ||
            !native && (!root.TryGetProperty("title", out _) ||
                !(root.TryGetProperty("id", out _) || root.TryGetProperty("channel", out _) || root.TryGetProperty("uploader", out _))))
            throw new InvalidDataException("ExpertVideo.Schema");

        var (url, reason) = ReviewShortcutSource(root, native);
        var fields = PublicVideoMetadata.FromJson(root, url);
        if (fields is { Id: null, Title: null, Uploader: null, Channel: null, UploadDate: null, Duration: null })
            throw new InvalidDataException("ExpertVideo.Incomplete");
        return new(native ? ExpertVideoSchema.YtDlp : ExpertVideoSchema.Mtd, fields with
        {
            Id = DisplayField(fields.Id, 128),
            Title = DisplayField(fields.Title, 512),
            Uploader = DisplayField(fields.Uploader, 256),
            Channel = DisplayField(fields.Channel, 256),
            UploadDate = DateOnly.TryParseExact(fields.UploadDate, "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _) ? fields.UploadDate : null,
            Duration = fields.Duration is >= 0 and < 86_400_000 ? fields.Duration : null,
            PlaylistTitle = null,
            PlaylistIndex = null
        }, reason);
    }

    private static (string? Url, string? Issue) ReviewShortcutSource(JsonElement root, bool native)
    {
        var id = PublicVideoMetadata.ReadString(root, "id");
        var page = PublicVideoMetadata.ReadString(root, "webpage_url");
        if (id is null || page is null) return (null, "ExpertVideo.Incomplete");
        if (!LocalVodSearch.IsYoutubeUrl(page, id)) return (null, "ExpertVideo.Identity");
        if (native &&
            (!string.Equals(PublicVideoMetadata.ReadString(root, "extractor_key"), "Youtube", StringComparison.OrdinalIgnoreCase) ||
             root.TryGetProperty("extractor", out _) &&
             !string.Equals(PublicVideoMetadata.ReadString(root, "extractor"), "youtube", StringComparison.OrdinalIgnoreCase)))
            return (null, "ExpertVideo.Identity");
        if ((native || root.TryGetProperty("availability", out _)) && PublicVideoMetadata.ReadString(root, "availability") != "public" ||
            !PublicVideoMetadata.IsVideoOrUnspecified(root))
            return (null, "ExpertVideo.Availability");
        return (LocalVodSearch.YoutubeUrl(id), null);
    }

    private static string? DisplayField(string? value, int characters)
    {
        if (value is null) return null;
        var text = new StringBuilder(Math.Min(characters, value.Length));
        foreach (var rune in value.EnumerateRunes())
        {
            if (text.Length + rune.Utf16SequenceLength > characters) break;
            text.Append(Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? " " : rune.ToString());
        }
        var display = text.ToString().Trim();
        return display.Length == 0 ? null : display;
    }
}
