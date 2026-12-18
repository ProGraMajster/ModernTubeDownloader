using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpFormatMode { Mtd, FormatId, Native }
public enum YtDlpAudioFormat { Best, Mp3, M4a, Aac, Opus, Flac, Wav, Vorbis, Alac }
public enum YtDlpWorkingAudioMode { Rebuild, ReuseVerified }
public enum YtDlpMediaContainer { Mp4, Mkv, Webm, Mov, Avi, Flv }

public sealed record YtDlpMediaIntent(YtDlpFormatMode Mode = YtDlpFormatMode.Mtd, string? Format = null,
    string? SortProgram = null, bool? ForceSort = null, bool? PreferFree = null,
    YtDlpMediaContainer? Merge = null, YtDlpMediaContainer? Remux = null,
    YtDlpAudioFormat? Audio = null, string? AudioQuality = null, YtDlpMediaContainer? Recode = null,
    YtDlpOutputIntent? Output = null, YtDlpPostprocessIntent? Postprocess = null, YtDlpWorkflowIntent? Workflow = null)
{
    public static YtDlpMediaIntent Default { get; } = new();
    public bool? KeepVideo { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public YtDlpWorkingAudioMode? WorkingAudio { get; init; }
}

public static partial class YtDlpMediaPolicy
{
    public const string Id = "mtd-windows-media-v1";
    private const string CompleteMp4 = "b[ext=mp4][protocol=https]/b[ext=mp4][protocol=http]";
    public static YtDlpOptionCatalog Catalog => YtDlpOptionCatalog.ReviewedLegacy;
    private static readonly ImmutableHashSet<YtDlpOperation> contexts = [YtDlpOperation.Vod];
    private static readonly ImmutableDictionary<string, YtDlpOptionPolicy> options =
        new Dictionary<string, YtDlpOptionPolicy>(StringComparer.Ordinal)
        {
            ["--format"] = TextPolicy(),
            ["--video-multistreams"] = FlagPolicy("multiple-video"), ["--no-video-multistreams"] = FlagPolicy("multiple-video"),
            ["--audio-multistreams"] = FlagPolicy("multiple-audio"), ["--no-audio-multistreams"] = FlagPolicy("multiple-audio"),
            ["--check-formats"] = FlagPolicy("availability"), ["--no-check-formats"] = FlagPolicy("availability"),
            ["--fixup"] = TextPolicy(YtDlpToolRequirement.Ffmpeg),
            ["--allow-dynamic-mpd"] = FlagPolicy("dynamic-dash"), ["--ignore-dynamic-mpd"] = FlagPolicy("dynamic-dash"),
            ["--hls-split-discontinuity"] = FlagPolicy("split-hls"), ["--no-hls-split-discontinuity"] = FlagPolicy("split-hls"),
            ["--format-sort"] = new([YtDlpArgumentKind.Text], contexts, Repeatable: true),
            ["--format-sort-reset"] = new([], contexts, Repeatable: true),
            ["--format-sort-force"] = new([], contexts, ChoiceGroup: "force"),
            ["--no-format-sort-force"] = new([], contexts, ChoiceGroup: "force"),
            ["--prefer-free-formats"] = new([], contexts, ChoiceGroup: "free"),
            ["--no-prefer-free-formats"] = new([], contexts, ChoiceGroup: "free"),
            ["--merge-output-format"] = TextPolicy(YtDlpToolRequirement.Ffmpeg),
            ["--remux-video"] = TextPolicy(YtDlpToolRequirement.Ffmpeg),
            ["--recode-video"] = TextPolicy(YtDlpToolRequirement.Ffmpeg),
            ["--extract-audio"] = new([], contexts, RequiredTools: YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe),
            ["--audio-format"] = new([YtDlpArgumentKind.Text], contexts, RequiresAny: ["--extract-audio"]),
            ["--audio-quality"] = new([YtDlpArgumentKind.Text], contexts, RequiresAny: ["--extract-audio"]),
            ["--keep-video"] = KeepVideoPolicy(), ["--no-keep-video"] = KeepVideoPolicy(),
            ["--mtime"] = new([], contexts, ChoiceGroup: "mtime"),
            ["--no-mtime"] = new([], contexts, ChoiceGroup: "mtime"),
            ["--write-thumbnail"] = new([], contexts, ChoiceGroup: "thumbnail"),
            ["--no-write-thumbnail"] = new([], contexts, ChoiceGroup: "thumbnail"),
            ["--write-all-thumbnails"] = new([], contexts, ChoiceGroup: "thumbnail"),
            ["--convert-thumbnails"] = new([YtDlpArgumentKind.Text], contexts,
                RequiredTools: YtDlpToolRequirement.Ffmpeg, RequiresAny: ["--write-thumbnail", "--write-all-thumbnails"]),
            ["--force-keyframes-at-cuts"] = new([], contexts, ChoiceGroup: "keyframes"),
            ["--no-force-keyframes-at-cuts"] = new([], contexts, ChoiceGroup: "keyframes"),
            ["--no-sponsorblock"] = new([], contexts),
            ["--sponsorblock-chapter-title"] = TextPolicy(),
            ["--concurrent-fragments"] = TextPolicy(), ["--limit-rate"] = TextPolicy(), ["--throttled-rate"] = TextPolicy(),
            ["--retries"] = TextPolicy(), ["--file-access-retries"] = TextPolicy(), ["--fragment-retries"] = TextPolicy(),
            ["--retry-sleep"] = new([YtDlpArgumentKind.Text], contexts, Repeatable: true), ["--buffer-size"] = TextPolicy(),
            ["--http-chunk-size"] = TextPolicy(),
            ["--resize-buffer"] = FlagPolicy("resize"), ["--no-resize-buffer"] = FlagPolicy("resize"),
            ["--skip-unavailable-fragments"] = FlagPolicy("missing"), ["--abort-on-unavailable-fragments"] = FlagPolicy("missing"),
            ["--keep-fragments"] = FlagPolicy("keep"), ["--no-keep-fragments"] = FlagPolicy("keep"),
            ["--continue"] = FlagPolicy("continue"), ["--no-continue"] = FlagPolicy("continue"),
            ["--part"] = FlagPolicy("part"), ["--no-part"] = FlagPolicy("part"),
            ["--hls-use-mpegts"] = FlagPolicy("hls-ts"), ["--no-hls-use-mpegts"] = FlagPolicy("hls-ts")
        }.ToImmutableDictionary(StringComparer.Ordinal);

    public static IReadOnlySet<string> OptionNames { get; } = options.Keys.ToFrozenSet(StringComparer.Ordinal);
    public static bool OwnsLegacyOption(string name) => OptionNames.Contains(name) && !OwnsOutputOption(name) &&
        !YtDlpPostprocessPolicy.OwnsOption(name) && !YtDlpTransferPolicy.OwnsOption(name) && !YtDlpScopedMediaIntent.OwnsOption(name) || name is
        "--video-multistreams" or "--no-video-multistreams" or "--audio-multistreams" or
        "--no-audio-multistreams" or "--check-formats" or "--check-all-formats" or "--no-check-formats" or
        "--keep-video" or "--no-keep-video";

    public static bool OwnsOutputOption(string name) => name is "--mtime" or "--no-mtime" or
        "--output" or "--paths" or "--output-na-placeholder" or "--restrict-filenames" or "--no-restrict-filenames" or
        "--windows-filenames" or "--no-windows-filenames" or "--trim-filenames" or "--write-playlist-metafiles" or "--no-write-playlist-metafiles" or
        "--write-description" or "--no-write-description" or
        "--write-info-json" or "--no-write-info-json" or "--clean-info-json" or "--no-clean-info-json" or
        "--write-thumbnail" or "--no-write-thumbnail" or "--write-all-thumbnails" or "--convert-thumbnails" or
        "--write-link" or "--write-url-link" or "--write-webloc-link" or "--write-desktop-link" or "--write-comments" or "--no-write-comments";

    public static YtDlpMediaIntent? Freeze(YtDlpMediaIntent? intent)
    {
        if (intent is null) return null;
        var format = BlankToNull(intent.Format);
        var sorting = BlankToNull(intent.SortProgram);
        var quality = BlankToNull(intent.AudioQuality)?.ToUpperInvariant();
        if (!Enum.IsDefined(intent.Mode) || !Defined(intent.Merge) || !Defined(intent.Remux) || !Defined(intent.Audio) || !Defined(intent.Recode))
            throw new ArgumentException("MediaOptions.InvalidChoice");
        if (intent.Mode switch
            {
                YtDlpFormatMode.Mtd => format is not null,
                YtDlpFormatMode.FormatId => format is null or { Length: > 80 } || !FormatId().IsMatch(format),
                _ => format is null or { Length: > 240 } ||
                    !(intent.Workflow?.Streams?.Multiple == true ? MultiSelection().IsMatch(format) : Selection().IsMatch(format)) ||
                    format.Split('/', '+').Any(term => term.Split('[', 2)[0].TrimEnd('*') is "all" or "mergeall")
            }) throw new ArgumentException("MediaOptions.InvalidFormat");
        if (intent.Mode != YtDlpFormatMode.Native && (sorting is not null || intent.ForceSort is not null || intent.PreferFree is not null))
            throw new ArgumentException("MediaOptions.SortRequiresNative");
        if (sorting is { Length: > 320 } || sorting is not null &&
            sorting.Split(';', StringSplitOptions.TrimEntries).Any(part => part != "reset" &&
                part.Split(',', StringSplitOptions.TrimEntries).Any(field => !SortField().IsMatch(field))))
            throw new ArgumentException("MediaOptions.InvalidSort");
        if (intent.Audio is null && quality is not null || intent.Audio is not null &&
            (intent.Merge is not null || intent.Remux is not null || intent.Recode is not null))
            throw new ArgumentException("MediaOptions.AudioConflict");
        if (intent.Recode is not null && (intent.Remux is not null || intent.Recode == intent.Merge))
            throw new ArgumentException("MediaOptions.RecodeConflict");
        if (quality is not null && (!Quality().IsMatch(quality) || quality.EndsWith('K') &&
                (!int.TryParse(quality.AsSpan(0, quality.Length - 1), out var rate) || rate is < 16 or > 1024)))
            throw new ArgumentException("MediaOptions.InvalidQuality");
        if (quality is not null && (intent.Audio is YtDlpAudioFormat.Flac or YtDlpAudioFormat.Alac or YtDlpAudioFormat.Wav ||
                intent.Audio == YtDlpAudioFormat.Opus && !quality.EndsWith('K')))
            throw new ArgumentException("MediaOptions.QualityForCodec");
        var normalized = intent with { Format = format, SortProgram = sorting, AudioQuality = quality,
            Postprocess = YtDlpPostprocessPolicy.Freeze(intent.Postprocess), Workflow = YtDlpWorkflowIntent.Freeze(intent.Workflow) };
        if (intent.KeepVideo is not null && (intent.Audio != YtDlpAudioFormat.M4a ||
            intent.Mode != YtDlpFormatMode.Native || format != "b" || normalized.Postprocess is not null ||
            normalized.Workflow is { Transfer: not null } or { Streams: not null } or { ScopedMedia: not null }))
            throw new ArgumentException("MediaOptions.KeepVideoScope");
        if (intent.WorkingAudio is not null && (!Defined(intent.WorkingAudio) || intent.KeepVideo != true ||
            quality is not null || sorting is not null || intent.ForceSort is not null || intent.PreferFree is not null ||
            normalized.Workflow is { } workflow && workflow != new YtDlpWorkflowIntent(Archive: workflow.Archive) ||
            intent.Output is { } audioOutput && (audioOutput.Thumbnail == true || audioOutput.AllThumbnails ||
                audioOutput.PlaylistMetafiles == true || audioOutput.Comments == true)))
            throw new ArgumentException("MediaOptions.WorkingAudioScope");
        if (normalized.Workflow?.Streams is { Multiple: true } topology)
        {
            if (intent.Mode != YtDlpFormatMode.Native || format is null || intent.Merge != YtDlpMediaContainer.Mkv ||
                intent.Audio is not null || intent.Remux is not null || intent.Recode is not null ||
                normalized.Postprocess?.SplitChapters == true || normalized.Postprocess?.RemoveChapters is not (null or "off"))
                throw new ArgumentException("MediaOptions.StreamTopology");
            var expected = YtDlpStreamIntent.Expected(format);
            if ((expected.Video > 1) != (topology.Video == true) || (expected.Audio > 1) != (topology.Audio == true))
                throw new ArgumentException("MediaOptions.StreamTopology");
        }
        if (normalized.Postprocess?.SplitChapters == true && (normalized.Output is null || normalized.Audio is not null ||
            normalized.Remux is not null)) throw new ArgumentException("PostOptions.ChapterConflict");
        if (intent.Postprocess?.EmbedCover == true && intent.Output is { } coverOutput &&
            (coverOutput.AllThumbnails || coverOutput.ThumbnailFormat is not null))
            throw new ArgumentException("PostOptions.CoverConflict");
        if (intent.Output is { } output) YtDlpOutputPolicy.Freeze(output);
        return normalized == YtDlpMediaIntent.Default ? null : normalized;
    }

    public static string ExactFormatSelector(string id) =>
        id.Length is > 0 and <= 80 && FormatId().IsMatch(id)
            ? $"b*[format_id={id}]" : throw new ArgumentException("MediaOptions.InvalidFormat");

    public static YtDlpOptionResolution Resolve(YtDlpMediaIntent intent, YtDlpConfigurationLevel level,
        YtDlpRuntimeIdentity runtime, YtDlpToolRequirement available, string? mtdFormat)
    {
        intent = Freeze(intent) ?? throw new ArgumentException("MediaOptions.InvalidChoice");
        if (intent.WorkingAudio is not null) intent = WorkingAudioInput(intent);
        var input = ImmutableArray.CreateBuilder<YtDlpOptionInput>();
        var selector = intent.Mode switch
        {
            YtDlpFormatMode.Mtd => mtdFormat,
            // Bare tokens such as mp4 and best are interpreted as native selectors.
            YtDlpFormatMode.FormatId => ExactFormatSelector(intent.Format!),
            // Both choices select one complete HTTP(S) MP4 containing video and audio.
            _ => intent.KeepVideo is null ? intent.Format : CompleteMp4
        };
        if (selector is not null) input.Add(Text("--format", selector));
        if (intent.Workflow?.Streams is { } topology)
        {
            AddChoice(topology.Video, "--video-multistreams", "--no-video-multistreams");
            AddChoice(topology.Audio, "--audio-multistreams", "--no-audio-multistreams");
            if (topology.Availability is { } availability)
                input.Add(Toggle(availability == YtDlpFormatAvailability.Selected ? "--check-formats" : "--no-check-formats"));
        }
        if (intent.Workflow?.ScopedMedia is { } scope)
        {
            if (scope.Fixup is { } fixup)
                input.Add(Text("--fixup", fixup == YtDlpFixup.DetectOrWarn ? "detect_or_warn" : Name(fixup)));
            AddChoice(scope.DynamicDash, "--allow-dynamic-mpd", "--ignore-dynamic-mpd");
            AddChoice(scope.SplitHls, "--hls-split-discontinuity", "--no-hls-split-discontinuity");
        }
        foreach (var step in intent.SortProgram?.Split(';', StringSplitOptions.TrimEntries) ?? [])
            input.Add(step == "reset" ? Toggle("--format-sort-reset") : Text("--format-sort", step));
        if (intent.ForceSort is { } force) input.Add(Toggle(force ? "--format-sort-force" : "--no-format-sort-force"));
        if (intent.PreferFree is { } free) input.Add(Toggle(free ? "--prefer-free-formats" : "--no-prefer-free-formats"));
        if (intent.Merge is { } merge) input.Add(Text("--merge-output-format", Name(merge)));
        if (intent.Remux is { } remux) input.Add(Text("--remux-video", Name(remux)));
        if (intent.Recode is { } recode) input.Add(Text("--recode-video", Name(recode)));
        if (intent.Audio is { } audio && intent.WorkingAudio is null)
        {
            input.Add(Toggle("--extract-audio"));
            input.Add(Text("--audio-format", Name(audio)));
            if (intent.AudioQuality is { } quality) input.Add(Text("--audio-quality", quality));
            AddChoice(intent.KeepVideo, "--keep-video", "--no-keep-video");
        }
        if (intent.Output is { } output)
            input.Add(Toggle(output.PreserveMtime ? "--mtime" : "--no-mtime"));
        if (intent.Output?.AllThumbnails == true)
        {
            input.Add(Toggle("--write-all-thumbnails"));
            input.Add(Text("--convert-thumbnails", intent.Output.ThumbnailExtension()));
        }
        else if ((intent.Postprocess?.EmbedCover == true ? true : intent.Output?.Thumbnail) is { } thumbnail)
        {
            input.Add(Toggle(thumbnail ? "--write-thumbnail" : "--no-write-thumbnail"));
            if (thumbnail) input.Add(Text("--convert-thumbnails", intent.Output?.ThumbnailExtension() ?? "jpg"));
        }
        if (intent.Postprocess is { } post)
        {
            if (post.RemoveChapters is null or "off" && post.ForceKeyframes is { } keyframes)
                input.Add(Toggle(keyframes ? "--force-keyframes-at-cuts" : "--no-force-keyframes-at-cuts"));
            if (post.DisableSponsorBlock) input.Add(Toggle("--no-sponsorblock"));
            if (post.SponsorChapterTitle is { } title) input.Add(Text("--sponsorblock-chapter-title", title));
        }
        if (intent.Workflow?.Transfer is { } transfer)
        {
            AddNumber("--concurrent-fragments", transfer.ConcurrentFragments);
            AddNumber("--limit-rate", transfer.RateBytes);
            AddNumber("--throttled-rate", transfer.ThrottledBytes);
            AddNumber("--retries", transfer.HttpRetries);
            AddNumber("--file-access-retries", transfer.FileRetries);
            AddNumber("--fragment-retries", transfer.FragmentRetries);
            AddNumber("--buffer-size", transfer.BufferBytes);
            AddNumber("--http-chunk-size", transfer.HttpChunkBytes);
            foreach (var delay in YtDlpTransferPolicy.RetryExpressions(transfer.RetrySleep)) input.Add(Text("--retry-sleep", delay));
            AddChoice(transfer.ResizeBuffer, "--resize-buffer", "--no-resize-buffer");
            AddChoice(transfer.SkipMissingFragments ?? false, "--skip-unavailable-fragments", "--abort-on-unavailable-fragments");
            AddChoice(transfer.KeepFragments, "--keep-fragments", "--no-keep-fragments");
            AddChoice(transfer.Part == false ? false : transfer.Continue, "--continue", "--no-continue");
            AddChoice(transfer.Part, "--part", "--no-part");
            AddChoice(transfer.HlsMpegTs, "--hls-use-mpegts", "--no-hls-use-mpegts");
        }
        var values = input.ToImmutable();
        var profile = new YtDlpCapabilityProfile(ExecutionTarget.Local, Catalog.Identity, runtime, available, options);
        return YtDlpOptionResolver.Resolve(Catalog, profile, runtime, ExecutionTarget.Local,
            YtDlpOperationContract.For(YtDlpOperation.Vod, requiresFfmpeg: true),
            At(YtDlpConfigurationLevel.Defaults), At(YtDlpConfigurationLevel.Global),
            At(YtDlpConfigurationLevel.Preset), At(YtDlpConfigurationLevel.Job));

        ImmutableArray<YtDlpOptionInput> At(YtDlpConfigurationLevel source) => source == level ? values : [];

        void AddNumber(string name, long? number)
        {
            if (number is { } value) input.Add(Text(name, value.ToString(CultureInfo.InvariantCulture)));
        }

        void AddChoice(bool? choice, string positive, string negative)
        {
            if (choice is { } enabled) input.Add(Toggle(enabled ? positive : negative));
        }
    }

    public static YtDlpMediaIntent WorkingAudioInput(YtDlpMediaIntent intent) => intent with
    {
        Output = new("source.%(ext)s", PreserveMtime: intent.Output?.PreserveMtime == true),
        Workflow = null
    };

    public static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    private static bool Defined<T>(T? value) where T : struct, Enum => value is null || Enum.IsDefined(value.Value);
    private static string? BlankToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static YtDlpOptionPolicy TextPolicy(YtDlpToolRequirement tools = YtDlpToolRequirement.None) =>
        new([YtDlpArgumentKind.Text], contexts, RequiredTools: tools);
    private static YtDlpOptionPolicy FlagPolicy(string group) => new([], contexts, ChoiceGroup: group);
    private static YtDlpOptionPolicy KeepVideoPolicy() => new([], contexts, ChoiceGroup: "keep-video",
        RequiredTools: YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe, RequiresAny: ["--extract-audio"]);
    private static YtDlpOptionInput Text(string spelling, string value) => new(spelling, [new YtDlpArgument.Text(value)]);
    private static YtDlpOptionInput Toggle(string spelling) => new(spelling, []);

    private const string Term = @"[a-zA-Z0-9][a-zA-Z0-9._-]*\*?(?:\[(?:(?:height|width|fps|tbr|abr|vbr)(?:<=|>=|=|<|>)[0-9]{1,6}(?:\.[0-9]{1,3})?|(?:vcodec|acodec|ext|language|dynamic_range)(?:=|!=|\^=)[a-zA-Z0-9._-]{1,30})\])*";
    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9._-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormatId();
    [GeneratedRegex(@"\A" + Term + "(?:\\+" + Term + ")?(?:/" + Term + "(?:\\+" + Term + ")?)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Selection();
    [GeneratedRegex(@"\A" + Term + @"(?:\+" + Term + @"){1,7}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSelection();
    [GeneratedRegex(@"\A\+?(?:res|width|height|fps|br|tbr|vbr|abr|asr|channels|vcodec|acodec|codec|hdr|lang|quality|ext|vext|aext|size|filesize|fs_approx|proto|source|id|hasvid|hasaud|ie_pref)(?:[:~][a-zA-Z0-9._-]{1,20})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SortField();
    [GeneratedRegex(@"\A(?:[0-9](?:\.[0-9]{1,2})?|10(?:\.0{1,2})?|[0-9]{2,4}K)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Quality();
}
