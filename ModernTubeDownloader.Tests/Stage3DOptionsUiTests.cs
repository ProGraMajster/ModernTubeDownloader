using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "en", true)]
    [InlineData(true, "pl", false)]
    public async Task Stage3FOriginalVideoAppliesFromSharedEditorAndRoundTripsInPreset(bool modern, string language, bool keep)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        var opening = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a);
        YtDlpMediaIntent? edited;
        using (var host = ModernFormsTestHost.Create())
        using (var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true))
        using (var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, null,
            new(), new(), PreferredVideoContainer.Auto, opening))
        {
            var shell = host.Show(owner, 1100, 780);
            var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = form.Controls.OfType<Panel>().Single();
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = keep ? "-k" : "--no-keep-video");
            Click(host, root, "AdvancedOptionFind");
            var picker = Find<ComboBox>(root, "MediaOptions.KeepVideo");
            Assert.Equal(services.Localization["MediaOptions.KeepVideo"], picker.AccessibleName);
            Ui(host, () => picker.SelectedIndex = keep ? 1 : 2);
            var outputText = services.Localization[keep ? "MediaOptions.KeepVideoDisk" : "MediaOptions.KeepVideoAudioOnly"];
            Assert.Contains(Descendants(root).OfType<Control>(), control => control.Text.Contains(outputText, StringComparison.Ordinal));
            Click(host, root, "AdvancedOptionsApply");
            Pump(host, () => modal.IsClosed);
            edited = form.Media;
            Assert.Equal(keep, edited?.KeepVideo);
            host.Dispatcher.ThrowUnhandledExceptions();
        }

        var library = services.DownloadPresets;
        var saved = await library.SaveAsync(null, "Stage 3F fixture", new(Media: edited));
        var read = Assert.Single(await new DownloadPresetLibrary(services.Paths).ReadAsync(), entry => entry.Id == saved.Id);
        Assert.Equal(edited, read.Options.Media);
        var portable = System.IO.Path.Combine(services.Paths.RootDirectory, "keep-video-preset.json");
        await DownloadPresetLibrary.WritePortableAsync(portable, read, default);
        Assert.Equal(edited, (await DownloadPresetLibrary.ReadPortableAsync(portable, default)).Options.Media);
        await services.ShutdownAsync();
    }

    [Fact]
    public void Stage3DOptionsResolveLabelsInEveryPublishedLocale()
    {
        var catalog = new LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("Expert.", StringComparison.Ordinal) ||
            key is "Advanced.Level" or "Advanced.Category" or "Advanced.Basic" or "Advanced.Advanced" or
                "Advanced.Output" or "Preset.Import" or "Preset.Export" or "Preset.LocalProfile").ToArray();
        foreach (var language in catalog.AvailableLanguages)
        {
            var localized = new LocalizationService(language);
            foreach (var key in keys)
            {
                var resources = localized.GetResources(language);
                Assert.Equal(resources.GetValueOrDefault(key, catalog[key]), localized[key]);
                Assert.False(string.IsNullOrWhiteSpace(localized[key]));
            }
        }
    }

    [Fact]
    public void Stage3EFeaturesHaveExplicitResourcesInEveryPublishedLocale()
    {
        string[] keys =
        [
            "Advanced.ChangedOnly", "Advanced.NoChanges", "Expert.ImportConfig", "Expert.ReviewConfig",
            "Expert.ClearConfig", "Expert.ManagedDeno", "Expert.DenoUnavailable", "Expert.ConfigReviewNeeded",
            "Expert.ConfigChanged", "Expert.ConfigScope", "Expert.ReportInvalid", "Expert.ConsoleLayout",
            "OutputOptions.Thumbnail", "OutputOptions.AllThumbnails", "OutputOptions.ThumbnailFormat",
            "OutputOptions.ThumbnailFormatRequiresOutput", "Transfer.Continue", "Transfer.UnverifiedResume",
            "Transfer.UnverifiedHttpResponse", "Transfer.UnverifiedHttpRedirect",
            "MediaOptions.KeepVideo", "MediaOptions.KeepVideoYes", "MediaOptions.KeepVideoNo",
            "MediaOptions.KeepVideoDisk", "MediaOptions.KeepVideoAudioOnly", "MediaOptions.KeepVideoScope", "MediaOptions.KeepVideoMissing"
        ];
        var catalog = new LocalizationService("en");
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"{language}: {key}"));
        }
    }

    [Fact]
    public async Task Stage3DExpertWindowReviewsArgumentsBeforeRun()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Localization.SetLanguage("pl");
        using (var host = ModernFormsTestHost.Create())
        {
            // Install the dispatcher before a theme change can synchronously wait for it.
            services.Appearance.Initialize();
            using var owner = new Form();
            using var form = new YtDlpExpertForm(services);
            var shell = host.Show(owner, 1100, 850);
            var modal = host.ShowDialog(form, shell, new TestViewport(980, 740));
            var root = form.Controls.OfType<Panel>().Single();
            var input = Find<TextBox>(root, "ExpertArguments");
            var run = Find<Button>(root, "ExpertRun");
            var stdout = Find<TextBox>(root, "ExpertStdout");
            Assert.True(Find<ComboBox>(root, "ExpertCatalog").Right < Find<Button>(root, "ExpertInsert").Left);
            Ui(host, () => input.Text = "--config-locations ignored.txt");
            Assert.False(run.Enabled);
            Ui(host, () => input.Text = "--list-formats https://example.invalid/video");
            Assert.True(run.Enabled);
            var initialWidth = stdout.Width;
            Click(host, root, "ExpertConsoleLayout");
            Pump(host, () => stdout.Width > initialWidth);
            if (Environment.GetEnvironmentVariable("MTD_STAGE3D_UI") is { Length: > 0 } evidence)
            {
                Directory.CreateDirectory(evidence);
                using var capture = modal.CaptureRenderedSnapshot();
                File.WriteAllBytes(System.IO.Path.Combine(evidence, "expert-pl.png"), capture.EncodePng());
            }
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
        }
        await services.ShutdownAsync();
    }

    [Theory]
    [InlineData(false, "en", AppThemeMode.Light, 1.0)]
    [InlineData(true, "pl", AppThemeMode.Dark, 1.0)]
    [InlineData(true, "pl", AppThemeMode.Dark, 2.25)]
    public async Task Stage3DOptionsKeepValuesAcrossLevelsAndFindNativeAlias(bool modern, string language, AppThemeMode theme, double scale)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(theme);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        using (var host = ModernFormsTestHost.Create())
        using (var shell = new MainForm(services, classicUi: !modern, backgroundActivation: true))
        {
            var window = host.Show(shell, 1100, 780);
            using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, null,
                new(), new(), PreferredVideoContainer.Auto, new(Audio: YtDlpAudioFormat.Mp3, AudioQuality: "96K"));
            var modal = host.ShowDialog(form, window, new TestViewport(690, 690, scale));
            var root = form.Controls.OfType<Panel>().Single();
            var mode = Find<ComboBox>(root, "DownloadOptionsLevel");
            var search = Find<TextBox>(root, "AdvancedOptionSearch");
            Assert.Equal(0, mode.SelectedIndex);
            Assert.DoesNotContain(Descendants(root).OfType<TextBox>(), control => control.AccessibleAutomationId == "MediaOptions.Quality");
            Ui(host, () => search.Text = "--audio-quality");
            Click(host, root, "AdvancedOptionFind");
            var editor = Find<TextBox>(root, "MediaOptions.Quality");
            Assert.Equal("96K", editor.Text);
            Ui(host, () =>
            {
                editor.Text = "128K";
                mode.SelectedIndex = 1;
                Find<CheckBox>(root, "AdvancedChangedOnly").Checked = true;
                Assert.DoesNotContain(Descendants(root).OfType<ComboBox>(), control => control.AccessibleAutomationId == "MediaOptions.Remux");
                Assert.Equal("128K", Find<TextBox>(root, "MediaOptions.Quality").Text);
                Find<CheckBox>(root, "AdvancedChangedOnly").Checked = false;
                Find<ComboBox>(root, "DownloadOptionsCategory").SelectedIndex = 4;
                mode.SelectedIndex = 0;
            });
            Click(host, root, "AdvancedOptionFind");
            Assert.Equal("128K", Find<TextBox>(root, "MediaOptions.Quality").Text);
            if (Environment.GetEnvironmentVariable("MTD_STAGE3D_UI") is { Length: > 0 } evidence)
            {
                Directory.CreateDirectory(evidence);
                using var capture = modal.CaptureRenderedSnapshot();
                File.WriteAllBytes(System.IO.Path.Combine(evidence, $"options-{language}-{(int)(scale * 100)}.png"), capture.EncodePng());
            }
            Click(host, root, "AdvancedResetEdit");
            Assert.Equal("96K", Find<TextBox>(root, "MediaOptions.Quality").Text);
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        await services.ShutdownAsync();
    }
}
