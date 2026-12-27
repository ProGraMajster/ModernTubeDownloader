using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Selection03")]
    public async Task Selection03StrictSingleRejectsSuccessfulEmptyVideoAndKeepsPlaylistDenial()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        const string prefix = "https://example.test/03/empty/";
        const string url = prefix + "video";
        try
        {
            var service = services.Metadata;
            services.Settings.Current.AllowMetadataOnlyAnalysis = false;
            var error = await Assert.ThrowsAsync<MediaAvailabilityException>(() => service.AnalyzeLocalAsync(url));
            Assert.Equal(MediaAvailabilityKind.Incomplete, error.Kind);
            Assert.Equal("Analysis.Incomplete", DownloadFailureClassifier.Classify(error).UserMessageKey);
            var row = await service.CheckPlaylistEntryAsync(new("empty03", "No formats", url, 1, null, null, null, null, null), default);
            Assert.Equal(PlaylistCheckState.Failed, row.State);
            Assert.True(row.KnownNoFormats);
            Assert.Equal("https://example.test/clip.mp4", (await service.AnalyzeLocalAsync(prefix + "direct")).MediaUrl);
            Assert.Equal("url_transparent", (await service.AnalyzeLocalAsync(prefix + "player")).MediaType);
            Assert.Equal(MediaAvailabilityKind.ActiveLive, MediaAvailabilityPolicy.Classify(await service.AnalyzeLocalAsync(prefix + "live")));
            Assert.Equal(MediaAvailabilityKind.Upcoming, MediaAvailabilityPolicy.Classify(await service.AnalyzeLocalAsync(prefix + "upcoming")));
            Assert.Equal(MediaAvailabilityKind.Private, MediaAvailabilityPolicy.Classify(await service.AnalyzeLocalAsync(prefix + "private")));
            services.Settings.Current.AllowMetadataOnlyAnalysis = true;
            var preview = await service.AnalyzeLocalAsync(url);
            Assert.True(preview.MetadataOnly);
            Assert.Equal(MediaAvailabilityKind.MetadataOnly, Assert.Throws<MediaAvailabilityException>(() =>
                DownloadPreparation.PrepareVideo(preview, QualityPreset.Find("best"), PreferredVideoContainer.Auto)).Kind);
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
        }
        finally { await services.ShutdownAsync(); }
    }
}
