using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "en", "--post-overwrites", 1, YtDlpWorkingAudioMode.Rebuild)]
    [InlineData(true, "pl", "--no-post-overwrites", 2, YtDlpWorkingAudioMode.ReuseVerified)]
    [Trait("Fixture", "Stage3K")]
    public async Task DesktopEditorExplainsTheWorkingFileChoice(bool modern, string language, string option,
        int index, YtDlpWorkingAudioMode expected)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current,
                new VideoMetadata { Id = "checked", Title = "Checked", WebpageUrl = "https://example.test/checked.mp4" },
                new(), new(), PreferredVideoContainer.Auto,
                new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a) { KeepVideo = true },
                allowWorkingAudio: true);
            var shell = host.Show(owner, 1100, 780);
            var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = Root(form);
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = option);
            Click(host, root, "AdvancedOptionFind");
            var choice = Find<ComboBox>(root, "MediaOptions.WorkingAudio");
            Ui(host, () => choice.SelectedIndex = index);
            Assert.Contains(Descendants(root).OfType<Label>(), label =>
                label.Text.Contains(services.Localization[$"MediaOptions.WorkingAudioDetail.{expected}"]) &&
                label.Text.Contains(services.Localization["MediaOptions.WorkingAudioPublication"]));
            Click(host, root, "AdvancedOptionsApply");
            Pump(host, () => modal.IsClosed);
            Assert.Equal(expected, form.Media?.WorkingAudio);
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    [Trait("Fixture", "Stage3K")]
    public void WorkingAudioResourcesAreAvailableInEveryActiveLanguage()
    {
        var catalog = new ModernTubeDownloader.Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("MediaOptions.WorkingAudio", StringComparison.Ordinal)).ToArray();
        Assert.Equal(12, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"{language}: {key}"));
        }
    }
}
