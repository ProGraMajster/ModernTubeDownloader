using System.Globalization;
using System.Text.RegularExpressions;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpPostprocessIntent(bool? EmbedMetadata = null, bool? EmbedCover = null, bool? EmbedChapters = null,
    bool? SplitChapters = null, string? ChapterSelection = null, string? RemoveChapters = null, bool? ForceKeyframes = null,
    string? TagValues = null, string? TagMappings = null, string? TagReplacements = null,
    bool DisableSponsorBlock = false, string? SponsorChapterTitle = null);

public static partial class YtDlpPostprocessPolicy
{
    private static readonly HashSet<string> metadataFields = new(StringComparer.Ordinal)
        { "title", "artist", "album", "track", "date", "language", "description", "genre", "comment" };
    private static readonly HashSet<string> sourceFields = new(StringComparer.Ordinal)
        { "title", "uploader", "channel", "upload_date", "id", "description", "language", "playlist_title", "playlist_index" };

    public static bool OwnsOption(string name) => name is "--embed-metadata" or "--no-embed-metadata" or
        "--embed-thumbnail" or "--no-embed-thumbnail" or "--embed-chapters" or "--no-embed-chapters" or
        "--split-chapters" or "--no-split-chapters" or "--remove-chapters" or "--no-remove-chapters" or
        "--force-keyframes-at-cuts" or "--no-force-keyframes-at-cuts" or "--parse-metadata" or "--replace-in-metadata" or
        "--sponsorblock-chapter-title" or "--no-sponsorblock" or "--sponsorblock-api" or "--embed-info-json" or
        "--download-sections" or "--post-overwrites" or "--no-post-overwrites" or "--fixup";

    public static YtDlpPostprocessIntent? Freeze(YtDlpPostprocessIntent? intent)
    {
        if (intent is null || intent == new YtDlpPostprocessIntent()) return null;
        Entries(intent.TagValues, '=', 2, fields => metadataFields.Contains(fields[0]) && fields[1].Length > 0);
        Entries(intent.TagMappings, '>', 2, fields => sourceFields.Contains(fields[0]) && metadataFields.Contains(fields[1]));
        Entries(intent.TagReplacements, '|', 3, fields => metadataFields.Contains(fields[0]) && fields[1].Length > 0);
        if (intent.EmbedMetadata != true && (intent.TagValues is not null || intent.TagMappings is not null || intent.TagReplacements is not null))
            throw new ArgumentException("PostOptions.MetadataRequired");
        if (intent.ChapterSelection is not null && intent.SplitChapters != true)
            throw new ArgumentException("PostOptions.ChapterConflict");
        SelectChapters(intent.ChapterSelection);
        RemovalIntervals(intent.RemoveChapters);
        if (intent.SponsorChapterTitle is { } title && (title.Length is 0 or > 96 || title.Any(char.IsControl) ||
            SponsorField().Replace(title, "X").Contains('%') || PrivateValue().IsMatch(title) || intent.DisableSponsorBlock))
            throw new ArgumentException("PostOptions.SponsorTitle");
        return intent;
    }

    public static void ValidateJob(YtDlpMediaIntent? media, MediaTimeRange? range, SubtitleOptions? subtitles, SponsorBlockOptions? sponsor)
    {
        if (media?.KeepVideo is not null && (range?.Mode == MediaRangeMode.Custom || subtitles?.Enabled == true ||
            sponsor?.Mode is not (null or SponsorBlockMode.Off)))
            throw new ArgumentException("MediaOptions.KeepVideoScope");
        if (media?.Workflow?.Streams?.Multiple == true && (range?.Mode == MediaRangeMode.Custom || sponsor?.Mode == SponsorBlockMode.Remove))
            throw new ArgumentException("MediaOptions.StreamTopology");
        if (media?.Postprocess is not { } post) return;
        var target = media.Recode ?? media.Remux ?? media.Merge;
        if (post is { EmbedMetadata: true } or { EmbedChapters: true } or { EmbedCover: true } &&
            target is YtDlpMediaContainer.Avi or YtDlpMediaContainer.Flv or YtDlpMediaContainer.Webm ||
            post.EmbedCover == true && (target == YtDlpMediaContainer.Mkv ||
                media.Audio is not (null or YtDlpAudioFormat.Mp3 or YtDlpAudioFormat.M4a)))
            throw new ArgumentException("PostOptions.ContainerUnsupported");
        var removing = post.RemoveChapters is not (null or "off");
        var cuts = range?.Mode == MediaRangeMode.Custom || removing;
        if (post.SplitChapters == true && (media.Output is null || media.Audio is not null || media.Remux is not null ||
            cuts || subtitles?.Enabled == true || sponsor?.Mode == SponsorBlockMode.Remove))
            throw new ArgumentException("PostOptions.ChapterConflict");
        if (post.EmbedChapters == true && cuts || removing &&
            (range?.Mode == MediaRangeMode.Custom || subtitles?.Enabled == true || media.Remux is not null ||
                media.Audio is not null || target is not (null or YtDlpMediaContainer.Mp4) || sponsor?.Mode == SponsorBlockMode.Remove))
            throw new ArgumentException("PostOptions.ChapterConflict");
        if (removing && post.ForceKeyframes != true)
            throw new ArgumentException("PostOptions.RemovalRequiresRecode");
        if (post.ForceKeyframes == true && (!cuts && sponsor?.Mode != SponsorBlockMode.Remove || media.Remux is not null))
            throw new ArgumentException("PostOptions.KeyframeConflict");
        if (post.SponsorChapterTitle is not null && sponsor?.Mode != SponsorBlockMode.Mark)
            throw new ArgumentException("PostOptions.SponsorTitle");
    }

