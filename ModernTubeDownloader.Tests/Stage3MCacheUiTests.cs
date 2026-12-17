using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "en")]
    [InlineData(true, "pl")]
    [Trait("Fixture", "Stage3MUI")]
    public async Task ExpertShowsTheEffectiveModeAndRequiresACleanupReview(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        var cache = new ExpertCache(services.Paths);
        var scope = Stage3MCacheTests.Older;
        await Stage3MCacheTests.SeedAsync(cache, scope, 1);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            using var expert = new YtDlpExpertForm(services);
            var shell = host.Show(owner, 1120, 820);
            var cli = host.ShowDialog(expert, shell, new TestViewport(715, 761));
            var controls = Root(expert);
            Assert.Equal(services.Localization["ExpertCache.Title"], Find<Button>(controls, "ExpertCacheSettings").Text);
            var arguments = Find<TextBox>(controls, "ExpertArguments");
            var preview = Find<TextBox>(controls, "ExpertPreview");
            Ui(host, () => arguments.Text = "--print id -- https://example.test/clip.mp4");
            Assert.Contains("--no-cache-dir", preview.Text);
            services.Settings.Current.ExpertCacheEnabled = true;
            Ui(host, () => arguments.Text = "--print title -- https://example.test/clip.mp4");
            Assert.Contains("--cache-dir <expert-session>", preview.Text);
            Assert.DoesNotContain(services.Paths.RootDirectory, preview.Text);
            Ui(host, () => arguments.Text = "--no-cache-dir --print title -- https://example.test/clip.mp4");
            Assert.Contains("--no-cache-dir", preview.Text);

            using var first = new ExpertCacheForm(cache, scope, services.Localization, enabled: true);
            host.ShowDialog(first, cli, new TestViewport(675, 500));
            var firstRoot = Root(first);
            Pump(host, () => Find<TextBox>(firstRoot, "ExpertCacheInventory").Text.Contains(services.Localization["ExpertCache.Entry.Approved"]));
            Assert.False(Find<Button>(firstRoot, "ExpertCacheConfirm").Enabled);
            Click(host, firstRoot, "ExpertCacheReview");
            Pump(host, () => Find<Button>(firstRoot, "ExpertCacheConfirm").Enabled);
            Ui(host, first.Close);
            Assert.Single(Directory.GetFiles(System.IO.Path.Combine(services.Paths.RootDirectory, "expert-cache", scope.RuntimeSha256)));

            using var second = new ExpertCacheForm(cache, scope, services.Localization, enabled: false);
            host.ShowDialog(second, cli, new TestViewport(675, 500));
            var secondRoot = Root(second);
            Pump(host, () => Find<Button>(secondRoot, "ExpertCacheReview").Enabled);
            Click(host, secondRoot, "ExpertCacheReview");
            Pump(host, () => Find<Button>(secondRoot, "ExpertCacheConfirm").Enabled);
            var bucket = System.IO.Path.Combine(services.Paths.RootDirectory, "expert-cache", scope.RuntimeSha256);
            var foreign = System.IO.Path.Combine(bucket, "late.keep");
            File.WriteAllText(foreign, "not part of the approval");
            Click(host, secondRoot, "ExpertCacheConfirm");
            Pump(host, () => !Find<Button>(secondRoot, "ExpertCacheConfirm").Enabled &&
                Find<TextBox>(secondRoot, "ExpertCacheInventory").Text.Contains(services.Localization["ExpertCache.Entry.Removed"]) &&
                Find<TextBox>(secondRoot, "ExpertCacheInventory").Text.Contains(services.Localization["ExpertCache.Entry.Unowned"]));
            Assert.False(Find<Button>(secondRoot, "ExpertCacheConfirm").Enabled);
            Ui(host, second.Close);
            Ui(host, expert.Close);
            Assert.Equal(foreign, Assert.Single(Directory.GetFiles(bucket)));
            Assert.Equal("not part of the approval", File.ReadAllText(foreign));
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    [Trait("Fixture", "Stage3MUI")]
    public void CacheStringsCoverEveryActiveLanguage()
    {
        var catalog = new ModernTubeDownloader.Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("ExpertCache.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(22, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), $"{language}: {key}"));
        }
    }
}
