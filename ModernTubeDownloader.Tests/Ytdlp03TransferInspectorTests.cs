using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private static YtDlpMediaIntent TransferInspectorFile(int? retries, long? chunk = null) =>
        new(YtDlpFormatMode.Native, "b", Workflow: new(Network: new(YtDlpProxyMode.Direct, WithoutCredentials: true),
            Transfer: new(Continue: true, HttpRetries: retries, HttpChunkBytes: chunk)));

    [Theory, Trait("Fixture", "Ytdlp03Transfer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ytdlp03TransferInspectorKeepsPolicyAfterReopenAndRejectsChangedRange(bool local)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        try
        {
            var video = new VideoMetadata
            {
                Id = "clip", Title = "clip", WebpageUrl = "https://example.test/clip.mp4", DurationSeconds = 120,
                RawJson = """{"id":"clip","webpage_url":"https://example.test/clip.mp4","duration":120,"formats":[{"format_id":"18","ext":"mp4","height":720,"vcodec":"h264","acodec":"aac","url":"https://example.test/clip.mp4"}]}"""
            };
            video.Formats = System.Text.Json.JsonSerializer.Deserialize<VideoMetadata>(video.RawJson)!.Formats;
            var prepared = DownloadPreparation.PrepareVideo(video, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                media: TransferInspectorFile(2, 65536), hasExplicitMedia: true, localDownloads: local);
            services.Queue.Add(prepared);
            await services.Queue.SaveAsync();
            await services.Queue.LoadAsync();
            var item = Assert.IsType<DownloadQueueItem>(services.Queue.Find(prepared.Id));
            Assert.False(item.LocalVerifiedTransfer);
            var expected = local ? VerifiedHttpTransfer.OptionsPolicy : YtDlpMediaPolicy.Id;
            var legacy = services.Settings.Current.LegacyArguments;
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var inspector = new DashboardInspector(services);
                AppTypography.SetDashboardPresentation(inspector, true);
                inspector.ShowQueue(item);
                host.Show(inspector, 380, 750);
                Click(host, inspector, "InspectorOptions");
                var quality = Find<ComboBox>(inspector, "InspectorQuality");
                Pump(host, () => quality.Enabled);
                Ui(host, () => quality.SelectedIndex = 4);
                Click(host, inspector, "InspectorApplyOptions");
                Assert.Equal("720", item.QualityPresetId);
                Assert.Equal(expected, YtDlpJobOptions.Read(item, legacy)!.MediaPolicyId);
                if (local)
                {
                    Ui(host, () =>
                    {
                        quality.SelectedIndex = 1;
                        Find<ComboBox>(inspector, "InspectorRangeMode").SelectedIndex = 1;
                        Find<TextBox>(inspector, "InspectorRangeStart").Text = "00:00:02";
                        Find<TextBox>(inspector, "InspectorRangeEnd").Text = "00:00:10";
                    });
                    Click(host, inspector, "InspectorApplyOptions");
                    Assert.Equal(MediaTimeRange.Full, item.RequestedRange);
                    Assert.Equal("720", item.QualityPresetId);
                }
            }
            await services.Queue.SaveAsync();
            await services.Queue.LoadAsync();
            var saved = YtDlpJobOptions.Read(services.Queue.Find(item.Id)!, legacy)!;
            Assert.Equal(expected, saved.MediaPolicyId);
            Assert.Equal(TransferInspectorFile(2, 65536), saved.Media);
        }
        finally { await services.ShutdownAsync(); }
    }

    [Theory, Trait("Fixture", "Ytdlp03Transfer")]
    [InlineData("retry")]
    [InlineData("chunk")]
    [InlineData("fragment")]
    public void Ytdlp03TransferInspectorChecksExplicitNewValuesAgainstDraft(string option)
    {
        var legacy = new AppSettings().LegacyArguments;
        var video = new VideoMetadata { Id = "clip", WebpageUrl = "https://example.test/clip." + (option == "fragment" ? "m3u8" : "mp4") };
        var item = new DownloadQueueItem { SourceUrl = video.WebpageUrl };
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, legacy);
        var draft = item.PersistenceCopy();
        draft.MediaIntent = option switch
        {
            "retry" => TransferInspectorFile(0),
            "chunk" => TransferInspectorFile(null, 65536),
            _ => new(Workflow: new(Transfer: new(Continue: false, FragmentRetries: 1)))
        };
        draft.SponsorBlockOptions.Mode = SponsorBlockMode.Mark;
        Assert.Throws<ArgumentException>(() => YtDlpJobOptions.CaptureQueueEdit(item, draft, video, legacy));
        draft.SponsorBlockOptions.Mode = SponsorBlockMode.Off;
        draft.QualityPresetId = QualityPreset.Original.Id;
        Assert.Throws<ArgumentException>(() => YtDlpJobOptions.CaptureQueueEdit(item, draft, video, legacy));
        draft.QualityPresetId = "best";
        YtDlpJobOptions.CaptureQueueEdit(item, draft, video, legacy);
        Assert.Equal(VerifiedHttpTransfer.OptionsPolicy, YtDlpJobOptions.Read(draft, legacy)!.MediaPolicyId);
        var fromPreset = draft.PersistenceCopy();
        fromPreset.MediaProvenance = YtDlpConfigurationLevel.Preset;
        fromPreset.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(fromPreset, legacy);
        var savedPreset = YtDlpJobOptions.Read(fromPreset, legacy)!;
        Assert.Equal(YtDlpMediaPolicy.Id, savedPreset.MediaPolicyId);
        Assert.Equal(YtDlpConfigurationLevel.Preset, savedPreset.MediaProvenance);
        var cleared = draft.PersistenceCopy();
        cleared.MediaIntent = option == "fragment" ? null : TransferInspectorFile(null);
        YtDlpJobOptions.CaptureQueueEdit(draft, cleared, video, legacy);
        Assert.False(cleared.LocalVerifiedTransfer);
        Assert.NotEqual(VerifiedHttpTransfer.OptionsPolicy, YtDlpJobOptions.Read(cleared, legacy)!.MediaPolicyId);
    }
}
