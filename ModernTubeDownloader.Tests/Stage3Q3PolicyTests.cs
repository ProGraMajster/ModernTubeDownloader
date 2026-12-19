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
            if (force == true)
            {
                Assert.Equal("SponsorServer.ConsentRequired", Assert.Throws<ArgumentException>(() =>
                    YtDlpJobOptions.Capture(job, Legacy)).Message);
                continue;
            }
            job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, Legacy);
            Assert.Null(job.LocalSponsor);
            Assert.Equal(force, YtDlpJobOptions.Read(job, Legacy)?.Media?.Postprocess?.ForceKeyframes);
        }
        var local = Job();
        local.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(local, Legacy);
        Assert.Equal(13, YtDlpJobOptions.Read(local, Legacy)!.SchemaVersion);
        Assert.Equal(SponsorBlockMode.Off, local.SponsorBlockOptions.Mode);
        Assert.Throws<ArgumentException>(() => Job(Choice with { Reencode = false }));
    }

    internal static VideoMetadata Source()
    {
        var video = Video();
        video.DurationSeconds = 24;
        video.Formats.Add(new() { Id = "18", Extension = "mp4", VideoCodec = "avc1", AudioCodec = "mp4a", Height = 360 });
        video.Formats.Add(new() { Id = "137", Extension = "mp4", VideoCodec = "avc1", AudioCodec = "none", Height = 1080 });
        return video;
    }

    internal static DownloadQueueItem Approved(SponsorSelection choice, YtDlpMediaIntent? media = null) =>
        DownloadPreparation.PrepareVideo(Source(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
            sponsorBlock: Remove, media: media, hasExplicitMedia: true, localSponsor: choice);

    [Fact, Trait("Fixture", "Stage3Q3")]
    public async Task BuiltInGrantsRequireAnExplicitChoiceAndLiveRevision()
    {
        var root = Directory.CreateTempSubdirectory("MTD-3Q3-");
        var store = new SponsorServers(AppPaths.Create(root.FullName));
        var server = await store.DefaultAsync(true, false, default);
        var choice = new SponsorSelection(server, true, true, false, SponsorProcessor.Isolated);
        Assert.Empty(await store.ReadAsync(default));
        Assert.Throws<ArgumentException>(() => Approved(choice with { Consent = false }));
        Assert.Throws<ArgumentException>(() => Approved(choice with { Reencode = false }));
        Assert.Throws<ArgumentException>(() => Approved(choice with { Processor = (SponsorProcessor)94 }));
        Assert.Throws<ArgumentException>(() => Approved(choice with { Server = Server }));
        foreach (Action<VideoMetadata> change in new Action<VideoMetadata>[] {
            x => x.DurationSeconds = 7201, x => x.Chapters.Add(new()), x => x.Formats.Clear(),
            x => x.Availability = "private", x => x.IsLive = true })
        {
            var bad = Source();
            change(bad);
            Assert.Throws<ArgumentException>(() => choice.Plan(bad, PreferredVideoContainer.Mp4, null, null, Remove, null));
        }
        Assert.Throws<ArgumentException>(() => choice.Plan(Source(), PreferredVideoContainer.Mkv, null, null, Remove, null));
        Assert.Throws<ArgumentException>(() => Approved(choice, new(Workflow: new(Network: new(YtDlpProxyMode.Explicit,
            "http://proxy.example.com", WithoutCredentials: true)))));
        Assert.Throws<ArgumentException>(() => Approved(choice, new(Postprocess: new(ForceKeyframes: true))));
        var job = Approved(choice);
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, Legacy);
        Assert.Equal(14, YtDlpJobOptions.Read(job, Legacy)!.SchemaVersion);
        Assert.Equal(SponsorBlockMode.Off, job.SponsorBlockOptions.Mode);
        var json = JsonSerializer.Serialize(job, JsonDefaults.Options);
        foreach (var change in new Action<DownloadQueueItem>[]
        {
            j => j.LocalSponsor = j.LocalSponsor! with { Processor = null },
            j => j.LocalSponsor = j.LocalSponsor! with { Processor = (SponsorProcessor)73 },
            j => j.LocalSponsor = j.LocalSponsor! with { Mode = SponsorBlockMode.Mark },
            j => j.LocalSponsor = j.LocalSponsor! with { KeepFull = true },
            j => j.ScheduledStart = new(DateTimeOffset.UtcNow, "UTC", 0), j => j.VideoId = Stage3Q1Tests.Peer,
            j => j.QualityPresetId = "other", j => j.JobSessionId = Guid.NewGuid(),
            j => j.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(YtDlpJobOptions.Read(j, Legacy)! with { SchemaVersion = 13 }, JsonDefaults.Options)
        })
        {
            var copy = JsonSerializer.Deserialize<DownloadQueueItem>(json, JsonDefaults.Options)!;
            change(copy);
            Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(copy, Legacy));
        }
        var disabled = Approved(choice with { Consent = false }, new(YtDlpFormatMode.Native, "b", Postprocess: new(DisableSponsorBlock: true)));
        Assert.Null(disabled.SponsorApproval);
        var native = Approved(choice with { Processor = SponsorProcessor.NativeKeyframes },
            new(YtDlpFormatMode.Native, "b", Postprocess: new(ForceKeyframes: true)));
        native.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(native, Legacy);
        Assert.True(YtDlpJobOptions.Read(native, Legacy)!.Media!.Postprocess!.ForceKeyframes);
        Assert.Equal(server, await store.ResolveAsync(job.LocalSponsor!, default));
        await store.DefaultAsync(false, true, default);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ResolveAsync(job.LocalSponsor!, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ResolveAsync(native.NativeSponsorCut!, default));
        File.Delete(Path.Combine(root.FullName, "sponsor-consent.json"));
        root.Delete();
    }

    [Fact, Trait("Fixture", "Stage3Q3")]
    public void EarlierReaderCannotRunNewAuthorization()
    {
        var job = Approved(new(new("Default", SponsorServer.DefaultOrigin, Guid.NewGuid()), true, true, false, SponsorProcessor.Isolated));
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, Legacy);
        Assert.True(YtDlpJobOptions.Read(job, Legacy)!.SchemaVersion > 13);
        if (Environment.GetEnvironmentVariable("MTD_Q3_READER") is not { } path) return;
        var old = JsonSerializer.Deserialize<DownloadQueueItem>(File.ReadAllText(Path.Combine(path, "old.json")), JsonDefaults.Options)!;
        Assert.Equal(13, YtDlpJobOptions.Read(old, Legacy)!.SchemaVersion);
        var context = new System.Runtime.Loader.AssemblyLoadContext("3Q2", isCollectible: true);
        try
        {
            context.LoadFromAssemblyPath(Path.Combine(path, "ModernTubeDownloader.Core.dll"));
            var app = context.LoadFromAssemblyPath(Path.Combine(path, "ModernTubeDownloader.dll"));
            var read = app.GetType(typeof(YtDlpJobOptions).FullName!, true)!.GetMethod("Read",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            var parameters = read.GetParameters();
            object? Read(DownloadQueueItem item) => read.Invoke(null,
                [JsonSerializer.Deserialize(JsonSerializer.Serialize(item, JsonDefaults.Options), parameters[0].ParameterType, JsonDefaults.Options),
                 Activator.CreateInstance(parameters[1].ParameterType, "", Guid.Empty)]);
            Assert.NotNull(Read(old));
            Assert.Equal("SnapshotUnsupported", Assert.Throws<System.Reflection.TargetInvocationException>(() => Read(job)).InnerException!.Message);
        }
        finally { context.Unload(); }
    }
}
