using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpThumbnailFormat { Png, Webp }

public enum YtDlpCommentOrder { Default, Top, New }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record YtDlpCommentOptions([property: JsonRequired] YtDlpCommentOrder Order,
    [property: JsonRequired] int Total, [property: JsonRequired] int RepliesPerThread)
{
    public const int MaximumTotal = 100;
    public const int MaximumReplies = 5;
    public static YtDlpCommentOptions Defaults { get; } = new(YtDlpCommentOrder.Default, MaximumTotal, MaximumReplies);

    public void Validate()
    {
        if (!Enum.IsDefined(Order) || Total is < 1 or > MaximumTotal || RepliesPerThread is < 0 or > MaximumReplies)
            throw new ArgumentException("CommentOptions.Invalid");
    }
}

public sealed record YtDlpOutputIntent(string Template = "%(title)s [%(id)s].%(ext)s", string Placeholder = "NA",
    bool RestrictNames = false, int SegmentLength = 100, bool PreserveMtime = false,
    bool? Description = null, bool? Metadata = null, bool? Thumbnail = null, bool Shortcut = false, bool AllThumbnails = false,
    YtDlpThumbnailFormat? ThumbnailFormat = null, bool? PlaylistMetafiles = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Comments { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public YtDlpCommentOptions? CommentOptions { get; init; }

    public string ThumbnailExtension() => ThumbnailFormat switch
    {
        YtDlpThumbnailFormat.Png => "png",
        YtDlpThumbnailFormat.Webp => "webp",
        _ => "jpg"
    };
}

public enum DownloadArtifactKind { PrimaryMedia, AdditionalMedia, AudioTrack, Subtitle, Thumbnail, Metadata, Description, Chapter, InternetShortcut, Intermediate, Recovery }
public enum DownloadArtifactState { Verified, Staged, Published, OptionalMissing }

public sealed record DownloadArtifactMediaProbe(string Container, string VideoCodec, string AudioCodec, double DurationSeconds)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SponsorResult { get; init; }
}

public sealed record DownloadArtifact(Guid Id, Guid JobId, DownloadArtifactKind Kind, string Format, bool Required,
    DownloadArtifactState State, string? Path, long? Bytes = null, string? Sha256 = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DownloadArtifactMediaProbe? MediaProbe { get; init; }
}

public static partial class YtDlpOutputPolicy
{
    public static IReadOnlyList<string> Fields { get; } = Array.AsReadOnly(new[] { "title", "id", "uploader", "channel",
        "upload_date", "playlist_title", "playlist_index", "height", "width", "vcodec", "acodec", "fps", "ext" });
    private const string InvalidChars = "<>:\"/\\|?*";

    public static YtDlpOutputIntent Freeze(YtDlpOutputIntent intent)
    {
        if (intent.Comments == true && intent.Metadata != true)
            throw new ArgumentException("Comments.RequiresJson");
        if (intent.CommentOptions is { } options)
        {
            if (intent.Comments != true) throw new ArgumentException("CommentOptions.Invalid");
            options.Validate();
        }
        if (intent.ThumbnailFormat is { } format && (!Enum.IsDefined(format) || !intent.AllThumbnails && intent.Thumbnail != true))
            throw new ArgumentException("OutputOptions.ThumbnailFormatRequiresOutput");
        if (intent.Template is null || intent.Template.Length is 0 or > 240 ||
            intent.Placeholder is null || intent.Placeholder.Length is 0 or > 24 || intent.Placeholder.Any(Unsafe) ||
            intent.SegmentLength is < 24 or > 160 || intent.AllThumbnails && intent.Thumbnail == false)
            throw new ArgumentException("OutputOptions.InvalidTemplate");
        var segments = intent.Template.Split('/');
        if (segments.Length > 4 || !segments[^1].EndsWith(".%(ext)s", StringComparison.Ordinal))
            throw new ArgumentException("OutputOptions.InvalidTemplate");
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var fields = FieldPattern().Matches(segment);
            if (segment is "" or "." or ".." || segment.StartsWith(' ') || segment.EndsWith(' ') || segment.EndsWith('.') ||
                FieldPattern().Replace(segment, "X").Any(c => Unsafe(c) || c == '%') ||
                fields.Any(field => !Fields.Contains(field.Groups[1].Value)) ||
                fields.Count(field => field.Groups[1].Value == "ext") != (index == segments.Length - 1 ? 1 : 0))
                throw new ArgumentException("OutputOptions.InvalidTemplate");
        }
        return intent;
    }

    public static string Render(YtDlpOutputIntent intent, IReadOnlyDictionary<string, string?> values, string extension)
    {
        Freeze(intent);
        if (extension.Length is 0 or > 12 || !extension.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("OutputOptions.InvalidTemplate");
        var segments = intent.Template[..^".%(ext)s".Length].Split('/');
        for (var index = 0; index < segments.Length; index++)
        {
            var resolved = FieldPattern().Replace(segments[index], match =>
                values.TryGetValue(match.Groups[1].Value, out var value) && !string.IsNullOrWhiteSpace(value)
                    ? value[..Math.Min(value.Length, 1024)] : intent.Placeholder);
            var normalized = new StringBuilder(resolved.Length);
            foreach (var rune in resolved.EnumerateRunes()) normalized.Append(rune.ToString());
            var cleaned = new string(normalized.ToString().Normalize().Select(c => Unsafe(c) || intent.RestrictNames &&
                !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
            var length = Math.Min(intent.SegmentLength, cleaned.Length);
            if (length > 0 && char.IsHighSurrogate(cleaned[length - 1])) length--;
            cleaned = cleaned[..length].TrimEnd('.', ' ');
            if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..") cleaned = "download";
            if (Reserved().IsMatch(cleaned.Split('.')[0].TrimEnd(' '))) cleaned = "_" + cleaned;
            segments[index] = cleaned;
        }
        return string.Join('/', segments) + "." + extension.ToLowerInvariant();
    }

    private static bool Unsafe(char value) => InvalidChars.Contains(value) || char.IsControl(value) ||
        char.GetUnicodeCategory(value) == System.Globalization.UnicodeCategory.Format;

    [GeneratedRegex(@"%\(([a-z_]+)\)s", RegexOptions.CultureInvariant)]
    private static partial Regex FieldPattern();
    [GeneratedRegex(@"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Reserved();
}
