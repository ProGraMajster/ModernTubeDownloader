using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    private const string PresetVersion = "2026.12.06";
    private const string PresetUrl = " -- https://example.invalid/video?secret=hidden";

    [Theory]
    [InlineData("-t")]
    [InlineData("--preset-alias")]
    [Trait("Fixture", "Stage3N")]
    public async Task BuiltInPresetBoundary(string spelling)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "próba 1.conf");
        var preset = spelling + " mkv";
        await File.WriteAllTextAsync(file, preset);
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(preset));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(preset + PresetUrl));
        await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, PresetUrl, default));
        var direct = YtDlpExpertService.Prepare(preset + PresetUrl, PresetVersion);
        var imported = await YtDlpExpertConfiguration.PrepareAsync(file, PresetUrl, default, PresetVersion);
        Assert.Equal(direct.Arguments, imported.Command.Arguments);
        Assert.DoesNotContain(direct.Arguments, arg => arg is "-t" or "--preset-alias" or "--remux-video");
        Assert.DoesNotContain("hidden", string.Join(" ", direct.Preview));
        Assert.Contains("format_id", direct.Arguments);
    }

    [Theory]
    [InlineData("-t")]
    [InlineData("-t ''")]
    [InlineData("--preset-alias=")]
    [InlineData("-t Mp4")]
    [InlineData("-t mp5")]
    [InlineData("-t -- mp4")]
    [InlineData("-- -t mp4")]
    [InlineData("--exec bad -t mkv")]
    [InlineData("-t mkv --exec bad")]
    [InlineData("-t mp4 --config-locations private.conf")]
    [InlineData("-t mkv --print-to-file id mtd-result.txt")]
    [InlineData("-t mkv --list-formats")]
    [InlineData("-t mkv -S bad")]
    [InlineData("--remux-video mkv")]
    [InlineData("-t mp3 -t mp3 -t mp3 -t mp3 -t mp3 -t mp3 -t mp3 -t mp3 -t mp3")]
    [InlineData("-t sleep -t sleep -t sleep -t sleep -t sleep -t sleep")]
    [Trait("Fixture", "Stage3N")]
    public void InvalidPresetCannotBecomeExecutable(string command) =>
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(command + PresetUrl, PresetVersion));

    [Fact]
    [Trait("Fixture", "Stage3N")]
    public async Task NestedFixedPresetIsBoundToConfigAndNoCacheWins()
    {
        Directory.CreateDirectory(root);
        var parent = Path.Combine(root, "main.conf");
        var child = Path.Combine(root, "żółć 世界.conf");
        await File.WriteAllTextAsync(parent, "--config-locations \"żółć 世界.conf\"\n--alias --mtd-two --mtd-one");
        await File.WriteAllTextAsync(child, "--alias --mtd-one '-t mp4'\n--no-cache-dir");
        var config = await YtDlpExpertConfiguration.PrepareAsync(parent, "--mtd-two --preset-alias=mkv" + PresetUrl, default, PresetVersion);
        var plan = config.Command;
        Assert.False(plan.UsesPrivateCache(true));
        Assert.Single(plan.Arguments, a => a == "--no-cache-dir");
        Assert.Contains("żółć 世界.conf --mtd-one", plan.Presets!.Changes[0].Origin);
        Assert.Equal("CLI", plan.Presets.Changes[^1].Origin);
        Assert.Contains(YtDlpBuiltInPresets.Mp4Sort, plan.Arguments);
        Assert.DoesNotContain(plan.Arguments, arg => arg.Contains("--mtd-") || arg.Contains("alias") || arg.Contains(".conf"));
        await File.WriteAllTextAsync(child, "--alias --mtd-one '-t mp4 --exec bad'");
        await Assert.ThrowsAsync<InvalidOperationException>(() => config.VerifyAsync(default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            YtDlpExpertConfiguration.PrepareAsync(parent, "--mtd-two" + PresetUrl, default, PresetVersion));
    }

    [Theory]
    [InlineData("mp4", "mkv", "mkv")]
    [InlineData("mkv", "mp4", "mp4")]
    [InlineData("mp4", "mp4", "mp4")]
    [InlineData("aac", "mp3", "mp3")]
    [InlineData("mp3", "aac", "aac")]
    [Trait("Fixture", "Stage3N")]
    public void PresetEffectsRetainOrderedSortAndOverrideOnlyTouchedFields(string first, string last, string expected)
    {
        var result = YtDlpExpertService.Prepare($"-t {first} --preset-alias {last}" + PresetUrl, "2026.12.12");
        var plan = result.Presets!;
        Assert.Contains(plan.Changes, change => !plan.Effective(change));
        var media = plan.ForVideo(null);
        Assert.Equal(expected, (media.Audio?.ToString() ?? media.Remux.ToString())!.ToLowerInvariant());
        Assert.Equal(media.Remux, media.Merge);
        Assert.Equal(new[] { first, last }.Count(n => n == "mp4"), result.Arguments.Count(a => a == "--format-sort"));
        Assert.Equal(media.Format, result.Arguments[result.Arguments.ToList().IndexOf("--format") + 1]);
        Assert.DoesNotContain(result.Arguments, a => a is "--extract-audio" or "--audio-format" or "--remux-video" or "--merge-output-format");
    }

    [Fact]
    [Trait("Fixture", "Stage3N")]
    public void OverridesStayInPlaceAndUnsupportedCombinationsFailClosed()
    {
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare("-t aac" + PresetUrl, "2027.01.01"));
        var result = YtDlpExpertService.Prepare("--remux-video mkv -S res -t mp4 --remux-video mkv -S res" + PresetUrl, PresetVersion);
        var plan = result.Presets!;
        Assert.False(plan.Effective(plan.Changes[0]));
        var media = plan.ForVideo(null);
        Assert.Equal(YtDlpMediaContainer.Mp4, media.Merge);
        Assert.Equal(YtDlpMediaContainer.Mkv, media.Remux);
        Assert.Equal($"res;{YtDlpBuiltInPresets.Mp4Sort};res", media.SortProgram);
        Assert.Throws<ArgumentException>(() => YtDlpBuiltInPresets.Single(PresetVersion, "aac").ForVideo(media));
        Assert.Throws<ArgumentException>(() => YtDlpBuiltInPresets.Single(PresetVersion, "mp4").ForVideo(new(YtDlpFormatMode.FormatId, "123")));
    }

    [Fact]
    [Trait("Fixture", "Stage3N")]
    public void TypedProjectionRejectsUnavailableToolsAndRevalidatesTheRuntime()
    {
        var plan = YtDlpBuiltInPresets.Single(PresetVersion, "mkv");
        var request = new YtDlpMediaInvocation(plan.ForVideo(null), YtDlpConfigurationLevel.Job, null);
        const YtDlpToolRequirement roles = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript |
            YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe;
        foreach (var build in YtDlpReviewedReleases.Windows)
        {
            var runtime = new YtDlpRuntimeEvidence(new(build.Version, build.Variant, build.Sha256),
                YtDlpReviewStatus.Reviewed, YtDlpMediaPolicy.OptionNames);
            Assert.Equal(YtDlpJobOptionError.ComponentsUnavailable, Assert.Throws<YtDlpJobOptionException>(() =>
                YtDlpInvocationComposer.MediaArguments(request, runtime, roles & ~YtDlpToolRequirement.Ffmpeg)).Reason);
            Assert.Equal(YtDlpJobOptionError.RuntimeUnsupported, Assert.Throws<YtDlpJobOptionException>(() =>
                YtDlpInvocationComposer.MediaArguments(request, runtime with { Status = YtDlpReviewStatus.UnreviewedBuild }, roles)).Reason);
            Assert.Equal(["--format", "bv*+ba/b", "--merge-output-format", "mkv", "--remux-video", "mkv"],
                YtDlpInvocationComposer.MediaArguments(request, runtime, roles));
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3N")]
    public async Task ControlledClockSeparatesTheThreePacingContracts()
    {
        var expert = YtDlpExpertService.Prepare("-t mp4 -t sleep" + PresetUrl, PresetVersion);
        Assert.Contains("--sleep-requests", expert.Arguments);
        Assert.DoesNotContain("--sleep-subtitles", expert.Arguments);
        Assert.DoesNotContain("--sleep-interval", expert.Arguments);
        var profile = expert.Presets!.ForVideo(null).Workflow!.Network!;
        Assert.Equal(["--sleep-requests", "0.75"], YtDlpNetworkPolicy.Arguments(profile, YtDlpOperation.Metadata));
        Assert.Equal(["--sleep-requests", "0.75", "--sleep-subtitles", "5"], YtDlpNetworkPolicy.Arguments(profile, YtDlpOperation.Subtitles));
        Assert.Equal(["--sleep-requests", "0.75", "--sleep-interval", "10", "--max-sleep-interval", "20"],
            YtDlpNetworkPolicy.Arguments(profile, YtDlpOperation.Vod));
        // Deterministic consumer of emitted intervals. Only the native server can establish actual timing.
        var clock = new DeadlineTestClock();
        foreach (var seconds in new[] { profile.SleepRequests, profile.SleepSubtitles, profile.SleepDownload, profile.MaxSleepDownload })
        {
            var wait = Task.Delay(TimeSpan.FromSeconds((double)seconds!.Value), clock);
            clock.Advance(TimeSpan.FromSeconds((double)seconds.Value) - TimeSpan.FromMilliseconds(1));
            Assert.False(wait.IsCompleted);
            clock.Advance(TimeSpan.FromMilliseconds(1));
            await wait.WaitAsync(TimeSpan.FromSeconds(1));
        }
    }
}