    public static SponsorBlockOptions? ResolveSponsorBlock(YtDlpMediaIntent? media, SponsorBlockOptions? sponsor) =>
        media?.Postprocess?.DisableSponsorBlock == true ? new() : sponsor;

    public static IReadOnlyDictionary<string, string> ApplyTags(YtDlpPostprocessIntent intent, IReadOnlyDictionary<string, string?> source)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, field) in new[] { ("title", "title"), ("artist", "uploader"), ("date", "upload_date"),
                     ("language", "language"), ("description", "description") })
            if (source.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value)) tags[key] = value;
        foreach (var fields in Entries(intent.TagValues, '=', 2, row => metadataFields.Contains(row[0]) && row[1].Length > 0))
            tags[fields[0]] = fields[1];
        foreach (var fields in Entries(intent.TagMappings, '>', 2, row => sourceFields.Contains(row[0]) && metadataFields.Contains(row[1])))
            if (source.TryGetValue(fields[0], out var value) && !string.IsNullOrWhiteSpace(value)) tags[fields[1]] = value;
        foreach (var fields in Entries(intent.TagReplacements, '|', 3, row => metadataFields.Contains(row[0]) && row[1].Length > 0))
            if (tags.TryGetValue(fields[0], out var value)) tags[fields[0]] = value.Replace(fields[1], fields[2], StringComparison.Ordinal);
        return tags;
    }

    public static int[] SelectChapters(string? selection)
    {
        if (selection is null) return [];
        var selected = new SortedSet<int>();
        var entries = selection.Split(',', StringSplitOptions.TrimEntries);
        if (entries.Length > 16) throw new ArgumentException("PostOptions.InvalidChapters");
        foreach (var entry in entries)
        {
            var pair = entry.Split('-', 2);
            if (!int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out var begin) || begin is < 1 or > 64)
                throw new ArgumentException("PostOptions.InvalidChapters");
            var end = begin;
            if (pair.Length == 2 && (!int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < begin || end > 64))
                throw new ArgumentException("PostOptions.InvalidChapters");
            selected.UnionWith(Enumerable.Range(begin, end - begin + 1));
        }
        if (selected.Count > 16) throw new ArgumentException("PostOptions.InvalidChapters");
        return [.. selected];
    }

    public static (decimal Start, decimal End)[] RemovalIntervals(string? program)
    {
        if (program is null or "off") return [];
        var ranges = program.Split(';', StringSplitOptions.TrimEntries);
        if (ranges.Length > 8) throw new ArgumentException("PostOptions.InvalidChapters");
        return ranges.Select(range =>
        {
            var pair = range.Split('-', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !Seconds(pair[0], out var begin) || !Seconds(pair[1], out var end) ||
                begin < 0 || end <= begin || end > 86_400)
                throw new ArgumentException("PostOptions.InvalidChapters");
            return (begin, end);
        }).ToArray();
    }

    private static bool Seconds(string text, out decimal seconds) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds);

    private static string[][] Entries(string? text, char delimiter, int count, Func<string[], bool> valid)
    {
        if (text is null) return [];
        if (text.Length > 2048) throw new ArgumentException("PostOptions.InvalidTags");
        var rows = text.Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(delimiter, count, StringSplitOptions.TrimEntries)).ToArray();
        if (rows.Length is < 1 or > 8 || rows.Any(row => row.Length != count || row.Any(value =>
            value.Length > 320 || value.Any(char.IsControl) || PrivateValue().IsMatch(value)) || !valid(row)))
            throw new ArgumentException("PostOptions.InvalidTags");
        return rows;
    }

    [GeneratedRegex(@"%\((?:category|name)\)s", RegexOptions.CultureInvariant)]
    private static partial Regex SponsorField();

    [GeneratedRegex(@"(?i)\b(?:https?://|ftp://)|\b(?:cookie|authorization|password|signature|token)\s*[:=]",
        RegexOptions.CultureInvariant)]
    private static partial Regex PrivateValue();
}
