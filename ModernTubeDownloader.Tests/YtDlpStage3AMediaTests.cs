using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed class YtDlpStage3AMediaTests
{
    private static readonly YtDlpRuntimeIdentity runtime = new(YtDlpSubtitlePolicy.Version,
        "windows-x64-official", YtDlpSubtitlePolicy.WindowsX64Sha256);
    private const YtDlpToolRequirement tools = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript |
        YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe;

    [Fact]
    public void SortCallsStayOrderedAndNativeChoiceDoesNotEmitTheMtdId()
    {
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "bv*[height<=720]+ba[language=pl]/b",
            "res,fps; reset; +res,hdr:12; abr", ForceSort: false, PreferFree: true, Merge: YtDlpMediaContainer.Mkv);
        var effective = YtDlpMediaPolicy.Resolve(intent, YtDlpConfigurationLevel.Preset, runtime, tools, "MTD-ID").Snapshot!;
        Assert.All(effective.Options, value => Assert.Equal(YtDlpConfigurationLevel.Preset, value.Level));
        Assert.Equal(new[] { "--format", "--format-sort", "--format-sort-reset", "--format-sort", "--format-sort",
            "--no-format-sort-force", "--prefer-free-formats", "--merge-output-format" }, effective.Options.Select(option => option.Name));
        var argv = YtDlpInvocationComposer.MediaArguments(new(intent, YtDlpConfigurationLevel.Preset, "MTD-ID"),
            new(runtime, YtDlpReviewStatus.Reviewed, YtDlpMediaPolicy.OptionNames), tools);
        Assert.DoesNotContain("MTD-ID", argv);
        Assert.Equal(intent.Format, argv[1]);
        Assert.DoesNotContain("language=pl", effective.RedactedPreview());
    }

    [Theory]
    [InlineData("all")]
    [InlineData("b,ba")]
    [InlineData("b[filename^=C:/]")]
    [InlineData("bv*+ba+ba")]
    [InlineData("--config-locations")]
    public void UnreviewedOrMultiOutputExpressionsAreRejected(string expression) =>
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(new(YtDlpFormatMode.Native, expression)));

    [Fact]
    public void ExactRuntimeAndPostprocessorToolsAreRequired()
    {
        var media = new YtDlpMediaInvocation(new(Audio: YtDlpAudioFormat.Mp3, AudioQuality: "128k"),
            YtDlpConfigurationLevel.Job, "140");
        foreach (var status in new[] { YtDlpReviewStatus.Older, YtDlpReviewStatus.Newer, YtDlpReviewStatus.Custom, YtDlpReviewStatus.UnreviewedBuild })
            Assert.Equal(YtDlpJobOptionError.RuntimeUnsupported, Assert.Throws<YtDlpJobOptionException>(() =>
                YtDlpInvocationComposer.MediaArguments(media, new(runtime, status, YtDlpMediaPolicy.OptionNames), tools)).Reason);
        var reviewed = new YtDlpRuntimeEvidence(runtime, YtDlpReviewStatus.Reviewed, YtDlpMediaPolicy.OptionNames);
        Assert.Equal(YtDlpJobOptionError.ComponentsUnavailable, Assert.Throws<YtDlpJobOptionException>(() =>
            YtDlpInvocationComposer.MediaArguments(media, reviewed, tools & ~YtDlpToolRequirement.Ffprobe)).Reason);
        Assert.Equal(new[] { "--format", "140", "--extract-audio", "--audio-format", "mp3", "--audio-quality", "128K" },
            YtDlpInvocationComposer.MediaArguments(media, reviewed, tools));
        Assert.Equal(new[] { "--format", "b*[format_id=mp4]" }, YtDlpInvocationComposer.MediaArguments(
            new(new(YtDlpFormatMode.FormatId, "mp4"), YtDlpConfigurationLevel.Job, null), reviewed, tools));
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(media.Intent with { AudioQuality = "10.9" }));
    }

    [Fact]
    public void V2PersistsIntentAndV1RemainsReadableWhileLegacyMediaAliasesConflict()
    {
        var legacy = new LegacyYtDlpConfiguration("", Guid.NewGuid());
        var subtitles = new SubtitleOptions { Enabled = true, Languages = ["en"] };
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.FormatId, "140", Audio: YtDlpAudioFormat.M4a);
        var historical = YtDlpJobOptions.Capture(subtitles, YtDlpConfigurationLevel.Global, legacy);
        var item = new DownloadQueueItem { YtDlpOptionSnapshot = historical };
        Assert.Null(YtDlpJobOptions.Read(item, legacy)!.Media);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(subtitles, YtDlpConfigurationLevel.Global, legacy,
            intent, YtDlpConfigurationLevel.Preset);
        var roundTrip = JsonSerializer.Deserialize<DownloadQueueItem>(JsonSerializer.Serialize(item))!;
        var snapshot = YtDlpJobOptions.Read(roundTrip, legacy)!;
        Assert.Equal(item.Id, roundTrip.Id);
        Assert.Equal(2, snapshot.SchemaVersion);
        Assert.Equal(intent, snapshot.Media);
        Assert.Equal(YtDlpConfigurationLevel.Preset, snapshot.MediaProvenance);
        Assert.Equal("en", Assert.Single(snapshot.Subtitles.Languages));
        foreach (var switches in new[] { "-x", "-S+res", "--audio-quality=8", "--recode-video mp4" })
            Assert.Equal(YtDlpJobOptionError.MediaConflict, Assert.Throws<YtDlpJobOptionException>(() =>
                YtDlpJobOptions.Capture(subtitles, YtDlpConfigurationLevel.Job, legacy with { Value = switches }, intent)).Reason);
    }

    [Fact]
    public void RecodeCannotSilentlyReplaceRemuxOrUseTheMergeTarget()
    {
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Recode: YtDlpMediaContainer.Webm);
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(intent with { Remux = YtDlpMediaContainer.Mkv }));
        Assert.Throws<ArgumentException>(() => YtDlpMediaPolicy.Freeze(intent with { Merge = YtDlpMediaContainer.Webm }));
        var legacy = new LegacyYtDlpConfiguration("", Guid.NewGuid());
        var snapshot = YtDlpJobOptions.Capture(new(), YtDlpConfigurationLevel.Job, legacy, intent);
        var restored = YtDlpJobOptions.Read(new DownloadQueueItem { YtDlpOptionSnapshot = snapshot }, legacy)!;
        Assert.Equal(3, restored.SchemaVersion);
        Assert.Equal(intent, restored.Media);
        var evidence = new YtDlpRuntimeEvidence(runtime, YtDlpReviewStatus.Reviewed, YtDlpMediaPolicy.OptionNames);
        Assert.Equal(new[] { "--format", "b", "--recode-video", "webm" },
            YtDlpInvocationComposer.MediaArguments(new(intent, YtDlpConfigurationLevel.Job, null), evidence, tools));
    }
}
