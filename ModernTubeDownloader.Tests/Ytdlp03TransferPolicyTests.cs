using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory, Trait("Fixture", "Ytdlp03Transfer")]
    [InlineData("pl", false)]
    [InlineData("en", true)]
    public async Task Ytdlp03TransferAliasesActivateForTheSelectedDesktopSource(string language, bool hls)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Localization.SetLanguage(language);
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            using var owner = new Form();
            using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current,
                new VideoMetadata { Id = "checked", Title = "Checked",
                    WebpageUrl = hls ? "https://example.test/clip.m3u8" : "https://example.test/clip.mp4" },
                new(), new(), PreferredVideoContainer.Auto,
                hls ? null : new YtDlpMediaIntent(YtDlpFormatMode.Native, "b",
                    Workflow: new(Network: new(YtDlpProxyMode.Direct, WithoutCredentials: true))), localRoute: true);
            var modal = host.ShowDialog(form, host.Show(owner, 1200, 900), new TestViewport(690, 690));
            var root = Root(form);
            void Show(string query)
            {
                Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = query);
                Click(host, root, "AdvancedOptionFind");
            }
            Show("-c");
            Assert.False(Find<TextBox>(root, "Transfer.HttpRetries").Enabled);
            Assert.False(Find<TextBox>(root, "Transfer.FragmentRetries").Enabled);
            Ui(host, () => Find<ComboBox>(root, "Transfer.Continue").SelectedIndex = hls ? 2 : 1);
            Assert.Equal(hls, Find<TextBox>(root, "Transfer.FragmentRetries").Enabled);
            Assert.Equal(!hls, Find<TextBox>(root, "Transfer.HttpRetries").Enabled);
            Show("--http-chunk-size");
            Assert.Equal(!hls, Find<TextBox>(root, "Transfer.Chunk").Enabled);
            Show(hls ? "--fragment-retries" : "-R");
            var field = Find<TextBox>(root, hls ? "Transfer.FragmentRetries" : "Transfer.HttpRetries");
            Assert.True(field.Focused);
            Ui(host, () => field.Text = "20");
            if (!hls)
            {
                Show("--retries");
                Assert.True(field.Focused);
                Show("--http-chunk-size");
                Ui(host, () => Find<TextBox>(root, "Transfer.Chunk").Text = "64M");
            }
            Click(host, root, "AdvancedOptionsApply");
            Pump(host, () => modal.IsClosed);
            var options = Assert.IsType<YtDlpTransferIntent>(form.Media?.Workflow?.Transfer);
            Assert.Equal(20, hls ? options.FragmentRetries : options.HttpRetries);
            Assert.Equal(!hls, options.Continue);
            if (!hls) Assert.Equal(67_108_864L, options.HttpChunkBytes);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact, Trait("Fixture", "Ytdlp03Transfer")]
    public async Task Ytdlp03TransferCanClearAValueWhenTheSourceDoesNotSupportIt()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            using var owner = new Form();
            using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current,
                null, new(), new(), PreferredVideoContainer.Auto,
                new YtDlpMediaIntent(Workflow: new(Transfer: new(HttpRetries: 2))));
            var modal = host.ShowDialog(form, host.Show(owner, 1200, 900), new TestViewport(690, 690));
            var root = Root(form);
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "-R");
            Click(host, root, "AdvancedOptionFind");
            var field = Find<TextBox>(root, "Transfer.HttpRetries");
            Assert.True(field.Enabled);
            Assert.Equal("2", field.Text);
            Ui(host, () => field.Text = "");
            Assert.False(field.Enabled);
            Click(host, root, "AdvancedOptionsApply");
            Pump(host, () => modal.IsClosed);
            Assert.Null(form.Media?.Workflow?.Transfer?.HttpRetries);
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact, Trait("Fixture", "Ytdlp03Transfer")]
    public void Ytdlp03TransferKeepsPreviousSnapshotPolicyAndRejectsMismatchedSourceOrScope()
    {
        var metadata = new VideoMetadata { Id = "clip", Title = "clip", WebpageUrl = "https://example.test/clip.mp4" };
        var legacy = new AppSettings().LegacyArguments;
        var options = new YtDlpTransferIntent(Continue: true, HttpRetries: 1, HttpChunkBytes: 65536);
        DownloadQueueItem Prepare(bool local, YtDlpTransferIntent transfer) =>
            DownloadPreparation.PrepareVideo(metadata, QualityPreset.Find("best"), PreferredVideoContainer.Auto,
                media: new(YtDlpFormatMode.Native, "b", Workflow: new(Network: new(YtDlpProxyMode.Direct,
                    WithoutCredentials: true), Transfer: transfer)), hasExplicitMedia: true, localDownloads: local);
        var saved = Prepare(false, options);
        saved.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(saved, legacy);
        var old = YtDlpJobOptions.Read(saved, legacy)!;
        Assert.Equal(YtDlpMediaPolicy.Id, old.MediaPolicyId);
        Assert.Null(VerifiedHttpTransfer.SelectSource(saved.SourceUrl, old.Media!, saved.RequestedRange,
            saved.SubtitleOptions, saved.SponsorBlockOptions, ""));
        var current = Prepare(true, options);
        current.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(current, legacy);
        var updated = YtDlpJobOptions.Read(current, legacy)!;
        Assert.Equal(old.SchemaVersion, updated.SchemaVersion);
        Assert.Equal(old.Media, updated.Media);
        Assert.NotEqual(old.MediaPolicyId, updated.MediaPolicyId);
        Assert.DoesNotContain("localVerifiedTransfer", JsonSerializer.Serialize(current, JsonDefaults.Options));
        current.MediaIntent = null;
        Assert.Equal(old.Media, YtDlpJobOptions.MediaForEditing(current));
        void Refused() => Assert.Equal(YtDlpJobOptionError.SnapshotUnsupported,
            Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(current, legacy)).Reason);
        current.SourceUrl += "?query=1";
        Refused();
        current.SourceUrl = saved.SourceUrl;
        current.PlaylistId = "group";
        Refused();
        current.PlaylistId = null;
        current.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(updated with { MediaPolicyId = "future" }, JsonDefaults.Options);
        Refused();
        current.YtDlpOptionSnapshot = saved.YtDlpOptionSnapshot;
        Assert.Equal(YtDlpMediaPolicy.Id, YtDlpJobOptions.Read(current, legacy)!.MediaPolicyId);
        Assert.Throws<ArgumentException>(() => Prepare(true, options with { Continue = false }));
        Assert.Throws<ArgumentException>(() => Prepare(true, options with { FragmentRetries = 1 }));
        Assert.Throws<ArgumentException>(() => Prepare(true, options with { HttpRetries = 21 }));
        Assert.Throws<ArgumentException>(() => Prepare(true, options with { HttpChunkBytes = 65535 }));
        Assert.Throws<ArgumentException>(() => Prepare(true, options with { HttpChunkBytes = 67_108_865 }));
    }
}
