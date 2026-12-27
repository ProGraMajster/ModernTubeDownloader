using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData("pl")] [InlineData("en")]
    public async Task OptionAliasesFocusTheSameEditorAsItsLabelAndPreserveRouteRestrictions(string language)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var text = services.Localization;
        text.SetLanguage(language);
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            using var owner = new Form();
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current, null,
                new(), new(), PreferredVideoContainer.Auto);
            var modal = host.ShowDialog(form, host.Show(owner, 1200, 900), new TestViewport(690, 690));
            var root = Root(form);
            var search = Find<TextBox>(root, "AdvancedOptionSearch");
            void Search(string query)
            {
                Ui(host, () => { search.Select(); search.Text = query; });
                Click(host, root, "AdvancedOptionFind");
            }

            foreach (var (key, option) in new[]
            {
                ("Selection.Date", "--date"), ("Selection.MinimumBytes", "--min-filesize"),
                ("Selection.Age", "--age-limit"), ("Selection.MaximumBytes", "--max-filesize"),
                ("Selection.DateBefore", "--datebefore"), ("Selection.DateAfter", "--dateafter"),
                ("Selection.Items", "--playlist-items"), ("Selection.Match", "--match-filters"),
                ("Selection.Lazy", "--lazy-playlist"), ("Selection.Lazy", "--no-lazy-playlist"),
                ("Transfer.Rate", "--limit-rate")
            })
            {
                Search(text[key]);
                var editor = Find<Control>(root, key);
                Assert.True(editor.Enabled && editor.Focused, key);
                foreach (var alias in YtDlpOptionCatalog.ReviewedLegacy.FindExact(option)!.Spellings)
                {
                    Search(alias);
                    Assert.Same(editor, Find<Control>(root, key));
                    Assert.True(editor.Focused, alias);
                    Assert.Contains(Descendants(root).OfType<Label>(), label =>
                        label.Text.StartsWith(text[key], StringComparison.Ordinal) && label.Text.Contains(alias));
                    if (alias == "--date")
                    {
                        Search(alias);
                        Assert.True(editor.Focused, "An exact date lookup must not cycle to a different date constraint.");
                    }
                    var error = Assert.Throws<ArgumentException>(() =>
                        YtDlpExpertPolicy.Resolve([alias, "1", "--simulate", "https://example.test/fixture"]));
                    Assert.Equal("Expert.Blocked", error.Message);
                }
            }

            Search("--min-filesize");
            var minimum = Find<TextBox>(root, "Selection.MinimumBytes");
            Ui(host, () => minimum.Text = "1024");
            Search("--limit-rate");
            Search(text["Selection.MinimumBytes"]);
            Assert.Equal("1024", minimum.Text);
            Click(host, root, "AdvancedResetEdit");
            Assert.Empty(minimum.Text);

            foreach (var (query, key) in new[] { ("-R", "Transfer.HttpRetries"), ("--retries", "Transfer.HttpRetries"),
                ("--fragment-retries", "Transfer.FragmentRetries"), ("--http-chunk-size", "Transfer.Chunk") })
            {
                Search(query);
                Assert.False(Find<TextBox>(root, key).Enabled);
                Assert.Contains(Descendants(root).OfType<Label>(), label =>
                    label.Text.StartsWith(text[key], StringComparison.Ordinal) && label.Text.Contains(query));
            }
            foreach (var query in new[] { "-i", "--no-check-certificates", "--exec", "--config-locations", "--cookies-from-browser" })
            {
                Search(query);
                Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text == text["Advanced.NoMatchingOption"]);
            }
            Search("--no-force-overwrites");
            Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text == text["Refresh.Search"]);
            Click(host, root, "AdvancedOptionsCancel");
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await services.ShutdownAsync(); }
    }
}
