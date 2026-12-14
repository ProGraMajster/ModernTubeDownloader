using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed class NamedDownloadPresetTests
{
    [Fact]
    public async Task PortableDraftRoundTripKeepsOptionsAndDropsTheLocalDestination()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-presets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "preset.json");
            var preset = new DownloadPreset(Guid.NewGuid(), "Fixture", 1, new(Quality: "720", Directory: root));
            await DownloadPresetLibrary.WritePortableAsync(file, preset, CancellationToken.None);
            var draft = await DownloadPresetLibrary.ReadPortableAsync(file, CancellationToken.None);
            Assert.Equal(preset.Options with { Directory = null }, draft.Options);
            Assert.Equal(Guid.Empty, draft.Id);
            await Assert.ThrowsAsync<IOException>(() => DownloadPresetLibrary.WritePortableAsync(file, preset, CancellationToken.None));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ReopenEditAndRemoveLeaveAnAdmittedJobSnapshotIntact()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-presets", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        paths.EnsureCreated();
        try
        {
            var global = new AppSettings { DefaultQualityPresetId = "720", FinalOutputDirectory = root, DownloadThumbnail = true };
            var launcher = new DownloadPresetLibrary(paths);
            var original = await launcher.SaveAsync(null, "Travel", new("480", PreferredVideoContainer.Mkv,
                new() { Enabled = true, Languages = ["en"] }, new() { Mode = SponsorBlockMode.Mark },
                StoreMetadata: true, IncludeThumbnail: false, Directory: Path.Combine(root, "preset")));
            var loaded = Assert.Single(await new DownloadPresetLibrary(paths).ReadAsync());
            Assert.Equal(original.Id, loaded.Id);
            Assert.Equal(1, loaded.SchemaVersion);
            var explicitFolder = Path.Combine(root, "explicit");
            var effective = DownloadPresetLibrary.Resolve(global, loaded, MediaTimeRange.Full,
                explicitQuality: "360", explicitDirectory: explicitFolder);
            var job = new DownloadQueueItem { VideoId = "synthetic", ThumbnailUrl = "sample", QualityPresetId = effective.Quality.Id,
                SubtitleOptions = effective.Subtitles.Copy(), SponsorBlockOptions = effective.SponsorBlock.Copy() };
            effective.ApplyOutput(job);
            var logger = new NullAppLogger();
            var store = new QueuePersistenceService(paths, logger);
            await store.SaveAsync([job]);
            var copy = await launcher.SaveAsync(null, "Travel copy", loaded.Options);
            Assert.NotEqual(original.Id, copy.Id);
            await launcher.SaveAsync(original.Id, "Travel edited", new("best"));
            await launcher.RemoveAsync(original.Id);
            var reopened = Assert.Single(await store.LoadAsync());
            Assert.Equal(job.Id, reopened.Id);
            Assert.Equal("360", reopened.QualityPresetId);
            Assert.Equal(explicitFolder, reopened.OutputDirectory);
            Assert.Equal(SponsorBlockMode.Mark, reopened.SponsorBlockOptions.Mode);
            Assert.Equal("en", Assert.Single(reopened.SubtitleOptions.Languages));
            Assert.True(reopened.OutputOptions!.StoreMetadata);
            Assert.False(reopened.OutputOptions.IncludeThumbnail);
            Assert.Null(reopened.ThumbnailUrl);
            Assert.Equal(copy.Id, Assert.Single(await launcher.ReadAsync()).Id);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task InvalidCatalogAndDuplicateNameDoNotOverwriteStoredPresets()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-presets", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        paths.EnsureCreated();
        try
        {
            var library = new DownloadPresetLibrary(paths);
            var path = Path.Combine(root, "download-presets.json");
            var good = await library.SaveAsync(null, "Safe", new(Subtitles: new() { Languages = ["discarded inactive field"] }));
            Assert.Empty(good.Options.Subtitles!.Languages);
            var before = await File.ReadAllTextAsync(path);
            Assert.Equal("Preset.DuplicateName", (await Assert.ThrowsAsync<InvalidDataException>(() =>
                library.SaveAsync(null, "safe", new()))).Message);
            await Assert.ThrowsAsync<InvalidDataException>(() => library.SaveAsync(null, "Path", new(Directory: @"relative\target")));
            Assert.Equal(before, await File.ReadAllTextAsync(path));
            await File.WriteAllTextAsync(path, """[{"schemaVersion":2}]""");
            await Assert.ThrowsAsync<InvalidDataException>(() => library.SaveAsync(null, "New", new()));
            Assert.Equal("""[{"schemaVersion":2}]""", await File.ReadAllTextAsync(path));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ResolutionUsesCanonicalCompatibilityAndExplicitOverrides()
    {
        var settings = new AppSettings { FinalOutputDirectory = Path.GetTempPath(), DefaultQualityPresetId = "480" };
        var preset = new DownloadPreset(Guid.NewGuid(), "Synthetic", 1,
            new(SponsorBlock: new() { Mode = SponsorBlockMode.Mark }));
        Assert.Equal(DownloadOptionIssue.MarkRequiresMkv, Assert.Throws<DownloadOptionException>(() =>
            DownloadPresetLibrary.Resolve(settings, preset, MediaTimeRange.Full)).Issue);
        var explicitMkv = DownloadPresetLibrary.Resolve(settings, preset, MediaTimeRange.Full,
            explicitContainer: PreferredVideoContainer.Mkv);
        Assert.Equal("480", explicitMkv.Quality.Id);
        Assert.Equal(PreferredVideoContainer.Mkv, explicitMkv.Container);
        Assert.Equal(SponsorBlockMode.Mark, explicitMkv.SponsorBlock.Mode);
    }
}
