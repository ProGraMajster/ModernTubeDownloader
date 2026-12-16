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
    [InlineData(false, "en")]
    [InlineData(true, "pl")]
    [Trait("Fixture", "Stage3I")]
    public async Task CommentsRequiresExplicitJsonAndShowsTheOutputBeforeApproval(bool modern, string language)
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
                new VideoMetadata { Id = "mtd3i000001", Title = "Test", WebpageUrl = "https://www.youtube.com/watch?v=mtd3i000001" },
                new(), new(), PreferredVideoContainer.Auto, new YtDlpMediaIntent(Output: new(Template: "one.%(ext)s", Metadata: false)));
            var shell = host.Show(owner, 1100, 780);
            var modal = host.ShowDialog(form, shell, new TestViewport(690, 690));
            var root = form.Controls.OfType<Panel>().Single();
            Ui(host, () => Find<TextBox>(root, "AdvancedOptionSearch").Text = "--get-comments");
            Click(host, root, "AdvancedOptionFind");
            var choice = Find<ComboBox>(root, "Comments.Write");
            Ui(host, () => choice.SelectedIndex = 1);
            Click(host, root, "AdvancedOptionsApply");
            Assert.False(modal.IsClosed);
            Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text == services.Localization["Comments.RequiresJson"]);
            Click(host, root, "CommentsEnableJson");
            Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text.Contains("one.json") && label.Text.Contains("100"));
            Click(host, root, "AdvancedOptionsApply");
            Pump(host, () => modal.IsClosed);
            Assert.True(form.Media?.Output?.Comments);
            Assert.True(form.Media?.Output?.Metadata);
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public void CommentAndMkvResourcesExistInEveryActiveLanguage()
    {
        var catalog = new ModernTubeDownloader.Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("Comments.", StringComparison.Ordinal) ||
            key.StartsWith("Mkv.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(29, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"{language}: {key}"));
        }
    }
}
