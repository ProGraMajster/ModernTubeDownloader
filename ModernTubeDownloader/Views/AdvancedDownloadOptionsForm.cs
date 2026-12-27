using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm : Form
{
    private readonly LocalizationService text;
    private readonly AppSettings settings;
    private readonly PreferredVideoContainer selectedContainer;
    private readonly Panel root;
    private readonly Panel scroll;
    private readonly Panel content;
    private readonly TextBox optionSearch;
    private readonly Button findOption;
    private readonly CheckBox subtitleEnabled;
    private readonly ComboBox subtitleSource;
    private readonly CheckedListBox subtitleLanguages;
    private readonly TextBox extraLanguages;
    private readonly ComboBox subtitleFormat;
    private readonly CheckBox subtitleEmbed;
    private readonly CheckBox subtitleKeep;
    private readonly ComboBox sponsorMode;
    private readonly TextBox sponsorCategories;
    private readonly Label sponsorWarning;
    private readonly Label feedback;
    private readonly Button accept;
    private readonly Button cancel;
    private readonly ComboBox mediaMode, mediaForce, mediaFree, mediaMerge, mediaRemux, mediaRecode, mediaAudio;
    private readonly TextBox mediaFormat, mediaSort, mediaQuality;
    private readonly ComboBox mediaKeepVideo;
    private readonly ComboBox? workingAudio;
    private readonly Label workingAudioPreview = AppUi.Muted();
    private readonly Label mediaPreview;
    private readonly TextBox outputTemplate, outputPlaceholder, outputLength;
    private readonly ComboBox outputDescription, outputMetadata, outputThumbnail, outputThumbnailFormat, outputPlaylistMetafiles;
    private readonly ComboBox outputComments;
    private readonly ComboBox commentOrder;
    private readonly TextBox commentTotal;
    private readonly ComboBox commentReplies;
    private readonly Label commentsPreview = AppUi.Muted();
    private readonly CheckBox outputEnabled, outputRestrict, outputMtime, outputShortcut, outputAllThumbnails;
    private readonly Label outputPreview;
    private readonly VideoMetadata? outputMetadataPreview;
    private readonly ComboBox postMetadata, postCover, postChapters, postSplit, postKeyframes;
    private readonly TextBox postSelection, postRemove, postTags, postMappings, postReplacements, postSponsorTitle;
    private readonly CheckBox postDisableSponsor;
    private readonly DownloadArchiveService? archiveService;

    public SubtitleOptions Subtitles { get; private set; }
    public SponsorBlockOptions SponsorBlock { get; private set; }
    public YtDlpMediaIntent? Media { get; private set; }

    private readonly bool analysisOnly, ordinaryAttempt, reviewedDiscovery;

    public AdvancedDownloadOptionsForm(LocalizationService text, AppSettings settings, VideoMetadata? metadata,
        SubtitleOptions initialSubtitles, SponsorBlockOptions initialSponsorBlock,
        PreferredVideoContainer selectedContainer, YtDlpMediaIntent? initialMedia = null, DownloadArchiveService? archiveService = null,
        bool allowWorkingAudio = false, ToolManager? presetTools = null,
        SponsorServers? sponsorServers = null, SponsorSelection? initialServer = null, bool localRoute = false,
        bool analysisOnly = false, bool ordinaryAttempt = false, bool reviewedDiscovery = false, bool editTransfer = false)
    {
        this.text = text;
        this.analysisOnly = analysisOnly;
        this.ordinaryAttempt = ordinaryAttempt;
        this.reviewedDiscovery = reviewedDiscovery;
        this.settings = settings;
        this.selectedContainer = selectedContainer;
        this.archiveService = archiveService;
        Subtitles = initialSubtitles.Copy();
        SponsorBlock = initialSponsorBlock.Copy();
        Media = initialMedia;
        Text = text[analysisOnly ? "Network.ForAddress" : "Advanced.Title"];
        AppBranding.Apply(this);
        Size = new System.Drawing.Size(690, 690);
        MinimumSize = new System.Drawing.Size(580, 520);
        AccessibilityObject.AutomationId = "AdvancedDownloadOptionsWindow";
        root = new Panel { Dock = DockStyle.Fill };
        AppUi.BindBackground(root);

        scroll = new AppScrollPanel { AutoScroll = true, AccessibleAutomationId = "AdvancedOptionsScroll" };
        AppUi.BindBackground(scroll);
        content = new Panel { Height = 770 };
        AppUi.Card(content);

        var subtitleHeading = AppUi.Heading(text["Settings.Subtitles"], 17f);
        subtitleHeading.SetBounds(20, 16, 590, 30);
        subtitleEnabled = Check(text["Advanced.DownloadSubtitles"], 54, "AdvancedSubtitlesEnabled");
        subtitleSource = Combo(116, "AdvancedSubtitleSource");
        var sourceLabel = AppUi.Muted();
        sourceLabel.Text = text["Advanced.Source"];
        sourceLabel.SetBounds(20, 94, 170, 22);
        foreach (var source in Enum.GetValues<SubtitleSource>())
            subtitleSource.Items.Add(new LocalizedOption<SubtitleSource>(source, text[$"SubtitleSource.{source}"]));
        Select(subtitleSource, item => item is LocalizedOption<SubtitleSource> option && option.Value == initialSubtitles.Source);

        var languagesLabel = AppUi.Muted();
        languagesLabel.Text = text["Advanced.Languages"];
        languagesLabel.SetBounds(20, 166, 590, 22);
        subtitleLanguages = new CheckedListBox { AccessibleAutomationId = "AdvancedSubtitleLanguages" };
        AppUi.Input(subtitleLanguages);
        subtitleLanguages.SetBounds(20, 190, 590, 122);
        IReadOnlyList<SubtitleTrack> tracks = metadata is null ? [] : SubtitleTrackReader.Read(metadata);
        var available = tracks.Select(track => track.LanguageCode).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        for (var index = 0; index < available.Length; index++)
        {
            var code = available[index];
            var displayName = tracks.First(track => track.LanguageCode.Equals(code, StringComparison.OrdinalIgnoreCase)).DisplayName;
            subtitleLanguages.Items.Add(new LocalizedOption<string>(code, $"{displayName} ({code})"));
            subtitleLanguages.SetItemChecked(index, initialSubtitles.Languages.Contains(available[index], StringComparer.OrdinalIgnoreCase));
        }
        extraLanguages = new AppThemeTextBox { AccessibleAutomationId = "AdvancedSubtitleLanguageCodes" };
        AppUi.Input(extraLanguages);
        extraLanguages.Placeholder = text["Advanced.LanguageCodesHint"];
        extraLanguages.Text = string.Join(", ", initialSubtitles.Languages.Where(code =>
            !available.Contains(code, StringComparer.OrdinalIgnoreCase)));
        if (available.Length == 0 && string.IsNullOrWhiteSpace(extraLanguages.Text))
            extraLanguages.Text = settings.Language;
        extraLanguages.SetBounds(20, 320, 590, 36);

        var formatLabel = AppUi.Muted();
        formatLabel.Text = text["Advanced.Format"];
        formatLabel.SetBounds(20, 370, 170, 22);
        subtitleFormat = Combo(392, "AdvancedSubtitleFormat");
        foreach (var format in Enum.GetValues<SubtitleFormat>())
            subtitleFormat.Items.Add(new LocalizedOption<SubtitleFormat>(format, text[$"SubtitleFormat.{format}"]));
        Select(subtitleFormat, item => item is LocalizedOption<SubtitleFormat> option && option.Value == initialSubtitles.Format);
        subtitleEmbed = Check(text["Settings.SubtitlesEmbed"], 436, "AdvancedSubtitleEmbed");
        subtitleEmbed.Checked = initialSubtitles.Embed;
        subtitleKeep = Check(text["Settings.SubtitlesKeepFiles"], 470, "AdvancedSubtitleKeepFiles");
        subtitleKeep.Checked = initialSubtitles.KeepFiles;
        subtitleEnabled.Checked = initialSubtitles.Enabled;

        var sponsorHeading = AppUi.Heading(text["Settings.SponsorBlock"], 17f);
        sponsorHeading.SetBounds(20, 520, 590, 30);
        var sponsorLabel = AppUi.Muted();
        sponsorLabel.Text = text["Advanced.SponsorMode"];
        sponsorLabel.SetBounds(20, 556, 170, 22);
        sponsorMode = Combo(578, "AdvancedSponsorBlockMode");
        sponsorMode.Items.Add(new LocalizedOption<SponsorBlockMode?>(null,
            text["Advanced.UseDefaults"] + " · " + text[$"SponsorBlockMode.{settings.SponsorBlockDefaults.Mode}"]));
        foreach (var mode in Enum.GetValues<SponsorBlockMode>())
            sponsorMode.Items.Add(new LocalizedOption<SponsorBlockMode?>((SponsorBlockMode?)mode, text[$"SponsorBlockMode.{mode}"]));
        var sponsorMatchesDefaults = initialSponsorBlock.Mode == settings.SponsorBlockDefaults.Mode &&
            initialSponsorBlock.Categories.SequenceEqual(settings.SponsorBlockDefaults.Categories, StringComparer.OrdinalIgnoreCase);
        Select(sponsorMode, item => item is LocalizedOption<SponsorBlockMode?> option &&
            option.Value == (sponsorMatchesDefaults ? null : initialSponsorBlock.Mode));
        sponsorCategories = new AppThemeTextBox { AccessibleAutomationId = "AdvancedSponsorBlockCategories" };
        AppUi.Input(sponsorCategories);
        sponsorCategories.Text = string.Join(", ", initialSponsorBlock.Categories);
        sponsorCategories.SetBounds(20, 624, 590, 36);
        sponsorCategories.Enabled = !sponsorMatchesDefaults;
        sponsorMode.SelectedIndexChanged += (_, _) =>
        {
            var useDefaults = (sponsorMode.SelectedItem as LocalizedOption<SponsorBlockMode?>)?.Value is null;
            sponsorCategories.Enabled = !useDefaults;
            if (useDefaults)
                sponsorCategories.Text = string.Join(", ", settings.SponsorBlockDefaults.Categories);
            UpdateSponsorWarning();
        };
        sponsorWarning = AppUi.Muted();
        sponsorWarning.Multiline = true;
        sponsorWarning.SetBounds(20, 664, 590, 42);
        UpdateSponsorWarning();
        var authInfo = AppUi.Muted();
        authInfo.Multiline = true;
        authInfo.Text = settings.UseCookieFile
            ? text["Advanced.CookiesOn"]
            : text["Advanced.CookiesOff"];
        authInfo.SetBounds(20, 712, 590, 44);
        if (metadata is not null && available.Length == 0)
        {
            subtitleEnabled.Checked = false;
            subtitleEnabled.Enabled = false;
            subtitleSource.Enabled = false;
            subtitleLanguages.Enabled = false;
            extraLanguages.Enabled = false;
            subtitleFormat.Enabled = false;
            subtitleEmbed.Enabled = false;
            subtitleKeep.Enabled = false;
        }
        content.Controls.AddRange([subtitleHeading, subtitleEnabled, sourceLabel, subtitleSource, languagesLabel,
            subtitleLanguages, extraLanguages, formatLabel, subtitleFormat, subtitleEmbed, subtitleKeep,
            sponsorHeading, sponsorLabel, sponsorMode, sponsorCategories, sponsorWarning, authInfo]);
        var defaults = initialMedia ?? YtDlpMediaIntent.Default;
        var mediaHeading = AppUi.Heading(text["MediaOptions.Title"], 17f);
        mediaHeading.SetBounds(20, 774, 590, 30);
        content.Controls.Add(mediaHeading);
        mediaMode = MediaPicker<YtDlpFormatMode>("MediaOptions.Mode", 810, defaults.Mode,
            Enum.GetValues<YtDlpFormatMode>(), value => text[$"MediaOptions.Mode.{value}"], optional: false);
        mediaFormat = MediaInput("MediaOptions.Format", 872, defaults.Format);
        mediaSort = MediaInput("MediaOptions.Sort", 934, defaults.SortProgram);
        mediaForce = MediaPicker<bool>("MediaOptions.Force", 996, defaults.ForceSort, [true, false],
            value => text[value ? "Preset.Enabled" : "Preset.Disabled"]);
        mediaFree = MediaPicker<bool>("MediaOptions.Free", 1058, defaults.PreferFree, [true, false],
            value => text[value ? "Preset.Enabled" : "Preset.Disabled"]);
        mediaMerge = MediaPicker<YtDlpMediaContainer>("MediaOptions.Merge", 1120, defaults.Merge,
            Enum.GetValues<YtDlpMediaContainer>(), YtDlpMediaPolicy.Name);
        mediaRemux = MediaPicker<YtDlpMediaContainer>("MediaOptions.Remux", 1182, defaults.Remux,
            Enum.GetValues<YtDlpMediaContainer>(), YtDlpMediaPolicy.Name);
        mediaRecode = MediaPicker<YtDlpMediaContainer>("MediaOptions.Recode", 1244, defaults.Recode,
            Enum.GetValues<YtDlpMediaContainer>(), YtDlpMediaPolicy.Name);
        mediaAudio = MediaPicker<YtDlpAudioFormat>("MediaOptions.Audio", 1306, defaults.Audio,
            Enum.GetValues<YtDlpAudioFormat>(), YtDlpMediaPolicy.Name);
        mediaQuality = MediaInput("MediaOptions.Quality", 1368, defaults.AudioQuality);
        mediaKeepVideo = MediaPicker<bool>("MediaOptions.KeepVideo", 1432, defaults.KeepVideo, [true, false],
            value => text[value ? "MediaOptions.KeepVideoYes" : "MediaOptions.KeepVideoNo"]);
        mediaPreview = AppUi.Muted();
        mediaPreview.Multiline = true;
        mediaPreview.SetBounds(20, 1496, 590, 96);
        content.Controls.Add(mediaPreview);
        foreach (var picker in new[] { mediaMode, mediaForce, mediaFree, mediaMerge, mediaRemux, mediaRecode, mediaAudio, mediaKeepVideo })
            picker.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        foreach (var field in new[] { mediaFormat, mediaSort, mediaQuality })
            field.TextChanged += (_, _) => RefreshMediaPreview();
        outputMetadataPreview = metadata;
        var output = defaults.Output ?? new YtDlpOutputIntent();
        outputEnabled = Check(text["OutputOptions.Enable"], 1500, "OutputOptionsEnabled");
        outputEnabled.Checked = defaults.Output is not null;
        content.Controls.Add(outputEnabled);
        outputTemplate = MediaInput("OutputOptions.Template", 1538, output.Template);
        outputPlaceholder = MediaInput("OutputOptions.Placeholder", 1600, output.Placeholder);
        outputLength = MediaInput("OutputOptions.Trim", 1662, output.SegmentLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        outputRestrict = Check(text["OutputOptions.Restrict"], 1724, "OutputOptionsRestrict");
        outputMtime = Check(text["OutputOptions.Mtime"], 1758, "OutputOptionsMtime");
        outputShortcut = Check(text["OutputOptions.Shortcut"], 1792, "OutputOptionsShortcut");
        outputAllThumbnails = Check(text["OutputOptions.AllThumbnails"], 2016, "OutputOptionsAllThumbnails");
        outputRestrict.Checked = output.RestrictNames;
        outputMtime.Checked = output.PreserveMtime;
        outputShortcut.Checked = output.Shortcut;
        outputAllThumbnails.Checked = output.AllThumbnails;
        content.Controls.AddRange([outputRestrict, outputMtime, outputShortcut, outputAllThumbnails]);
        outputDescription = MediaPicker<bool>("OutputOptions.Description", 1830, output.Description, [true, false], OptionLabel);
        outputMetadata = MediaPicker<bool>("OutputOptions.Metadata", 1892, output.Metadata, [true, false], OptionLabel);
        outputThumbnail = MediaPicker<bool>("OutputOptions.Thumbnail", 1954, output.Thumbnail, [true, false], OptionLabel);
        outputThumbnailFormat = MediaPicker<YtDlpThumbnailFormat>("OutputOptions.ThumbnailFormat", 2049,
            output.ThumbnailFormat, Enum.GetValues<YtDlpThumbnailFormat>(), value => value == YtDlpThumbnailFormat.Png ? "PNG" : "WebP");
        outputPreview = AppUi.Muted(text["OutputOptions.Fields"] + " " + string.Join(", ", YtDlpOutputPolicy.Fields));
        outputPreview.Multiline = true;
        outputPlaylistMetafiles = MediaPicker<bool>("OutputOptions.PlaylistMetafiles", 2112, output.PlaylistMetafiles, [true, false], OptionLabel);
        outputPreview.SetBounds(20, 2176, 590, 60);
        content.Controls.Add(outputPreview);
        foreach (var picker in new[] { outputDescription, outputMetadata, outputThumbnail, outputThumbnailFormat, outputPlaylistMetafiles })
            picker.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        foreach (var field in new[] { outputTemplate, outputPlaceholder, outputLength })
            field.TextChanged += (_, _) => RefreshMediaPreview();
        foreach (var check in new[] { outputEnabled, outputMtime, outputRestrict, outputShortcut, outputAllThumbnails })
            check.CheckedChanged += (_, _) => RefreshMediaPreview();
        var post = defaults.Postprocess ?? new YtDlpPostprocessIntent();
        var postHeading = AppUi.Heading(text["PostOptions.Title"], 17f);
        postHeading.SetBounds(20, 2240, 590, 30);
        content.Controls.Add(postHeading);
        postMetadata = MediaPicker<bool>("PostOptions.EmbedMetadata", 2276, post.EmbedMetadata, [true, false], OptionLabel);
        postTags = MediaInput("PostOptions.Tags", 2338, post.TagValues);
        postMappings = MediaInput("PostOptions.Mappings", 2400, post.TagMappings);
        postReplacements = MediaInput("PostOptions.Replacements", 2462, post.TagReplacements);
        postCover = MediaPicker<bool>("PostOptions.EmbedCover", 2524, post.EmbedCover, [true, false], OptionLabel);
        postChapters = MediaPicker<bool>("PostOptions.EmbedChapters", 2586, post.EmbedChapters, [true, false], OptionLabel);
        postSplit = MediaPicker<bool>("PostOptions.Split", 2648, post.SplitChapters, [true, false], OptionLabel);
        postSelection = MediaInput("PostOptions.Selection", 2710, post.ChapterSelection);
        postRemove = MediaInput("PostOptions.Remove", 2772, post.RemoveChapters);
        postKeyframes = MediaPicker<bool>("PostOptions.Keyframes", 2834, post.ForceKeyframes, [true, false], OptionLabel);
        postSponsorTitle = MediaInput("PostOptions.SponsorChapterName", 2896, post.SponsorChapterTitle);
        postDisableSponsor = Check(text["PostOptions.NoSponsor"], 2958, "PostOptionsNoSponsor");
        postDisableSponsor.Checked = post.DisableSponsorBlock;
        content.Controls.Add(postDisableSponsor);
        foreach (var picker in new[] { postMetadata, postCover, postChapters, postSplit, postKeyframes })
            picker.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        foreach (var field in new[] { postSelection, postRemove, postTags, postMappings, postReplacements, postSponsorTitle })
            field.TextChanged += (_, _) => RefreshMediaPreview();
        postDisableSponsor.CheckedChanged += (_, _) => { UpdateSponsorWarning(); RefreshMediaPreview(); };
        var vod = metadata is { MetadataOnly: false, IsLive: not true };
        InitializeWorkflowControls(defaults.Workflow, analysisOnly || localRoute && vod,
            editTransfer && vod && metadata!.MediaType is not ("playlist" or "multi_video"));
        var commentsTop = WorkflowControlsBottom + 8;
        workflowCategories.Add((commentsTop, "Comments.Title", false));
        outputComments = MediaPicker<bool>("Comments.Write", commentsTop, output.Comments, [true, false], OptionLabel);
        outputComments.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        var enableJson = new DashboardButton { Text = text["Comments.EnableJson"], AccessibleAutomationId = "CommentsEnableJson" };
        AppUi.Secondary(enableJson);
        enableJson.SetBounds(20, commentsTop + 72, 235, 34);
        enableJson.Click += (_, _) =>
        {
            outputEnabled.Checked = true;
            outputMetadata.SelectedIndex = 1;
            RefreshMediaPreview();
        };
        var limits = output.CommentOptions ?? YtDlpCommentOptions.Defaults;
        commentOrder = MediaPicker<YtDlpCommentOrder>("CommentOptions.Order", commentsTop + 112, limits.Order,
            Enum.GetValues<YtDlpCommentOrder>(), order => text[$"CommentOptions.{order}"], optional: false);
        commentTotal = MediaInput("CommentOptions.Total", commentsTop + 174, limits.Total.ToString(System.Globalization.CultureInfo.InvariantCulture));
        commentReplies = MediaPicker<int>("CommentOptions.Replies", commentsTop + 236, limits.RepliesPerThread,
            Enumerable.Range(0, YtDlpCommentOptions.MaximumReplies + 1),
            count => count.ToString(System.Globalization.CultureInfo.InvariantCulture), optional: false);
        commentOrder.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        commentTotal.TextChanged += (_, _) => RefreshMediaPreview();
        commentReplies.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
        commentsPreview.Multiline = true;
        commentsPreview.SetBounds(20, commentsTop + 302, 590, 188);
        content.Controls.AddRange([enableJson, commentsPreview]);
        WorkflowControlsBottom = commentsTop + 502;
        if (allowWorkingAudio)
        {
            var top = WorkflowControlsBottom;
            workflowCategories.Add((top, "MediaOptions.WorkingAudioTitle", false));
            workingAudio = MediaPicker<YtDlpWorkingAudioMode>("MediaOptions.WorkingAudio", top, defaults.WorkingAudio,
                Enum.GetValues<YtDlpWorkingAudioMode>(), value => text[$"MediaOptions.WorkingAudio.{value}"]);
            workingAudio.SelectedIndexChanged += (_, _) => RefreshMediaPreview();
            workingAudioPreview.Multiline = true;
            workingAudioPreview.SetBounds(20, top + 64, 590, 150);
            content.Controls.Add(workingAudioPreview);
            WorkflowControlsBottom = top + 230;
        }
        if (presetTools is not null && metadata is { MetadataOnly: false, IsLive: not true, LiveStatus: not ("is_live" or "is_upcoming"),
            MediaType: null or "video" }) InitializePresets(presetTools);
        RefreshMediaPreview();
        scroll.Controls.Add(content);

        feedback = AppUi.Muted();
        feedback.Multiline = true;
        optionSearch = new AppThemeTextBox { Placeholder = text["Advanced.FindOption"], AccessibleAutomationId = "AdvancedOptionSearch" };
        findOption = new Button { Text = text["Advanced.FindNext"], AccessibleAutomationId = "AdvancedOptionFind" };
        AppUi.Input(optionSearch);
        AppUi.Secondary(findOption);
        optionSearch.TextChanged += (_, _) => lastMatch = null;
        optionSearch.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; FindCatalogOption(); } };
        findOption.Click += (_, _) => FindCatalogOption();
        accept = new Button { Text = text[analysisOnly ? "Common.Analyze" : "Advanced.Apply"], AccessibleAutomationId = "AdvancedOptionsApply" };
        cancel = new Button { Text = text["Common.Cancel"], AccessibleAutomationId = "AdvancedOptionsCancel" };
        AppUi.Primary(accept);
        AppUi.Secondary(cancel);
        accept.Click += (_, _) => Apply();
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        if (sponsorServers is not null && metadata is not null && LocalVideoComments.IsPublicVideo(metadata, metadata.Id))
            InitializeServers(sponsorServers, initialServer);
        InitializeCatalog();
        if (analysisOnly)
        {
            foreach (var control in new Control[] { catalogMode, categoryPicker, optionSearch, findOption, changedOnly, resetEdit, optionContext })
                control.Visible = false;
        }
        root.Controls.AddRange([catalogMode, categoryPicker, optionSearch, findOption, optionContext, changedOnly, resetEdit,
            scroll, feedback, accept, cancel]);
        Controls.Add(root);
        root.SizeChanged += (_, _) => LayoutControls();
        feedback.TextChanged += (_, _) => LayoutControls();
        LayoutControls();

        string OptionLabel(bool value) => text[value ? "Preset.Enabled" : "Preset.Disabled"];
    }

    private CheckBox Check(string label, int top, string id)
    {
        var control = new CheckBox { Text = label, AccessibleAutomationId = id };
        AppUi.BindForeground(control);
        control.SetBounds(20, top, 590, 30);
        return control;
    }

    private ComboBox Combo(int top, string id)
    {
        var control = new ComboBox { AccessibleAutomationId = id };
        AppUi.Input(control);
        control.SetBounds(20, top, 290, 36);
        return control;
    }

    private static void Select(ComboBox combo, Func<object, bool> predicate)
    {
        for (var index = 0; index < combo.Items.Count; index++)
            if (predicate(combo.Items[index])) { combo.SelectedIndex = index; return; }
        combo.SelectedIndex = 0;
    }

    private void LayoutControls()
    {
        var width = Math.Max(540, root.ClientSize.Width);
        catalogMode.SetBounds(16, 8, 174, 36);
        categoryPicker.SetBounds(204, 8, width - 220, 36);
        var findWidth = Math.Clamp(ButtonWidth(findOption), 120, width - 292);
        optionSearch.SetBounds(16, 52, width - findWidth - 42, 34);
        findOption.SetBounds(width - findWidth - 16, 52, findWidth, 34);
        optionContext.SetBounds(16, 133, width - 32, 25);
        changedOnly.SetBounds(16, 91, width - 156, 36);
        resetEdit.SetBounds(width - 131, 92, 115, 34);
        var footer = root.ClientSize.Height - 60;
        var messageHeight = string.IsNullOrEmpty(feedback.Text) ? 0 : WrappedHeight(feedback, width - 32) + 8;
        var start = analysisOnly ? 0 : 160;
        scroll.SetBounds(0, start, width, Math.Max(80, footer - start - 14 - messageHeight));
        content.SetBounds(12 + scroll.DisplayRectangle.X, scroll.DisplayRectangle.Y + 12,
            Math.Max(500, scroll.ClientSize.Width - 36),
            content.Controls.Cast<Control>().Select(control => control.Bottom + 18).DefaultIfEmpty(100).Max());
        var inner = content.Width - 40;
        foreach (var control in content.Controls)
            if (control.Left == 20 && control.Width >= 290)
                control.Width = control is ComboBox && control != serverPicker && control != processor && control != automaticXff ? Math.Min(290, inner) : inner;
        // Recompute from the original category coordinates on each resize. Wrapped captions
        // move their editor and all subsequent rows together, including in the changes-only view.
        if (currentCategory is not null)
        {
            var extra = 0;
            var top = 12;
            foreach (var row in currentCategory.Rows.Where(row => row.Control.Parent == content))
            {
                var control = row.Control;
                var compact = currentBasic && currentCategory.Key == "MediaOptions.Title" && row.Top >= 532;
                control.Top = showingChanges ? top : row.Top + 12 + extra - (compact ? 372 : 0);
                if (control is Label caption && catalogFields.ContainsKey(caption))
                {
                    caption.Multiline = true;
                    caption.Height = Math.Max(20, WrappedHeight(caption, caption.Width));
                    extra += caption.Height - 20;
                }
                else if (control is Label note && (note == sponsorNotice || note == sponsorWarning || note == routeNotice))
                {
                    var baseline = note == sponsorWarning ? 42 : note == routeNotice ? 160 : 210;
                    note.Height = Math.Max(26, WrappedHeight(note, note.Width));
                    extra += note.Height - baseline;
                }
                top = control.Bottom + 4;
            }
            content.Height = content.Controls.Cast<Control>().Select(control => control.Bottom + 18).DefaultIfEmpty(100).Max();
        }
        feedback.SetBounds(16, footer - messageHeight, width - 32, messageHeight);
        var applyWidth = Math.Max(116, ButtonWidth(accept));
        var cancelWidth = Math.Max(104, ButtonWidth(cancel));
        cancel.SetBounds(width - 24 - applyWidth - cancelWidth, footer, cancelWidth, 40);
        accept.SetBounds(width - 16 - applyWidth, footer, applyWidth, 40);

        static int WrappedHeight(Label label, int available) => (int)Math.Ceiling(TextMeasurer.MeasureText(
            label.Text, label.CurrentStyle.GetFont(), label.CurrentStyle.GetFontSize(),
            new System.Drawing.Size(available, int.MaxValue), AppTypography.TextStyle(label)).Height) + 2;
        static int ButtonWidth(Button button) => (int)Math.Ceiling(TextMeasurer.MeasureText(
            button.Text, button.CurrentStyle.GetFont(), button.CurrentStyle.GetFontSize(),
            new System.Drawing.Size(int.MaxValue, int.MaxValue), AppTypography.TextStyle(button)).Width) + 28;
    }

    private (SubtitleOptions, SponsorBlockOptions) ValidateOptions(YtDlpMediaIntent? media)
    {
        if (outputMetadataPreview is { } preview && FormatSelector.OffersOriginal(preview, selectedContainer))
            DownloadPreparation.ValidateOriginalOptions(media, preview.Formats[0].Id);
        var languages = Enumerable.Range(0, subtitleLanguages.Items.Count)
            .Where(subtitleLanguages.GetItemChecked)
            .Select(index => (subtitleLanguages.Items[index] as LocalizedOption<string>)?.Value ?? string.Empty)
            .Concat(extraLanguages.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var subtitles = new SubtitleOptions
        {
            Enabled = subtitleEnabled.Checked,
            Source = (subtitleSource.SelectedItem as LocalizedOption<SubtitleSource>)?.Value ?? SubtitleSource.Manual,
            Languages = languages,
            Format = (subtitleFormat.SelectedItem as LocalizedOption<SubtitleFormat>)?.Value ?? SubtitleFormat.Auto,
            Embed = subtitleEmbed.Checked,
            KeepFiles = subtitleKeep.Checked
        };
        subtitles.Validate();
        var selectedMode = (sponsorMode.SelectedItem as LocalizedOption<SponsorBlockMode?>)?.Value;
        var sponsorBlock = selectedMode is null ? settings.SponsorBlockDefaults.Copy() : new SponsorBlockOptions
        {
            Mode = selectedMode.Value,
            Categories = sponsorCategories.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList()
        };

        sponsorBlock = YtDlpPostprocessPolicy.ResolveSponsorBlock(media, sponsorBlock) ?? new();
        if (VerifiedHttpTransfer.HasOptions(media) &&
            (!VerifiedHttpTransfer.AcceptsOptions(media!, outputMetadataPreview?.WebpageUrl, subtitles, sponsorBlock, settings.LegacyArguments.Value) ||
             media!.Workflow!.Transfer!.FragmentRetries is not null && settings is not
                 { UseCookieFile: false, CookieSource: null or Authentication.AuthenticationSource.None,
                   FilenameTemplate: "%(title).160s [%(id)s].%(ext)s" }))
            throw new ArgumentException("Transfer.ControlledScope");
        if (media?.WorkingAudio is not null &&
            (subtitles.Enabled || sponsorBlock.Mode != SponsorBlockMode.Off || settings.LegacyArguments.IsActive))
            throw new ArgumentException("MediaOptions.WorkingAudioScope");
        if (media?.KeepVideo is not null) YtDlpPostprocessPolicy.ValidateJob(media, MediaTimeRange.Full, subtitles, sponsorBlock);
        sponsorBlock.ToYtDlpCategories();
        if (media?.Audio is not null && (subtitles.Embed || sponsorBlock.Mode != SponsorBlockMode.Off))
            throw new ArgumentException("MediaOptions.AudioConflict");
        LocalSponsor = null;
        if (sponsorBlock.Mode != SponsorBlockMode.Off && serverPicker?.SelectedItem is not SponsorServer &&
            (profileAddress?.Text.Length > 0 || profileName?.Text.Length > 0)) throw new ArgumentException("SponsorServer.Changed");
        if (sponsorBlock.Mode != SponsorBlockMode.Off && (IsIsolated || NativeRecode) && sponsorStore is not null)
        {
            if (media?.Workflow?.Network?.RequiresRouteReview == true) throw new ArgumentException("Network.RouteJob");
            if (settings.LegacyArguments.IsActive) throw new ArgumentException("SponsorCut.Legacy");
            var server = serverPicker!.SelectedItem as SponsorServer;
            if (server is not null && (profileAddress!.Text != server.Origin || profileName!.Text != server.Name))
                throw new ArgumentException("SponsorServer.Changed");
            if (NativeRecode) DownloadOptionCompatibilityValidator.CheckNativeSponsor(sponsorBlock, media, "");
            var approved = new SponsorSelection(server ?? new("SponsorBlock", SponsorServer.DefaultOrigin, Guid.NewGuid()),
                consent!.Checked, reencode!.Checked, keepFull!.Checked,
                server is not null ? null : IsIsolated ? SponsorProcessor.Isolated : SponsorProcessor.NativeKeyframes);
            approved.Plan(outputMetadataPreview!, selectedContainer, MediaTimeRange.Full, subtitles, sponsorBlock, media);
            if (server is null)
            {
                try
                {
                    approved = approved with { Server = sponsorStore.DefaultAsync(true, false, CancellationToken.None).GetAwaiter().GetResult() };
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
                { throw new ArgumentException("SponsorServer.Changed", ex); }
            }
            LocalSponsor = approved;
            return (subtitles, sponsorBlock);
        }
        DownloadOptionCompatibilityValidator.CheckNativeSponsor(sponsorBlock, media, settings.LegacyArguments.Value);
        if (NativeRecode) throw new ArgumentException("SponsorServer.Scope");
        var issue = DownloadOptionCompatibilityValidator.Check(MediaTimeRange.Full, subtitles,
            sponsorBlock, selectedContainer);
        if (issue != DownloadOptionIssue.None)
        {
            throw new ArgumentException(DownloadOptionCompatibilityValidator.MessageKey(issue));
        }
        return (subtitles, sponsorBlock);
    }

    private void Apply()
    {
        try
        {
            if (analysisOnly)
            {
                var workflow = ReadWorkflow();
                if (workflow?.Network?.RequiresRouteReview != true || routeConsent?.Checked != true)
                    throw new ArgumentException("Network.RouteReview");
                Media = new(Workflow: workflow);
                LocalRouteApproval.CheckOptions(Media, new(), new(), settings.LegacyArguments.Value);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            var media = ReadMedia();
            if (media?.Output?.CommentOptions is not null && (!LocalVideoComments.SupportsRoute(media.Workflow?.Network) ||
                outputMetadataPreview is { } video && !LocalVideoComments.IsPublicVideo(video, video.Id)))
                throw new ArgumentException("CommentOptions.Scope");
            var (subtitles, sponsorBlock) = ValidateOptions(media);
            if (media?.Workflow?.Network?.RequiresRouteReview == true)
            {
                LocalRouteApproval.CheckOptions(media, subtitles, sponsorBlock, settings.LegacyArguments.Value);
                if (!LocalRouteApproval.SupportsSource(outputMetadataPreview?.WebpageUrl))
                    throw new ArgumentException("Network.RouteJob");
                if (routeConsent?.Checked != true) throw new ArgumentException("Network.RouteReview");
            }
            Subtitles = subtitles;
            SponsorBlock = sponsorBlock;
            Media = media;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ArgumentException error)
        {
            feedback.Text = text[error.Message.StartsWith("Advanced.", StringComparison.Ordinal) || error.Message.StartsWith("MediaOptions.", StringComparison.Ordinal) ||
                error.Message.StartsWith("OutputOptions.", StringComparison.Ordinal) || error.Message.StartsWith("PostOptions.", StringComparison.Ordinal) ||
                error.Message.StartsWith("Selection.", StringComparison.Ordinal) || error.Message.StartsWith("Archive.", StringComparison.Ordinal) ||
                error.Message.StartsWith("Transfer.", StringComparison.Ordinal) || error.Message.StartsWith("Network.", StringComparison.Ordinal) ||
                error.Message.StartsWith("SponsorCut.", StringComparison.Ordinal) || error.Message.StartsWith("SponsorServer.", StringComparison.Ordinal) || error.Message.StartsWith("Comments.", StringComparison.Ordinal) || error.Message.StartsWith("CommentOptions.", StringComparison.Ordinal)
                ? error.Message : "Settings.InvalidValue"];
        }
    }

    private ComboBox MediaPicker<T>(string key, int top, T? selected, IEnumerable<T> values, Func<T, string> label,
        bool optional = true) where T : struct
    {
        var picker = Combo(top + 20, key);
        if (optional) picker.Items.Add(new LocalizedOption<T?>(null, text["Advanced.UseDefaults"]));
        foreach (var value in values) picker.Items.Add(new LocalizedOption<T?>(value, label(value)));
        Select(picker, item => item is LocalizedOption<T?> option && EqualityComparer<T?>.Default.Equals(option.Value, selected));
        AddMediaControl(key, top, picker);
        return picker;
    }

    private TextBox MediaInput(string key, int top, string? value)
    {
        var field = new AppThemeTextBox { AccessibleAutomationId = key, Text = value ?? "" };
        AppUi.Input(field);
        field.SetBounds(20, top + 20, 590, 36);
        AddMediaControl(key, top, field);
        return field;
    }

    private void AddMediaControl(string key, int top, Control control)
    {
        var label = AppUi.Muted();
        label.Text = text[key];
        label.SetBounds(20, top, 590, 20);
        control.AccessibleName = label.Text;
        catalogFields.Add(label, (key, control));
        content.Controls.AddRange([label, control]);
    }

    private static T? MediaValue<T>(ComboBox picker) where T : struct =>
        (picker.SelectedItem as LocalizedOption<T?>)?.Value;

    private YtDlpMediaIntent? ReadMedia()
    {
        var mode = MediaValue<YtDlpFormatMode>(mediaMode) ?? YtDlpFormatMode.Mtd;
        var native = mode == YtDlpFormatMode.Native;
        var audio = MediaValue<YtDlpAudioFormat>(mediaAudio);
        return YtDlpMediaPolicy.Freeze(new(mode, mode != YtDlpFormatMode.Mtd ? mediaFormat.Text : null,
            native ? mediaSort.Text : null, native ? MediaValue<bool>(mediaForce) : null,
            native ? MediaValue<bool>(mediaFree) : null, MediaValue<YtDlpMediaContainer>(mediaMerge),
            MediaValue<YtDlpMediaContainer>(mediaRemux), audio, audio is null ? null : mediaQuality.Text,
            MediaValue<YtDlpMediaContainer>(mediaRecode), ReadOutput(), ReadPostprocess(), ReadWorkflow())
            { KeepVideo = MediaValue<bool>(mediaKeepVideo),
                WorkingAudio = workingAudio is null ? null : MediaValue<YtDlpWorkingAudioMode>(workingAudio) });
    }

    private YtDlpPostprocessIntent? ReadPostprocess()
    {
        var metadata = MediaValue<bool>(postMetadata);
        string? Value(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null : field.Text.Trim();
        return YtDlpPostprocessPolicy.Freeze(new(metadata, MediaValue<bool>(postCover), MediaValue<bool>(postChapters),
            MediaValue<bool>(postSplit), Value(postSelection), Value(postRemove), MediaValue<bool>(postKeyframes),
            Value(postTags), Value(postMappings), Value(postReplacements), postDisableSponsor.Checked, postDisableSponsor.Checked ? null : Value(postSponsorTitle)));
    }

    internal static string CommentPreview(LocalizationService text, YtDlpOutputIntent output, VideoMetadata? metadata)
    {
        var options = output.CommentOptions ?? YtDlpCommentOptions.Defaults;
        return text.Get("Comments.Preview", YtDlpOutputPolicy.Render(output, DownloadOutputArtifacts.Fields(metadata), "json"),
            options.Total, LocalVideoComments.MaximumBytes / (1024 * 1024)) + Environment.NewLine +
            text.Get("CommentOptions.Summary", text[$"CommentOptions.{options.Order}"], options.RepliesPerThread, options.Total);
    }

    private YtDlpOutputIntent? ReadOutput()
    {
        var comments = MediaValue<bool>(outputComments);
        if (comments == true && (!outputEnabled.Checked || MediaValue<bool>(outputMetadata) != true))
            throw new ArgumentException("Comments.RequiresJson");
        if (!outputEnabled.Checked) return null;
        if (!int.TryParse(outputLength.Text, out var length)) throw new ArgumentException("OutputOptions.InvalidTemplate");
        return YtDlpOutputPolicy.Freeze(new(outputTemplate.Text, outputPlaceholder.Text, outputRestrict.Checked, length,
            outputMtime.Checked, MediaValue<bool>(outputDescription), MediaValue<bool>(outputMetadata), MediaValue<bool>(outputThumbnail),
            outputShortcut.Checked, outputAllThumbnails.Checked,
            outputThumbnailFormat.Enabled ? MediaValue<YtDlpThumbnailFormat>(outputThumbnailFormat) : null,
            MediaValue<bool>(outputPlaylistMetafiles)) { Comments = comments, CommentOptions = comments == true ? ReadCommentOptions() : null });
    }

    private YtDlpCommentOptions? ReadCommentOptions()
    {
        if (!int.TryParse(commentTotal.Text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var total) ||
            MediaValue<YtDlpCommentOrder>(commentOrder) is not { } order || MediaValue<int>(commentReplies) is not { } replies)
            throw new ArgumentException("CommentOptions.Invalid");
        var value = new YtDlpCommentOptions(order, total, replies);
        value.Validate();
        return value == YtDlpCommentOptions.Defaults ? null : value;
    }

    private void RefreshMediaPreview()
    {
        var mode = MediaValue<YtDlpFormatMode>(mediaMode) ?? YtDlpFormatMode.Mtd;
        mediaFormat.Enabled = mode != YtDlpFormatMode.Mtd;
        mediaSort.Enabled = mediaForce.Enabled = mediaFree.Enabled = mode == YtDlpFormatMode.Native;
        mediaQuality.Enabled = MediaValue<YtDlpAudioFormat>(mediaAudio) is not null;
        var fields = text["OutputOptions.Fields"] + " " + string.Join(", ", YtDlpOutputPolicy.Fields);
        foreach (Control control in new Control[] { outputTemplate, outputPlaceholder, outputLength, outputDescription,
            outputMetadata, outputThumbnail, outputMtime, outputRestrict, outputShortcut, outputAllThumbnails, outputPlaylistMetafiles }) control.Enabled = outputEnabled.Checked;
        outputThumbnailFormat.Enabled = outputEnabled.Checked && (outputAllThumbnails.Checked || MediaValue<bool>(outputThumbnail) == true);
        outputPreview.Text = fields;
        commentOrder.Enabled = commentTotal.Enabled = commentReplies.Enabled = MediaValue<bool>(outputComments) == true;
        commentsPreview.Text = text[MediaValue<bool>(outputComments) == true &&
            (!outputEnabled.Checked || MediaValue<bool>(outputMetadata) != true) ? "Comments.RequiresJson" : "Comments.Scope"];
        postSelection.Enabled = MediaValue<bool>(postSplit) == true;
        postTags.Enabled = postMappings.Enabled = postReplacements.Enabled = MediaValue<bool>(postMetadata) == true;
        postSponsorTitle.Enabled = !postDisableSponsor.Checked;
        if (workingAudio is not null)
        {
            workingAudioPreview.Text = text["MediaOptions.WorkingAudioScope"];
            if (MediaValue<YtDlpWorkingAudioMode>(workingAudio) is { } modeChoice)
                workingAudioPreview.Text = text[$"MediaOptions.WorkingAudioDetail.{modeChoice}"] + Environment.NewLine +
                    text["MediaOptions.WorkingAudioPublication"];
        }
        try
        {
            if (ReadMedia() is not { } intent) { mediaPreview.Text = ""; return; }
            if (intent.Output is { } output)
            {
                var target = intent.Recode ?? intent.Remux ?? intent.Merge;
                var extension = intent.Audio switch
                {
                    YtDlpAudioFormat.M4a or YtDlpAudioFormat.Aac or YtDlpAudioFormat.Alac or YtDlpAudioFormat.Best => "m4a",
                    YtDlpAudioFormat.Vorbis => "ogg",
                    { } audio => YtDlpMediaPolicy.Name(audio),
                    _ => target is { } format ? YtDlpMediaPolicy.Name(format) : "mp4"
                };
                outputPreview.Text = fields + Environment.NewLine + text["OutputOptions.Preview"] + " " +
                    YtDlpOutputPolicy.Render(output, DownloadOutputArtifacts.Fields(outputMetadataPreview), extension);
                if (intent.Audio == YtDlpAudioFormat.Aac)
                    outputPreview.Text += " / " + YtDlpOutputPolicy.Render(output, DownloadOutputArtifacts.Fields(outputMetadataPreview), "aac");
                if (output.Comments == true)
                    commentsPreview.Text = LocalVideoComments.SupportsRoute(intent.Workflow?.Network)
                        ? CommentPreview(text, output, outputMetadataPreview) + Environment.NewLine + text["Comments.Scope"]
                        : text["CommentOptions.Scope"];
            }
            var runtime = new YtDlpRuntimeIdentity(YtDlpSubtitlePolicy.Version, "windows-x64-official", YtDlpSubtitlePolicy.WindowsX64Sha256);
            var result = YtDlpMediaPolicy.Resolve(intent, YtDlpConfigurationLevel.Job, runtime,
                YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript | YtDlpToolRequirement.Ffmpeg | YtDlpToolRequirement.Ffprobe, "managed");
            var outputs = intent.KeepVideo switch
            {
                true => text["MediaOptions.KeepVideoDisk"] + Environment.NewLine,
                false => text["MediaOptions.KeepVideoAudioOnly"] + Environment.NewLine,
                _ => ""
            };
            if (intent.Output?.PlaylistMetafiles is { } playlistFiles)
                outputs += text["OutputOptions.PlaylistMetafiles"] + " · " + text[playlistFiles ? "Preset.Enabled" : "Preset.Disabled"] + Environment.NewLine;
            if (intent.Workflow?.Selection?.BreakPerInput is { } perInput)
                outputs += text[perInput ? "Selection.StopThisInput" : "Selection.StopGroup"] + Environment.NewLine;
            if (PresetPresentation.Forecast(intent, text) is { Length: > 0 } forecast)
                outputs = forecast + Environment.NewLine + outputs;
            mediaPreview.Text = outputs + text["MediaOptions.RuntimeCheck"] + Environment.NewLine + result.Snapshot?.RedactedPreview();
        }
        catch (ArgumentException error)
        {
            mediaPreview.Text = text[error.Message];
            if (error.Message == "CommentOptions.Invalid") commentsPreview.Text = mediaPreview.Text;
            if (workingAudio is not null && MediaValue<YtDlpWorkingAudioMode>(workingAudio) is not null)
                workingAudioPreview.Text = text[error.Message];
        }
    }

    private void UpdateSponsorWarning()
    {
        if (sponsorWarning is null) return;
        var mode = CurrentMode;
        sponsorWarning.Text = IsIsolated && mode != SponsorBlockMode.Off
            ? text[mode == SponsorBlockMode.Mark ? "SponsorCut.Mark" : "SponsorCut.Exact"] + " · MP4" : mode switch
        {
            SponsorBlockMode.Remove => text["SponsorBlock.RemoveExperimentalWarning"],
            SponsorBlockMode.Mark when selectedContainer != PreferredVideoContainer.Mkv => text["Advanced.MarkRequiresMkv"],
            SponsorBlockMode.Mark => text["Settings.SponsorBlockHint"],
            _ => string.Empty
        };
    }
}
