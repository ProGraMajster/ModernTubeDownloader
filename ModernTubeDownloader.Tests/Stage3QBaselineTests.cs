using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3Q")]
public sealed class Stage3QBaselineTests
{
    [Fact]
    public void DefaultPresetAndExplicitOffUseExistingPrecedence()
    {
        var settings = new AppSettings { FinalOutputDirectory = Path.GetTempPath() };
        Assert.Null(settings.SponsorBlockDefaults.ToYtDlpCategories());
        settings.SponsorBlockDefaults = new() { Mode = SponsorBlockMode.Remove, Categories = ["Intro", "sponsor", "intro"] };
        Assert.Equal("intro,sponsor", settings.SponsorBlockDefaults.ToYtDlpCategories());
        var preset = new DownloadPreset(Guid.NewGuid(), "Local", 1, new(Container: PreferredVideoContainer.Mkv,
            SponsorBlock: new() { Mode = SponsorBlockMode.Mark, Categories = ["hook"] }));
        var effective = DownloadPresetLibrary.Resolve(settings, preset, MediaTimeRange.Full);
        Assert.Equal("hook", effective.SponsorBlock.ToYtDlpCategories());
        var off = DownloadPresetLibrary.Resolve(settings, preset, MediaTimeRange.Full, explicitSponsorBlock: new());
        Assert.Null(off.SponsorBlock.ToYtDlpCategories());
        Assert.Null(YtDlpPostprocessPolicy.ResolveSponsorBlock(new(Postprocess: new(DisableSponsorBlock: true)),
            effective.SponsorBlock)!.ToYtDlpCategories());
        Assert.Equal(DownloadOptionIssue.MarkRequiresMkv, DownloadOptionCompatibilityValidator.Check(
            MediaTimeRange.Full, new(), effective.SponsorBlock, PreferredVideoContainer.Mp4));
    }

    [Fact]
    public void ChapterTemplateAndRawEndpointRemainBounded()
    {
        Assert.NotNull(YtDlpPostprocessPolicy.Freeze(new(SponsorChapterTitle: "Skip %(category)s - %(name)s")));
        Assert.Throws<ArgumentException>(() => YtDlpPostprocessPolicy.Freeze(new(SponsorChapterTitle: "%(url)s")));
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("--sponsorblock-api=https://example.com"));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare("--sponsorblock-api https://example.com --simulate -- " + Stage3OCommentTests.Url));
        Assert.DoesNotContain(YtDlpMetadataService.BuildArguments(Stage3OCommentTests.Url, null), arg => arg.Contains("sponsorblock"));
    }
}
