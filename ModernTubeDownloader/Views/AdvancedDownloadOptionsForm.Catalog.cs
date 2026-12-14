using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private readonly ComboBox catalogMode = new() { AccessibleAutomationId = "DownloadOptionsLevel" };
    private readonly ComboBox categoryPicker = new() { AccessibleAutomationId = "DownloadOptionsCategory" };
    private readonly Label optionContext = AppUi.Muted();
    private readonly Dictionary<Control, (string Key, Control Editor)> catalogFields = new();
    private readonly List<(int Start, string Key, bool Basic)> workflowCategories = [];
    private CatalogCategory[] categories = [];
    private CatalogCategory? currentCategory;
    private Control? lastMatch;
    private bool currentBasic;
    private bool switchingCategory;

    private void InitializeCatalog()
    {
        var anchors = new (int Start, string Key, bool Basic)[]
        {
            (0, "Settings.Subtitles", true), (520, "Settings.SponsorBlock", false),
            (712, "Network.Authentication", false), (774, "MediaOptions.Title", true),
            (1500, "Advanced.Output", false), (2176, "PostOptions.Title", false)
        }.Concat(workflowCategories).OrderBy(row => row.Start).ToArray();
        var controls = content.Controls.Cast<Control>().ToArray();
        categories = anchors.Select((row, index) =>
        {
            var end = index + 1 == anchors.Length ? WorkflowControlsBottom : anchors[index + 1].Start;
            return new CatalogCategory(row.Key, row.Basic, controls.Where(control => control.Top >= row.Start && control.Top < end)
                .OrderBy(control => control.Top).Select(control => new CatalogRow(control, control.Top - row.Start)).ToArray());
        }).Where(category => category.Rows.Length > 0).ToArray();

        AppUi.Input(catalogMode);
        AppUi.Input(categoryPicker);
        catalogMode.AccessibleName = text["Advanced.Level"];
        categoryPicker.AccessibleName = text["Advanced.Category"];
        catalogMode.Items.Add(text["Advanced.Basic"]);
        catalogMode.Items.Add(text["Advanced.Advanced"]);
        catalogMode.SelectedIndexChanged += (_, _) => SelectCatalogCategory();
        categoryPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!switchingCategory && categoryPicker.SelectedItem is LocalizedOption<CatalogCategory> choice) ShowCatalogCategory(choice.Value);
        };
        catalogMode.SelectedIndex = 0;
        SelectCatalogCategory();
        Disposed += (_, _) =>
        {
            foreach (var row in categories.SelectMany(category => category.Rows))
                if (row.Control.Parent is null) row.Control.Dispose();
        };
    }

    private void SelectCatalogCategory(CatalogCategory? requested = null)
    {
        var choices = categories.Where(category => catalogMode.SelectedIndex == 1 || category.Basic).ToArray();
        var selected = requested is not null && choices.Contains(requested) ? requested : choices[0];
        switchingCategory = true;
        categoryPicker.Items.Clear();
        foreach (var category in choices) categoryPicker.Items.Add(new LocalizedOption<CatalogCategory>(category, text[category.Key]));
        categoryPicker.SelectedIndex = Array.IndexOf(choices, selected);
        switchingCategory = false;
        ShowCatalogCategory(selected);
    }

    private void ShowCatalogCategory(CatalogCategory category)
    {
        var basic = catalogMode.SelectedIndex == 0;
        if (currentCategory?.Equals(category) == true && currentBasic == basic) return;
        currentCategory = category;
        currentBasic = basic;
        content.Controls.Clear();
        foreach (var row in category.Rows.Where(row => !basic || IsBasicRow(category, row)))
        {
            row.Control.Top = row.Top + 12 - (basic && category.Key == "MediaOptions.Title" && row.Top >= 532 ? 372 : 0);
            content.Controls.Add(row.Control);
        }
        optionContext.Text = text[category.Key];
        if (scroll.Parent is not null)
        {
            LayoutControls();
            scroll.ScrollControlIntoView(category.Rows[0].Control);
        }
    }

    private void FindCatalogOption()
    {
        var term = optionSearch.Text.Trim();
        if (term.Length == 0) return;
        var comparison = text.Culture.CompareInfo;
        bool Contains(string? value) => value is not null && comparison.IndexOf(value, term,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        var rows = categories.SelectMany(category => category.Rows.Select(row => (category, row)));
        var aliasesOnly = term.StartsWith('-');
        var targets = rows.Where(item => item.row.Control is Label or CheckBox &&
                (Contains(Aliases(item.row.Control)) || !aliasesOnly &&
                    (Contains(item.row.Control.Text) || item.row == item.category.Rows[0] && Contains(text[item.category.Key]))))
            .ToArray();
        if (targets.Length == 0)
        {
            feedback.Text = text["Advanced.NoMatchingOption"];
            return;
        }
        var index = Array.FindIndex(targets, item => item.row.Control == lastMatch);
        var target = targets[(index + 1) % targets.Length];
        if (!target.category.Basic || !IsBasicRow(target.category, target.row)) catalogMode.SelectedIndex = 1;
        SelectCatalogCategory(target.category);
        lastMatch = target.row.Control;
        var aliases = Aliases(target.row.Control);
        optionContext.Text = string.IsNullOrEmpty(aliases) ? target.row.Control.Text ?? "" :
            $"{target.row.Control.Text}  ·  {aliases}";
        feedback.Text = string.Empty;
        if (catalogFields.TryGetValue(target.row.Control, out var field) && field.Editor.CanSelect) field.Editor.Select();
        scroll.ScrollControlIntoView(target.row.Control);
    }

    private static bool IsBasicRow(CatalogCategory category, CatalogRow row) =>
        category.Key != "MediaOptions.Title" || row.Top < 160 || row.Top is >= 532 and < 650;

    private string? Aliases(Control control)
    {
        if (!catalogFields.TryGetValue(control, out var field) || !catalogSpellings.TryGetValue(field.Key, out var native)) return null;
        return string.Join(" / ", native.Split(' ').SelectMany(spelling =>
            YtDlpOptionCatalog.ReviewedLegacy.FindExact(spelling)?.Spellings ?? []).Distinct(StringComparer.Ordinal));
    }

    private static readonly Dictionary<string, string> catalogSpellings = new(StringComparer.Ordinal)
    {
        ["MediaOptions.Mode"] = "--format", ["MediaOptions.Format"] = "--format", ["MediaOptions.Sort"] = "--format-sort",
        ["MediaOptions.Merge"] = "--merge-output-format", ["MediaOptions.Remux"] = "--remux-video",
        ["MediaOptions.Recode"] = "--recode-video", ["MediaOptions.Audio"] = "--extract-audio --audio-format",
        ["MediaOptions.Quality"] = "--audio-quality", ["MediaOptions.MultipleVideo"] = "--video-multistreams --no-video-multistreams",
        ["MediaOptions.MultipleAudio"] = "--audio-multistreams --no-audio-multistreams",
        ["MediaOptions.Availability"] = "--check-formats --no-check-formats", ["MediaOptions.Fixup"] = "--fixup",
        ["MediaOptions.DynamicDash"] = "--allow-dynamic-mpd --ignore-dynamic-mpd", ["MediaOptions.SplitHls"] = "--hls-split-discontinuity --no-hls-split-discontinuity",
        ["Selection.Items"] = "--playlist-items", ["Selection.Match"] = "--match-filters", ["Selection.Limit"] = "--max-downloads",
        ["Selection.Lazy"] = "--lazy-playlist", ["Archive.Mode"] = "--download-archive --no-download-archive",
        ["Transfer.Fragments"] = "--concurrent-fragments", ["Transfer.Rate"] = "--limit-rate", ["Transfer.Continue"] = "--continue --no-continue",
        ["Transfer.HttpRetries"] = "--retries", ["Transfer.FileRetries"] = "--file-access-retries", ["Transfer.FragmentRetries"] = "--fragment-retries",
        ["Transfer.RetrySleep"] = "--retry-sleep", ["Transfer.Chunk"] = "--http-chunk-size",
        ["Network.Proxy"] = "--proxy", ["Network.Address"] = "--source-address", ["Network.Timeout"] = "--socket-timeout",
        ["Network.Language"] = "--add-headers", ["Network.ExtractorProfile"] = "--use-extractors",
        ["OutputOptions.Template"] = "--output", ["OutputOptions.Thumbnail"] = "--write-thumbnail --no-write-thumbnail",
        ["PostOptions.EmbedMetadata"] = "--embed-metadata --no-embed-metadata", ["PostOptions.Split"] = "--split-chapters --no-split-chapters"
    };

    private sealed record CatalogRow(Control Control, int Top);
    private sealed record CatalogCategory(string Key, bool Basic, CatalogRow[] Rows);
}
