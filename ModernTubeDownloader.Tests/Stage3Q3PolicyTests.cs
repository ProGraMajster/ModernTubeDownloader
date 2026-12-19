using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3QPolicyTests;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3Q3PolicyTests
{
    private static readonly LegacyYtDlpConfiguration Legacy = new("", Guid.Empty);
    private static readonly SponsorBlockOptions Remove = new() { Mode = SponsorBlockMode.Remove, Categories = ["sponsor"] };

    [Fact, Trait("Fixture", "Stage3Q3")]
    public void DefaultNativeProcessorAndLocalProfileHaveDifferentAuthorization()
    {
        foreach (bool? force in new bool?[] { null, false, true })
        {
            var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
                sponsorBlock: Remove, media: new(YtDlpFormatMode.Native, "b", Postprocess: new(ForceKeyframes: force)), hasExplicitMedia: true);
            job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, Legacy);
            Assert.Null(job.LocalSponsor);
            Assert.Equal(force, YtDlpJobOptions.Read(job, Legacy)?.Media?.Postprocess?.ForceKeyframes);
        }
        var local = Job();
        local.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(local, Legacy);
        Assert.Equal(13, YtDlpJobOptions.Read(local, Legacy)!.SchemaVersion);
        Assert.Equal(SponsorBlockMode.Off, local.SponsorBlockOptions.Mode);
        Assert.Throws<ArgumentException>(() => Job(Choice with { Reencode = false }));
        if (Environment.GetEnvironmentVariable("MTD_Q3_BASELINE") is { } path)
        {
            using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(stream, local, JsonDefaults.Options);
        }
    }
}
