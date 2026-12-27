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
    private readonly CheckBox changedOnly = new() { AccessibleAutomationId = "AdvancedChangedOnly" };
    private readonly Button resetEdit = new() { AccessibleAutomationId = "AdvancedResetEdit" };
    private readonly Dictionary<Control, (string Key, Control Editor)> catalogFields = new();
    private readonly Dictionary<Control, object> openingValues = new();
    private readonly List<(int Start, string Key, bool Basic)> workflowCategories = [];
    private CatalogCategory[] categories = [];
    private CatalogCategory? currentCategory;
    private Control? lastMatch;
    private bool currentBasic;
    private bool showingChanges;
    private bool switchingCategory;
    private Control? focusedEditor;

    private void InitializeCatalog()
    {
        var anchors = new (int Start, string Key, bool Basic)[]
        {
            (0, "Settings.Subtitles", true), (520, "Settings.SponsorBlock", false),
            (712, "Network.Authentication", false), (774, "MediaOptions.Title", true),
            (1500, "Advanced.Output", false), (2240, "PostOptions.Title", false)
        }.Concat(workflowCategories).OrderBy(row => row.Start).ToArray();
        var controls = content.Controls.Cast<Control>().ToArray();
        categories = anchors.Select((row, index) =>
        {
            var end = index + 1 == anchors.Length ? WorkflowControlsBottom : anchors[index + 1].Start;
            return new CatalogCategory(row.Key, row.Basic, controls.Where(control => serverControls.Contains(control)
                ? row.Key == "Settings.SponsorBlock" : control.Top >= row.Start && control.Top < end)
                .OrderBy(control => control.Top).Select(control => new CatalogRow(control, control.Top - row.Start)).ToArray());
        }).Where(category => category.Rows.Length > 0).ToArray();

        AppUi.Input(catalogMode);
        AppUi.Input(categoryPicker);
        catalogMode.AccessibleName = text["Advanced.Level"];
        categoryPicker.AccessibleName = text["Advanced.Category"];
        changedOnly.Text = text["Advanced.ChangedOnly"];
        changedOnly.AccessibleName = changedOnly.Text;
        AppUi.BindForeground(changedOnly);
        resetEdit.Text = text["Appearance.ResetToken"];
        resetEdit.Enabled = false;
        AppUi.Secondary(resetEdit);
        foreach (var editor in controls.Where(control => ReadEditor(control) is not null))
        {
            openingValues.Add(editor, ReadEditor(editor)!);
            editor.GotFocus += (_, _) => ReviewEditor(editor);
        }
        changedOnly.CheckedChanged += (_, _) => SelectCatalogCategory(currentCategory);
        resetEdit.Click += (_, _) => ResetCurrentEditor();
        catalogMode.Items.Add(text["Advanced.Basic"]);
        catalogMode.Items.Add(text["Advanced.Advanced"]);
        catalogMode.SelectedIndexChanged += (_, _) => SelectCatalogCategory();
        categoryPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!switchingCategory && categoryPicker.SelectedItem is LocalizedOption<CatalogCategory> choice) ShowCatalogCategory(choice.Value);
        };
        catalogMode.SelectedIndex = analysisOnly || reviewedDiscovery ? 1 : 0;
        SelectCatalogCategory(analysisOnly || reviewedDiscovery ? categories.Single(c => c.Key == "Network.Title") : null);
        Disposed += (_, _) =>
        {
            foreach (var row in categories.SelectMany(category => category.Rows))
                if (row.Control.Parent is null) row.Control.Dispose();
        };
    }

    private void SelectCatalogCategory(CatalogCategory? requested = null)
    {
        var advanced = catalogMode.SelectedIndex == 1;
        changedOnly.Enabled = advanced;
        var choices = categories.Where(category => advanced || category.Basic).ToArray();
        if (advanced && changedOnly.Checked)
        {
            var edited = choices.Where(category => category.Rows.Any(IsChanged)).ToArray();
            if (edited.Length > 0) choices = edited;
        }
        var selected = requested is not null && choices.Contains(requested) ? requested : choices[0];
        switchingCategory = true;
        categoryPicker.Items.Clear();
        foreach (var category in choices) categoryPicker.Items.Add(new LocalizedOption<CatalogCategory>(category, text[category.Key]));
        categoryPicker.SelectedIndex = Array.IndexOf(choices, selected);
        switchingCategory = false;
        ShowCatalogCategory(selected, refresh: true);
    }

    private void ShowCatalogCategory(CatalogCategory category, bool refresh = false)
    {
        var basic = catalogMode.SelectedIndex == 0;
        var changed = !basic && changedOnly.Checked;
        if (!refresh && currentCategory?.Equals(category) == true && currentBasic == basic && showingChanges == changed) return;
        currentCategory = category;
        currentBasic = basic;
        showingChanges = changed;
        focusedEditor = null;
        resetEdit.Enabled = false;
        content.Controls.Clear();
        foreach (var row in category.Rows.Where(row => (!basic || IsBasicRow(category, row)) && (!changed || IsChanged(row))))
        {
            content.Controls.Add(row.Control);
            if (analysisOnly && row.Control == routeConsent) break;
        }
        optionContext.Text = content.Controls.Count == 0 ? text["Advanced.NoChanges"] : text[category.Key];
        if (scroll.Parent is not null)
        {
            LayoutControls();
            if (content.Controls.Count > 0) scroll.ScrollControlIntoView(content.Controls[0]);
        }
    }

    private void FindCatalogOption()
    {
        var term = optionSearch.Text.Trim();
        if (term.Length == 0) return;
        if (term.Equals("--no-force-overwrites", StringComparison.OrdinalIgnoreCase) ||
            term.Equals(text["Refresh.Action"], StringComparison.OrdinalIgnoreCase))
        {
            feedback.Text = text["Refresh.Search"];
            LayoutControls();
            return;
        }
        var comparison = text.Culture.CompareInfo;
        bool Contains(string? value) => value is not null && comparison.IndexOf(value, term,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        var rows = categories.SelectMany(category => category.Rows.Select(row => (category, row)));
        var aliasesOnly = term.StartsWith('-');
        // A known option names one group. In particular -r and -R differ, and --date
        // must not cycle through --dateafter and --datebefore on repeated searches.
        var exact = aliasesOnly ? YtDlpOptionCatalog.ReviewedLegacy.FindExact(term) : null;
        bool MatchesAlias(Control control) => exact is null ? Contains(Aliases(control)) :
            catalogFields.TryGetValue(control, out var field) && catalogSpellings.TryGetValue(field.Key, out var native) &&
            native.Split(' ').Any(spelling => exact.Spellings.Contains(spelling));
        var targets = rows.Where(item => (!showingChanges || IsChanged(item.row)) && item.row.Control is Label or CheckBox &&
                (MatchesAlias(item.row.Control) || !aliasesOnly &&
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
        feedback.Text = string.Empty;
        var editor = EditorFor(target.row.Control);
        if (editor.CanSelect) editor.Select();
        if (openingValues.ContainsKey(editor)) ReviewEditor(editor);
        else optionContext.Text = string.IsNullOrEmpty(aliases) ? target.row.Control.Text ?? "" : $"{target.row.Control.Text}  ·  {aliases}";
        scroll.ScrollControlIntoView(target.row.Control);
    }

    private Control EditorFor(Control control) => catalogFields.TryGetValue(control, out var field) ? field.Editor : control;

    private bool IsChanged(CatalogRow row)
    {
        if (row.Control == routeNotice || row.Control == routeConsent)
            return verificationProxy?.Text.Length > 0 || automaticXff?.SelectedIndex == 1;
        var editor = EditorFor(row.Control);
        return openingValues.TryGetValue(editor, out var value) && !Equals(value, ReadEditor(editor));
    }

    private static object? ReadEditor(Control editor) => editor switch
    {
        TextBox box => box.Text,
        ComboBox picker => picker.SelectedIndex,
        CheckBox check => check.Checked,
        _ => null
    };

    private void ReviewEditor(Control editor)
    {
        focusedEditor = editor;
        resetEdit.Enabled = true;
        var label = catalogFields.FirstOrDefault(entry => entry.Value.Editor == editor).Key;
        var name = label?.Text ?? editor.Text;
        var aliases = label is null ? null : Aliases(label);
        optionContext.Text = string.IsNullOrEmpty(aliases) ? name : $"{name}  ·  {aliases}";
    }

    private void ResetCurrentEditor()
    {
        if (focusedEditor is not { } editor || !openingValues.TryGetValue(editor, out var value)) return;
        switch (editor)
        {
            case TextBox box when value is string textValue: box.Text = textValue; break;
            case ComboBox picker when value is int selected: picker.SelectedIndex = selected; break;
            case CheckBox check when value is bool enabled: check.Checked = enabled; break;
        }
        if (showingChanges) SelectCatalogCategory(currentCategory);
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
        ["MediaOptions.KeepVideo"] = "--keep-video --no-keep-video",
        ["MediaOptions.WorkingAudio"] = "--post-overwrites --no-post-overwrites",
        ["Expert.PresetTitle"] = "--preset-alias",
        ["MediaOptions.Quality"] = "--audio-quality", ["MediaOptions.MultipleVideo"] = "--video-multistreams --no-video-multistreams",
        ["MediaOptions.MultipleAudio"] = "--audio-multistreams --no-audio-multistreams",
        ["MediaOptions.Availability"] = "--check-formats --no-check-formats", ["MediaOptions.Fixup"] = "--fixup",
        ["MediaOptions.DynamicDash"] = "--allow-dynamic-mpd --ignore-dynamic-mpd", ["MediaOptions.SplitHls"] = "--hls-split-discontinuity --no-hls-split-discontinuity",
        ["Selection.Items"] = "--playlist-items", ["Selection.Match"] = "--match-filters --no-match-filters",
        ["Selection.BreakRule"] = "--break-match-filters --no-break-match-filters", ["Selection.Limit"] = "--max-downloads",
        ["Selection.Errors"] = "--skip-playlist-after-errors", ["Selection.FailFast"] = "--abort-on-error --no-abort-on-error",
        ["Selection.Random"] = "--playlist-random", ["Archive.Stop"] = "--break-on-existing --no-break-on-existing",
        ["Selection.MinimumBytes"] = "--min-filesize", ["Selection.MaximumBytes"] = "--max-filesize",
        ["Selection.Date"] = "--date", ["Selection.DateAfter"] = "--dateafter", ["Selection.DateBefore"] = "--datebefore",
        ["Selection.Age"] = "--age-limit",
        ["Selection.BreakPerInput"] = "--break-per-input --no-break-per-input",
        ["Selection.Lazy"] = "--lazy-playlist --no-lazy-playlist", ["Archive.Mode"] = "--download-archive --no-download-archive",
        ["Transfer.Fragments"] = "--concurrent-fragments", ["Transfer.Rate"] = "--limit-rate", ["Transfer.Continue"] = "--continue --no-continue",
        ["Transfer.HttpRetries"] = "--retries", ["Transfer.FileRetries"] = "--file-access-retries", ["Transfer.FragmentRetries"] = "--fragment-retries",
        ["Transfer.RetrySleep"] = "--retry-sleep", ["Transfer.Chunk"] = "--http-chunk-size",
        ["Network.Proxy"] = "--proxy", ["Network.Address"] = "--source-address", ["Network.Timeout"] = "--socket-timeout",
        ["Network.AutoXff"] = "--xff", ["Network.Verification"] = "--geo-verification-proxy",
        ["Network.Language"] = "--add-headers", ["Network.ExtractorProfile"] = "--use-extractors",
        ["OutputOptions.Template"] = "--output", ["OutputOptions.Thumbnail"] = "--write-thumbnail --no-write-thumbnail",
        ["OutputOptions.ThumbnailFormat"] = "--convert-thumbnails",
        ["OutputOptions.PlaylistMetafiles"] = "--write-playlist-metafiles --no-write-playlist-metafiles",
        ["PostOptions.EmbedMetadata"] = "--embed-metadata --no-embed-metadata", ["PostOptions.Split"] = "--split-chapters --no-split-chapters",
        ["Comments.Write"] = "--write-comments --get-comments --no-write-comments --no-get-comments",
        ["SponsorServer.Title"] = "--sponsorblock-api",
        ["PostOptions.Keyframes"] = "--force-keyframes-at-cuts --no-force-keyframes-at-cuts",
        ["SponsorCut.Method"] = "--sponsorblock-mark --sponsorblock-remove",
        ["CommentOptions.Order"] = "--extractor-args youtube comment_sort",
        ["CommentOptions.Total"] = "--extractor-args youtube max_comments",
        ["CommentOptions.Replies"] = "--extractor-args youtube max_comments"
    };

    private sealed record CatalogRow(Control Control, int Top);
    private sealed record CatalogCategory(string Key, bool Basic, CatalogRow[] Rows);
}
