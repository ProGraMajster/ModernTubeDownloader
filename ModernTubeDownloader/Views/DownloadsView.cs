using System.Diagnostics;
using System.Globalization;
using ModernFormsNext;
using ModernFormsNext.Animations;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using SkiaSharp;

namespace ModernTubeDownloader.Views;

internal sealed partial class DownloadsView : UserControl
{
    internal Func<Form, Form, Task<DialogResult>>? ShowDuplicateReview { get; set; }
    internal Func<JsonRefreshForm, Form, Task<DialogResult>> ShowJsonDetails { get; set; } =
        (dialog, owner) => dialog.ShowDialog(owner);
    internal Func<AdvancedDownloadOptionsForm, Form, Task<DialogResult>> ShowAdvancedOptions { get; set; } =
        (dialog, owner) => dialog.ShowDialog(owner);
#if DEBUG
    internal Func<Form, IDisposable?>? RegisterDetailsForAutomation { get; set; }
    internal Func<Form, IDisposable?>? RegisterAdvancedForAutomation { get; set; }
#endif
    public event EventHandler<LiveNavigationRequest>? LiveRequested;
    public event EventHandler? SupportedSourcesRequested;
    private readonly Button supportedSourcesButton;
    private readonly Label sourceSummary;

    private enum PreviewState
    {
        Empty,
        Analyzing,
        Analyzed,
        PlaylistAnalyzed,
        Failed
    }

    private const int EmptyPreviewHeight = 126;
    private const int AnalyzingPreviewHeight = 140;
    private const int FailedPreviewHeight = 154;
    private const int AnalyzedPreviewHeight = 218;
    private const int CompactEmptyPreviewHeight = 116;
    private const int CompactAnalyzingPreviewHeight = 130;
    private const int CompactFailedPreviewHeight = 144;
    private const int CompactAnalyzedPreviewHeight = 210;

    private readonly AppServices services;
    private readonly LocalizationService text;
    private readonly Panel header;
    private readonly Label pageTitle;
    private readonly Label pageSubtitle;
    private readonly Panel enginePill;
    private readonly Panel toolStatusDot;
    private readonly Label toolStatus;
    private readonly Panel urlPanel;
    private readonly Label urlLabel;
    private readonly TextBox urlInput;
    private readonly ComboBox inputMode = new() { AccessibleAutomationId = "DownloadInputMode" };
    private bool SearchMode => inputMode.SelectedIndex == 1;
    private bool SearchPending => SearchMode && analyzeCancellation is { IsCancellationRequested: false } &&
        previewState == PreviewState.Analyzing;
    private bool bindingInputMode;
    private readonly Button pasteButton;
    private readonly AppVectorIcon pasteIcon;
    private readonly ToolTip pasteToolTip = new() { InitialDelay = 350, AutoPopDelay = 5000 };
    private readonly Button analyzeButton;
    private readonly Panel previewPanel;
    private readonly PlaylistPreviewControl playlistPreview;
    private readonly Panel previewPlaceholder;
    private readonly AppVectorIcon previewIcon;
    private readonly PictureBox previewImage;
    private readonly Label previewTitle;
    private readonly Label previewFacts;
    private readonly Label qualityLabel;
    private readonly Label containerLabel;
    private readonly Label feedback;
    private readonly ComboBox quality;
    private readonly ComboBox container;
    private readonly MediaRangeEditor rangeEditor;
    private readonly Label rangeHint;
    private readonly Button addButton;
    private readonly Button detailsButton;
    private readonly Button advancedButton;
    private readonly Button clearPreviewButton;
    private readonly ProgressBar analysisProgress;
    private readonly Panel queueToolbar;
    private readonly Label queueTitle;
    private readonly Label admissionCountdown;
    private readonly Label previousPlaylistResult = AppUi.Muted();
    private readonly Label storageWarning;
    private readonly Label queueSummary = AppUi.Muted();
    private readonly Label queuePageText = AppUi.Muted();
    private readonly ProgressBar queueProgress = new() { Minimum = 0, Maximum = 100, AccessibleAutomationId = "QueueOverallProgress" };
    private readonly Button queuePrevious = new() { Text = "‹", AccessibleAutomationId = "QueuePagePrevious" };
    private readonly Button queueNext = new() { Text = "›", AccessibleAutomationId = "QueuePageNext" };
    private int queuePage;
    private bool queueStructureDirty;
    private Guid? pendingQueueReveal;
    private readonly ModernFormsNext.Timer admissionCountdownTimer;
    private readonly Button pauseButton;
    private readonly Button moreButton;
    private readonly ContextMenu queueMenu = new();
    private readonly Panel queueArea;
    private readonly FlowLayoutPanel queueHost;
    private readonly Panel queueEmpty;
    private readonly AppVectorIcon queueEmptyIcon;
    private readonly Label queueEmptyTitle;
    private readonly Label queueEmptyBody;
    private readonly Dictionary<Guid, QueueItemCard> cards = [];
    private VideoMetadata? analyzedMetadata;
    private SubtitleOptions currentSubtitles = new();
    private YtDlpConfigurationLevel currentSubtitleLevel = YtDlpConfigurationLevel.Global;
    private YtDlpMediaIntent? currentMedia;
    private EffectiveDownloadPreset? preparedPreset;
    private string? presetBaselineQuality;
    private PreferredVideoContainer presetBaselineContainer;
    private bool explicitEnhancements;
    private SponsorSelection? currentSponsorSelection;
    private SponsorBlockOptions currentSponsorBlock = new();
    private CancellationTokenSource? analyzeCancellation;
    private Guid? selectedItemId;
    private PreviewState previewState;
    private bool queueBuilt;
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private bool disposed;

    public DownloadsView(AppServices services, bool useDashboard = false)
    {
        this.services = services;
        text = services.Localization;
        Dock = DockStyle.Fill;
        AppUi.BindBackground(this);

        header = new Panel();
        AppUi.BindBackground(header);
        pageTitle = AppUi.Heading(string.Empty, 24f);
        pageSubtitle = AppUi.Muted();
        enginePill = new Panel { Height = 34 };
        AppUi.Card(enginePill, secondary: true);
        enginePill.Style.Border.Radius = 17;
        toolStatusDot = new Panel { Left = 13, Top = 12, Width = 10, Height = 10 };
        toolStatusDot.Style.Border.Radius = 5;
        toolStatusDot.Style.Border.Width = 0;
        toolStatus = AppUi.Muted();
        toolStatus.Left = 32;
        toolStatus.Top = 5;
        toolStatus.Height = 24;
        toolStatus.AutoEllipsis = false;
        enginePill.Controls.AddRange([toolStatusDot, toolStatus]);
        header.Controls.AddRange([pageTitle, pageSubtitle, enginePill]);

        urlPanel = new Panel();
        AppUi.Card(urlPanel);
        urlLabel = AppUi.Muted();
        supportedSourcesButton = new DashboardButton { AccessibleAutomationId = "SupportedSourcesButton" };
        AppUi.Secondary(supportedSourcesButton);
        supportedSourcesButton.Click += (_, _) => SupportedSourcesRequested?.Invoke(this, EventArgs.Empty);
        sourceSummary = AppUi.Muted();
        sourceSummary.AccessibleAutomationId = "AnalyzedSourceSummary";
        urlInput = new AppThemeTextBox
        {
            AccessibleAutomationId = "DownloadUrlInput",
            Height = 48,
            Padding = new Padding(14, 0, 14, 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
        AppUi.Input(urlInput);
        AppTypography.Bind(urlInput, 12.5f);
        pasteButton = new DashboardButton { Height = 48, Width = 48, AccessibleAutomationId = "PasteButton" };
        analyzeButton = new DashboardButton { Height = 48, Enabled = false, AccessibleAutomationId = "AnalyzeButton" };
        AppUi.Secondary(pasteButton);
        AppUi.Primary(analyzeButton);
        pasteIcon = new AppVectorIcon(AppIconKind.Clipboard, 24, AppThemeTokens.TextPrimary)
        {
            Left = 12,
            Top = 12
        };
        pasteIcon.Click += (_, _) => pasteButton.PerformClick();
        pasteButton.Controls.Add(pasteIcon);
        pasteButton.Click += PasteClicked;
        analyzeButton.Click += AnalyzeClicked;
        urlInput.TextChanged += UrlChanged;
        AppUi.Input(inputMode);
        inputMode.SelectedIndexChanged += (_, _) =>
        {
            if (bindingInputMode) return;
            if (routeLocked) InvalidateReview();
            analyzeCancellation?.Cancel();
            ClearAnalyzedPreview();
            UpdateInputText();
            UrlChanged(null, EventArgs.Empty);
        };
        urlPanel.Controls.AddRange([urlLabel, inputMode, urlInput, pasteButton, analyzeButton, supportedSourcesButton]);

        previewPanel = new Panel { AccessibleAutomationId = "PreviewCard" };
        previewPanel.Controls.Add(sourceSummary);
        AppUi.Card(previewPanel);
        previewPlaceholder = new Panel();
        AppUi.Card(previewPlaceholder, secondary: true);
        previewIcon = new AppVectorIcon(AppIconKind.Download, 30, AppThemeTokens.TextSecondary);
        previewPlaceholder.Controls.Add(previewIcon);
        previewImage = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
        previewImage.Style.Border.Radius = 12;
        previewImage.Style.Border.Width = 0;
        AppUi.BindBackground(previewImage, AppThemeTokens.SurfaceSecondary);
        previewTitle = AppUi.Heading(string.Empty, 17f);
        previewTitle.Multiline = true;
        previewFacts = AppUi.Muted();
        previewFacts.Multiline = true;
        qualityLabel = AppUi.Muted();
        quality = new ComboBox { Enabled = false, AccessibleAutomationId = "QualitySelector" };
        AppUi.Input(quality);
        containerLabel = AppUi.Muted();
        container = new ComboBox { Enabled = false, AccessibleAutomationId = "ContainerSelector" };
        AppUi.Input(container);
        container.SelectedIndexChanged += ContainerChanged;
        rangeEditor = new MediaRangeEditor(text, "Video");
        rangeEditor.ModeChanged += (_, _) => UpdateLayout();
        rangeHint = AppUi.Muted();
        rangeHint.AccessibleAutomationId = "VideoRangeKeyframeHint";
        addButton = new DashboardButton { Enabled = false, AccessibleAutomationId = "AddToQueueButton" };
        quality.SelectedIndexChanged += (_, _) => UpdateQualityAction();
        detailsButton = new DashboardButton { Enabled = false, AccessibleAutomationId = "DetailsButton" };
        advancedButton = new DashboardButton { Enabled = false, AccessibleAutomationId = "AdvancedOptionsButton" };
        AppUi.Primary(addButton);
        AppUi.Secondary(detailsButton);
        AppUi.Secondary(advancedButton);
        clearPreviewButton = new DashboardButton { Text = "×", Visible = false, AccessibleAutomationId = "ClearAnalyzedPreviewButton" };
        feedback = AppUi.Muted();
        analysisProgress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 45, Visible = false };
        addButton.Click += AddClicked;
        detailsButton.Click += DetailsClicked;
        advancedButton.Click += AdvancedClicked;
        clearPreviewButton.Click += (_, _) => ClearAnalyzedPreview();
        previewPanel.Controls.AddRange([
            previewPlaceholder,
            previewImage,
            previewTitle,
            previewFacts,
            qualityLabel,
            quality,
            containerLabel,
            container,
            rangeEditor,
            rangeHint,
            addButton,
            detailsButton,
            advancedButton,
            clearPreviewButton,
            feedback,
            analysisProgress]);

        playlistPreview = new PlaylistPreviewControl(text, services.Thumbnails, services.Metadata.CheckPlaylistEntryAsync) { Visible = false };
        playlistPreview.AddRequested += PlaylistAddRequested;
        playlistPreview.JoinRequested += PlaylistJoinRequested;
        playlistPreview.DashboardLayoutChanged += (_, _) => UpdateLayout();
        playlistPreview.CloseRequested += (_, _) => ClearAnalyzedPreview();
        playlistPreview.AdvancedOptionsRequested += AdvancedClicked;

        queueToolbar = new Panel();
        AppUi.BindBackground(queueToolbar);
        queueTitle = AppUi.Heading(string.Empty, 16.5f);
        admissionCountdown = AppUi.Muted();
        storageWarning = AppUi.Muted();
        AppUi.Card(storageWarning, secondary: true);
        AppTypography.Bind(storageWarning, AppTextToken.BodyStrong);
        storageWarning.Padding = new Padding(12);
        storageWarning.TextAlign = ContentAlignment.MiddleLeft;
        storageWarning.Multiline = true;
        storageWarning.AccessibleAutomationId = "QueueStorageWarning";
        storageWarning.Visible = false;
        admissionCountdown.AccessibleAutomationId = "QueueAdmissionCountdown";
        admissionCountdown.Visible = false;
        pauseButton = new DashboardButton { AccessibleAutomationId = "QueuePauseButton" };
        moreButton = new DashboardButton { Text = "…", Width = 44, AccessibleAutomationId = "QueueMenuButton" };
        AppUi.Secondary(pauseButton);
        AppUi.Secondary(moreButton);
        pauseButton.Click += (_, _) => services.Queue.SetPaused(!services.Queue.IsPaused);
        moreButton.Click += (_, _) => Application.RunOnUIThread(
            () => { BuildQueueMenu(); queueMenu.Show(
                moreButton,
                moreButton.PointToScreen(new System.Drawing.Point(0, moreButton.Height + 4))); });
        previousPlaylistResult.AccessibleAutomationId = "PlaylistPreviousAddResult";
        previousPlaylistResult.Multiline = true;
        previousPlaylistResult.Visible = false;
        queueToolbar.Controls.AddRange([queueTitle, admissionCountdown, pauseButton, moreButton, previousPlaylistResult]);
        queueSummary.Multiline = true; queueSummary.AccessibleAutomationId = "QueueOverallSummary";
        queuePageText.AccessibleAutomationId = "QueuePageSummary";
        AppUi.Secondary(queuePrevious); AppUi.Secondary(queueNext);
        queuePrevious.Click += (_, _) => { selectedItemId = null; queuePage--; BuildQueueCards(); };
        queueNext.Click += (_, _) => { selectedItemId = null; queuePage++; BuildQueueCards(); };
        queueToolbar.Controls.AddRange([queueSummary, queueProgress, queuePrevious, queueNext, queuePageText]);
        admissionCountdownTimer = new ModernFormsNext.Timer { Interval = 1000 };
        admissionCountdownTimer.Tick += (_, _) =>
        {
            if (queueStructureDirty)
            {
                queueStructureDirty = false; var reveal = pendingQueueReveal; pendingQueueReveal = null;
                BuildQueueCards(dashboard ? null : reveal);
            }
            UpdateAdmissionCountdown();
            UpdateQueueSummary();
            RefreshPlaylistGroups();
        };
        admissionCountdownTimer.Start();

        queueArea = new Panel();
        AppUi.BindBackground(queueArea);
        queueHost = new AppScrollFlowLayoutPanel
        {
            AccessibleAutomationId = "QueueList",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(0, 0, 8, 0)
        };
        AppUi.BindBackground(queueHost);
        queueHost.SizeChanged += QueueHostSizeChanged;
        queueEmpty = new Panel { Dock = DockStyle.Fill };
        AppUi.Card(queueEmpty, secondary: true);
        queueEmptyIcon = new AppVectorIcon(AppIconKind.Queue, 42, AppThemeTokens.TextSecondary);
        queueEmptyTitle = AppUi.Heading(string.Empty, 16f);
        queueEmptyTitle.TextAlign = ContentAlignment.BottomCenter;
        queueEmptyBody = AppUi.Muted();
        queueEmptyBody.TextAlign = ContentAlignment.TopCenter;
        queueEmptyBody.Multiline = true;
        queueEmpty.Controls.AddRange([queueEmptyIcon, queueEmptyTitle, queueEmptyBody]);
        queueArea.Controls.Add(queueHost);
        queueArea.Controls.Add(queueEmpty);

        Controls.AddRange([header, urlPanel, previewPanel, playlistPreview, queueToolbar, storageWarning, queueArea]);
        InitializeRoute();
        SizeChanged += ViewSizeChanged;
        VisibleChanged += ViewVisibleChanged;
        text.LanguageChanged += LanguageChanged;
        services.Queue.Changed += QueueChanged;
        services.Settings.Changed += SettingsChanged;
        services.Tools.Changed += ToolStatusChanged;
        try
        {
            if (useDashboard) { dashboard = true; rangeEditor.ResponsiveLayout = true; rangeHint.Multiline = true; EnsureDashboard(); }
            ApplyLocalization();
            SetPreviewState(PreviewState.Empty);
            BuildQueueCards();
            UpdateLayout();
        }
        catch { Dispose(); throw; }
        AppTypography.RegisterLayout(this, UpdateLayout);
    }

    private void UpdateLayout()
    {
        if (dashboard) { LayoutDashboard(); return; }
        header.Visible = urlLabel.Visible = supportedSourcesButton.Visible = true;
        pasteIcon.Visible = true; pasteButton.Visible = true; pasteButton.Text = "";
        AutoScroll = AppTypography.Scale > 1.25;
        var displayOrigin = DisplayRectangle.Location;
        const int page = 28;
        const int gap = 14;
        var compactHeight = ClientSize.Height < 660;
        var width = Math.Max(560, ClientSize.Width - (page * 2));
        var statusInline = width >= 620 && AppTypography.Scale <= 1.25f;
        var statusWidth = statusInline ? 292 : Math.Min(292, width);
        var headerHeight = statusInline
            ? compactHeight ? 52 : 62
            : compactHeight ? 96 : 102;
        header.SetBounds(page, compactHeight ? 8 : 14, width, AppTypography.TextHeight(headerHeight));
        pageTitle.SetBounds(0, 0, statusInline ? width - statusWidth - 16 : width, 36);
        enginePill.SetBounds(width - statusWidth, statusInline ? 1 : 36, statusWidth, 34);
        toolStatus.Width = statusWidth - 44;
        pageSubtitle.SetBounds(0, statusInline ? compactHeight ? 32 : 38 : 74, width, 24);
        AppTypography.ReflowRows(header);
        toolStatus.SetBounds(32, (enginePill.Height - AppTypography.TextHeight(24)) / 2, enginePill.Width - 44, AppTypography.TextHeight(24));
        toolStatusDot.Top = (enginePill.Height - toolStatusDot.Height) / 2;

        var sectionGap = compactHeight ? 4 : 8;
        urlPanel.SetBounds(page, header.Bottom + sectionGap, width, AppTypography.TextHeight(compactHeight ? 96 : 108));
        urlLabel.SetBounds(22, compactHeight ? 8 : 12, width - 310, 24);
        supportedSourcesButton.SetBounds(width - 276, compactHeight ? 7 : 11, 254, 28);
        var analyzeWidth = width < 760 ? 112 : 136;
        var inputTop = compactHeight ? 38 : 48;
        const int inputHeight = 48;
        analyzeButton.SetBounds(width - 22 - analyzeWidth, inputTop, analyzeWidth, inputHeight);
        pasteButton.SetBounds(analyzeButton.Left - 10 - inputHeight, inputTop, inputHeight, inputHeight);
        inputMode.SetBounds(22, inputTop, 118, inputHeight);
        urlInput.SetBounds(inputMode.Right + 8, inputTop, Math.Max(90, pasteButton.Left - inputMode.Right - 18), inputHeight);
        AppTypography.ReflowRows(urlPanel);

        var previewTop = LayoutRoute(page, urlPanel.Bottom + 6, width) + gap;
        compactHeight |= AppearancePresentation.Current.Downloads.AnalysisDensity == AppearanceDensity.Compact;
        var checkHeight = previewState == PreviewState.PlaylistAnalyzed && playlistPreview.HasChecks ? 60 : 0;
        var previewHeight = AppTypography.TextHeight(GetPreviewHeight(compactHeight) + checkHeight + Math.Max(0, AppearancePresentation.DensityExtra(AppearancePresentation.Current.Downloads.AnalysisDensity)));
        previewPanel.SetBounds(page, previewTop, width, previewHeight);
        clearPreviewButton.SetBounds(width - 42, 10, 30, 30);
        playlistPreview.SetBounds(page, previewTop, width, previewHeight);
        var analyzed = previewState == PreviewState.Analyzed;
        var mediaPreview = analyzed;
        rangeHint.Visible = analyzed && rangeEditor.IsCustom;
        var thumbnailWidth = mediaPreview
            ? Math.Clamp((int)Math.Round(width * 0.18d), 176, 216)
            : compactHeight ? 96 : 112;
        var thumbnailHeight = mediaPreview
            ? (int)Math.Round(thumbnailWidth * 9d / 16d)
            : compactHeight ? 64 : 72;
        var thumbnailTop = Math.Max(12, (previewHeight - thumbnailHeight) / 2);
        previewPlaceholder.SetBounds(22, thumbnailTop, thumbnailWidth, thumbnailHeight);
        previewImage.SetBounds(22, thumbnailTop, thumbnailWidth, thumbnailHeight);
        previewIcon.SetBounds(
            (thumbnailWidth - previewIcon.Width) / 2,
            Math.Max(6, (thumbnailHeight - previewIcon.Height) / 2),
            previewIcon.Width,
            previewIcon.Height);
        var detailsLeft = previewPlaceholder.Right + 20;
        var detailsWidth = width - detailsLeft - 22;
        if (analyzed)
        {
            sourceSummary.SetBounds(22, Math.Max(6, thumbnailTop - 36), thumbnailWidth, 34);
            previewTitle.SetBounds(detailsLeft, 9, detailsWidth - 36, 34);
            previewFacts.SetBounds(detailsLeft, 44, detailsWidth, 20);
            var fieldGap = 10;
            var comboWidth = Math.Max(130, (detailsWidth - fieldGap) / 2);
            qualityLabel.SetBounds(detailsLeft, 64, comboWidth, 15);
            containerLabel.SetBounds(detailsLeft + comboWidth + fieldGap, 64, comboWidth, 15);
            quality.SetBounds(detailsLeft, 80, comboWidth, 32);
            container.SetBounds(quality.Right + fieldGap, 80, comboWidth, 32);
            rangeEditor.SetBounds(detailsLeft, 118, detailsWidth, rangeEditor.IsCustom && AppTypography.Scale > 1.25 ? 76 : 34);
            var rangeOffset = rangeEditor.IsCustom ? AppTypography.Scale > 1.25 ? 60 : 20 : 0;
            rangeHint.SetBounds(detailsLeft, 152 + Math.Max(0, rangeOffset - 20), detailsWidth, 18);
            feedback.SetBounds(detailsLeft, (compactHeight ? 148 : 154) + rangeOffset, detailsWidth, 17);
            var actionTop = (compactHeight ? 168 : 176) + rangeOffset;
            var detailsActionWidth = Math.Min(132, Math.Max(112, detailsWidth / 4));
            var addWidth = Math.Min(184, Math.Max(154, detailsWidth / 3));
            detailsButton.SetBounds(detailsLeft, actionTop, detailsActionWidth, 34);
            addButton.SetBounds(detailsButton.Right + 10, actionTop, addWidth, 34);
            advancedButton.SetBounds(22, actionTop, thumbnailWidth, 34);
        }
        else
        {
            var copyTop = previewState switch
            {
                PreviewState.Empty => Math.Max(16, (previewHeight - 68) / 2),
                _ => 18
            };
            previewTitle.SetBounds(detailsLeft, copyTop, detailsWidth, 30);
            previewFacts.SetBounds(detailsLeft, copyTop + 32, detailsWidth, 40);
            feedback.SetBounds(detailsLeft, previewFacts.Bottom + 4, detailsWidth, 22);
            analysisProgress.SetBounds(detailsLeft, previewFacts.Bottom + 8, Math.Max(180, detailsWidth - 12), 10);
        }

        AppTypography.ReflowRows(previewPanel);
        // Thumbnails keep their independent 16:9 bounds, not text scaling.
        previewPlaceholder.Top = previewImage.Top = thumbnailTop;
        queueToolbar.SetBounds(page, previewTop + previewHeight + gap, width, AppTypography.TextHeight(compactHeight ? 44 : 50));
        moreButton.SetBounds(width - 44, compactHeight ? 3 : 5, 44, 40);
        pauseButton.SetBounds(moreButton.Left - 12 - 164, compactHeight ? 3 : 5, 164, 40);
        var countdownLeft = Math.Max(180, pauseButton.Left - 190);
        queueTitle.SetBounds(0, compactHeight ? 4 : 7, countdownLeft - 8, 34);
        admissionCountdown.SetBounds(countdownLeft, compactHeight ? 8 : 11,
            Math.Max(0, pauseButton.Left - countdownLeft - 8), 28);
        AppTypography.ReflowRows(queueToolbar);

        var summaryTop = queueToolbar.Height;
        queueSummary.SetBounds(0, summaryTop, width, AppTypography.TextHeight(44));
        queueProgress.SetBounds(0, queueSummary.Bottom + 2, width, 5);
        queuePrevious.SetBounds(0, queueProgress.Bottom + 5, 38, 30);
        queueNext.SetBounds(44, queueProgress.Bottom + 5, 38, 30);
        queuePageText.SetBounds(92, queueProgress.Bottom + 5, width - 92, 30);
        if (queueSummary.Visible) queueToolbar.Height = (queuePageText.Visible ? queuePageText.Bottom : queueProgress.Bottom) + 4;
        LayoutPreviousPlaylistResult();
        var queueTop = queueToolbar.Bottom + 4;
        if (services.Queue.Storage.State.IsBlocked)
        {
            storageWarning.SetBounds(page, queueTop, width, AppTypography.TextHeight(services.Queue.Storage.State.PersistenceDegraded ? 136 : 108));
            queueTop = storageWarning.Bottom + 4;
        }
        queueArea.SetBounds(page, queueTop, width, Math.Max(100, ClientSize.Height - queueTop - 16));
        var emptyCenter = Math.Max(70, queueEmpty.Height / 2);
        queueEmptyIcon.SetBounds(Math.Max(12, (queueEmpty.Width - queueEmptyIcon.Width) / 2), Math.Max(10, emptyCenter - 74), queueEmptyIcon.Width, queueEmptyIcon.Height);
        queueEmptyTitle.SetBounds(24, queueEmptyIcon.Bottom + 8, Math.Max(200, queueEmpty.Width - 48), 34);
        queueEmptyBody.SetBounds(48, queueEmptyTitle.Bottom + 4, Math.Max(160, queueEmpty.Width - 96), 48);
        ResizeCards();
        foreach (var control in new Control[] { header, urlPanel, previewPanel, playlistPreview, queueToolbar, queueArea }) { control.Left += displayOrigin.X; control.Top += displayOrigin.Y; }
    }

    private int GetPreviewHeight(bool compact)
        => (previewState, compact) switch
        {
            (PreviewState.Empty, false) => EmptyPreviewHeight,
            (PreviewState.Analyzing, false) => AnalyzingPreviewHeight,
            (PreviewState.Failed, false) => FailedPreviewHeight,
            (PreviewState.Analyzed, false) => AnalyzedPreviewHeight + (rangeEditor.IsCustom ? AppTypography.Scale > 1.25 ? 60 : 20 : 0),
            (PreviewState.PlaylistAnalyzed, false) => ClientSize.Width >= 1016 ? 380 : 420,
            (PreviewState.Empty, true) => CompactEmptyPreviewHeight,
            (PreviewState.Analyzing, true) => CompactAnalyzingPreviewHeight,
            (PreviewState.Failed, true) => CompactFailedPreviewHeight,
            (PreviewState.PlaylistAnalyzed, true) => ClientSize.Width >= 1016 ? 310 : 350,
            _ => CompactAnalyzedPreviewHeight + (rangeEditor.IsCustom ? AppTypography.Scale > 1.25 ? 60 : 20 : 0)
        };

    private async void PasteClicked(object? sender, EventArgs e)
    {
        try
        {
            var clipboardText = await Clipboard.GetTextAsync();
            if (!string.IsNullOrWhiteSpace(clipboardText))
            {
                inputMode.SelectedIndex = 0;
                urlInput.Text = clipboardText.Trim();
                if (!YtDlpMetadataService.TryValidateSourceUrl(urlInput.Text, out _, out _))
                    feedback.Text = text["Downloads.InvalidUrl"];
            }
        }
        catch (Exception ex)
        {
            services.Logger.Error("Clipboard read failed.", ex);
            feedback.Text = text["Downloads.ClipboardError"];
        }
    }

    private void UrlChanged(object? sender, EventArgs e)
    {
        if (sender is not null)
        {
            ordinaryAttempt = false;
            if (routeLocked) { InvalidateReview(); return; }
            analyzeCancellation?.Cancel();
            if (previewState is PreviewState.Analyzed or PreviewState.PlaylistAnalyzed or PreviewState.Analyzing)
                ClearAnalyzedPreview();
        }
        addressNetwork.Enabled = !routeDialog && !quickPending && !string.IsNullOrWhiteSpace(urlInput.Text);
        analyzeButton.Enabled = SearchMode ? SearchPending || LocalVodSearch.TryPhrase(urlInput.Text, out _) :
            YtDlpMetadataService.TryValidateSourceUrl(urlInput.Text, out _, out _);
        if (SearchMode && dashboardAdd is not null) dashboardAdd.Enabled = analyzeButton.Enabled;
        if (string.IsNullOrWhiteSpace(urlInput.Text) && analyzedMetadata is null)
            SetPreviewState(PreviewState.Empty);
    }

    public Task AcceptExternalUrlAsync(string sourceUrl, bool autoAnalyze)
    {
        if (!Infrastructure.ExternalMediaRequest.TryValidateSource(sourceUrl, out var normalized))
            throw new ArgumentException("Unsupported external media URL.", nameof(sourceUrl));
        inputMode.SelectedIndex = 0;
        urlInput.Text = normalized;
        return autoAnalyze ? AnalyzeAsync() : Task.CompletedTask;
    }

    public Task AcceptCheckedSourceAsync(SourceCheckResult request)
        => AcceptDesktopUrlAsync(request.SourceUrl, request.Playlist is not null);

    internal Task AcceptDesktopUrlAsync(string sourceUrl, bool detectedPlaylist = false)
    {
        if (!YtDlpMetadataService.TryValidateSourceUrl(sourceUrl, out var normalized, out _))
        {
            feedback.Text = text["Downloads.InvalidUrl"];
            return Task.CompletedTask;
        }
        inputMode.SelectedIndex = 0;
        urlInput.Text = normalized;
        return AnalyzeAsync(detectedPlaylist);
    }

    public async Task AcceptExternalRequestAsync(Infrastructure.ExternalMediaRequest request)
    {
        if (routeLocked) return;
        if (!Infrastructure.ExternalMediaRequest.TryValidateSource(request.SourceUrl, out var normalized))
            throw new ArgumentException("Unsupported external media URL.", nameof(request));
        inputMode.SelectedIndex = 0;
        if (request.Intent is not null)
        {
            urlInput.Text = normalized;
            ClearAnalyzedPreview();
            if (request.Intent == Infrastructure.ExternalMediaIntent.Open) return;
            await services.Tools.EnsureAnalysisReadyAsync(lifetimeCancellation.Token);
            var result = await services.SourceCheck.CheckAsync(normalized, lifetimeCancellation.Token);
            switch (ExternalMediaPolicy.Route(request, result))
            {
                case ExternalMediaRoute.LiveConfirmation:
                    LiveRequested?.Invoke(this, new LiveNavigationRequest(normalized, result.Metadata,
                        result.Metadata is null ? MediaAvailabilityKind.Upcoming : MediaAvailabilityPolicy.Classify(result.Metadata)));
                    return;
                case ExternalMediaRoute.Error:
                    SetPreviewState(PreviewState.Failed);
                    feedback.Text = text[result.MessageKey ?? "Error.Download.Authentication"];
                    return;
                case ExternalMediaRoute.PlaylistSelection:
                    if (!request.AutoQueuePlaylist)
                    {
                        await AcceptDesktopUrlAsync(normalized, detectedPlaylist: true);
                        playlistPreview.SetOptions(request.RequestedQualityPresetId, request.RequestedContainer);
                        return;
                    }
                    // Only an explicit YouTube playlist confirmation retains the existing Add entire playlist action.
                    break;
                case ExternalMediaRoute.VideoPreview:
                    await AcceptDesktopUrlAsync(normalized);
                    if (analyzedMetadata is not null)
                    {
                        SelectContainer(request.RequestedContainer);
                        PopulateAvailableQualities(analyzedMetadata, request.RequestedQualityPresetId);
                    }
                    return;
                case ExternalMediaRoute.QuickQueue:
                    var uri = new Uri(normalized);
                    var youtube = uri.Host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be";
                    if (!youtube) request = request with { RequestedQualityPresetId = "best", RequestedContainer = PreferredVideoContainer.Auto };
                    break;
            }
        }
        if (!request.AutoQueue)
        {
            await AcceptExternalUrlAsync(normalized, request.AutoAnalyze);
            if (analyzedMetadata is not null)
            {
                SelectContainer(request.RequestedContainer);
                PopulateAvailableQualities(analyzedMetadata, request.RequestedQualityPresetId);
            }
            else if (YtDlpMetadataService.IsPlaylistUrl(normalized))
                playlistPreview.SetOptions(request.RequestedQualityPresetId, request.RequestedContainer);
            return;
        }

        // Quick downloads use a separate analysis path so another browser request cannot
        // cancel an in-progress request by replacing the manual preview's token.
        urlInput.Text = normalized;
        await services.Tools.EnsureAnalysisReadyAsync(lifetimeCancellation.Token);
        var preset = QualityPreset.Find(request.RequestedQualityPresetId ?? services.Settings.Current.DefaultQualityPresetId);
        if (YtDlpMetadataService.IsPlaylistUrl(normalized))
        {
            if (!request.AutoQueuePlaylist)
            {
                await AcceptExternalUrlAsync(normalized, true);
                return;
            }
            var playlist = await services.Metadata.AnalyzePlaylistAsync(normalized, lifetimeCancellation.Token);
            var selection = new PlaylistSelection(playlist);
            services.Queue.AddRangeSkippingDuplicates(DownloadPreparation.PreparePlaylist(selection, preset, request.RequestedContainer,
                subtitles: services.Settings.Current.SubtitleDefaults,
                sponsorBlock: services.Settings.Current.SponsorBlockDefaults, subtitleLevel: YtDlpConfigurationLevel.Global));
        }
        else
        {
            var metadata = await services.Metadata.AnalyzeAsync(normalized, lifetimeCancellation.Token);
            var availability = MediaAvailabilityPolicy.Classify(metadata);
            if (availability is MediaAvailabilityKind.ActiveLive or MediaAvailabilityKind.Upcoming)
            {
                LiveRequested?.Invoke(this, new LiveNavigationRequest(normalized, metadata, availability));
                return;
            }
            services.Queue.AddRangeSkippingDuplicates([
                DownloadPreparation.PrepareVideo(metadata, preset, request.RequestedContainer,
                    subtitles: services.Settings.Current.SubtitleDefaults,
                    sponsorBlock: services.Settings.Current.SponsorBlockDefaults, subtitleLevel: YtDlpConfigurationLevel.Global)]);
        }
    }

    public void ShowExternalRequestError(Exception? error = null)
    {
        SetPreviewState(PreviewState.Failed);
        feedback.Text = error is null ? text["Error.Generic"]
            : text[DownloadFailureClassifier.Classify(error).UserMessageKey];
    }

    private async void AnalyzeClicked(object? sender, EventArgs e)
    {
        if (routeLocked && !SearchMode)
        {
            if (analyzeCancellation is not null) InvalidateReview();
            else ReviewNetwork(sender, e);
            return;
        }
        if (SearchPending) { analyzeCancellation?.Cancel(); return; }
        await AnalyzeAsync(search: SearchMode);
    }

    private async Task AnalyzeAsync(bool detectedPlaylist = false, bool search = false, Discovery? review = null)
    {
        if (routeLocked && !search && review is null) return;
        InvalidatePlaylistAnalysis();
        if (!search && review is null) ordinaryAttempt = true;
        analyzeCancellation?.Cancel();
        playlistPreview.CancelChecks();
        var currentAnalysis = new CancellationTokenSource();
        analyzeCancellation = currentAnalysis;
        var cancellationToken = currentAnalysis.Token;
        var sourceUrl = urlInput.Text;
        analyzeButton.Enabled = review is not null;
        analyzedMetadata = null;
        previewImage.Image = null;
        preparedPreset = null;
        explicitEnhancements = false;
        currentSubtitles = services.Settings.Current.SubtitleDefaults.Copy();
        currentSubtitleLevel = YtDlpConfigurationLevel.Global;
        currentMedia = null;
        currentSponsorSelection = null;
        currentSponsorBlock = services.Settings.Current.SponsorBlockDefaults.Copy();
        SetPreviewState(PreviewState.Analyzing);
        if (review is not null) UpdateInputText();
        if (search)
        {
            UrlChanged(null, EventArgs.Empty);
            UpdateInputText();
        }

        try
        {
            if (search)
            {
                var hits = await services.LocalSearch.SearchAsync(sourceUrl, cancellationToken);
                if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                    return;
                playlistPreview.ShowPlaylist(hits, services.Settings.Current.DefaultQualityPresetId,
                    services.Settings.Current.PreferredVideoContainer, isSearch: true);
                await ApplyPlaylistScopeAsync();
                if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                    return;
                SetPreviewState(PreviewState.PlaylistAnalyzed);
                playlistPreview.SetFeedback(hits.EntryCount == 0 ? text["Discovery.NoResults"] : "");
                CapturePresetBaseline();
                return;
            }
            await services.Tools.EnsureAnalysisReadyAsync(cancellationToken);
            if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                return;
            if (detectedPlaylist || YtDlpMetadataService.IsPlaylistUrl(sourceUrl))
            {
                var playlist = await services.Metadata.AnalyzeLocalPlaylistAsync(sourceUrl, cancellationToken, detectedPlaylist);
                if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                    return;
                playlistPreview.ShowPlaylist(
                    playlist,
                    services.Settings.Current.DefaultQualityPresetId,
                    services.Settings.Current.PreferredVideoContainer, services.Settings.Current.AllowMetadataOnlyAnalysis);
                await ApplyPlaylistScopeAsync();
                if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                    return;
                SetPreviewState(PreviewState.PlaylistAnalyzed);
                CapturePresetBaseline();
            }
            else
            {
                VideoMetadata response;
                if (review is not null)
                {
                    var digest = await services.Metadata.ReviewedRouteDigestAsync(cancellationToken);
                    if (!Current(review) || cancellationToken.IsCancellationRequested) { CheckReview(); return; }
                    discovery = review = review with { Digest = digest };
                    response = await services.Metadata.AnalyzeReviewedAsync(sourceUrl, review.Network, digest, cancellationToken);
                    if (!Current(review) || cancellationToken.IsCancellationRequested) { CheckReview(); return; }
                    currentMedia = new(Workflow: new(Network: review.Network));
                    currentSponsorBlock = new();
                    currentSubtitles = new();
                }
                else response = await services.Metadata.AnalyzeLocalAsync(sourceUrl, cancellationToken);
                if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis) || cancellationToken.IsCancellationRequested)
                    return;
                analyzedMetadata = response;
                var availability = MediaAvailabilityPolicy.Classify(analyzedMetadata);
                if (availability is MediaAvailabilityKind.ActiveLive or MediaAvailabilityKind.Upcoming)
                {
                    LiveRequested?.Invoke(this, new LiveNavigationRequest(sourceUrl, analyzedMetadata, availability));
                    ClearAnalyzedPreview();
                }
                else
                {
                    SetPreviewState(PreviewState.Analyzed);
                    PopulateMetadata(analyzedMetadata);
                    CapturePresetBaseline();
                    feedback.Text = availability == MediaAvailabilityKind.Ready
                        ? text.Get("Downloads.FormatsFound", analyzedMetadata.Formats.Count)
                        : text[DownloadFailureClassifier.Classify(new MediaAvailabilityException(availability)).UserMessageKey];
                    UpdateQualityAction();
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!disposed && ReferenceEquals(analyzeCancellation, currentAnalysis))
            {
                feedback.Text = text["Downloads.AnalysisCancelled"];
                SetPreviewState(PreviewState.Empty);
            }
        }
        catch (Exception ex)
        {
            var failure = search ? null : DownloadFailureClassifier.Classify(ex);
            if (failure is not null && review is null)
                FailureEvidence.Record(services.Logger, DiagnosticModule.Downloads, DiagnosticStage.Metadata,
                    Guid.NewGuid(), error: ex, failure: failure, level: DiagnosticLevel.Error,
                    reason: failure.Category == DownloadFailureCategory.Authentication
                        ? DiagnosticReason.TOOL_AUTHENTICATION_REQUIRED : null);
            if (disposed || !ReferenceEquals(analyzeCancellation, currentAnalysis)) return;
            if (review is not null)
            {
                InvalidateReview();
                SetPreviewState(PreviewState.Failed);
                feedback.Text = text[ex is ArgumentException or InvalidDataException ? "Network.RouteJob" :
                    failure!.UserMessageKey];
                return;
            }
            if (failure?.Category == DownloadFailureCategory.Upcoming)
            {
                LiveRequested?.Invoke(this, new LiveNavigationRequest(sourceUrl, null, MediaAvailabilityKind.Upcoming));
                ClearAnalyzedPreview();
                return;
            }
            analyzedMetadata = null;
            previewImage.Image = null;
            quality.Items.Clear();
            SetPreviewState(PreviewState.Failed);
            feedback.Text = text[search
                ? ex.Message is LocalVodSearch.InvalidPhrase or LocalVodSearch.InvalidResult ? ex.Message : LocalVodSearch.InvalidResult
                : failure!.UserMessageKey];
        }
        finally
        {
            if (!disposed && ReferenceEquals(analyzeCancellation, currentAnalysis))
            {
                analyzeCancellation = null;
                UrlChanged(null, EventArgs.Empty);
                if (search || review is not null) UpdateInputText();
            }
            currentAnalysis.Dispose();
        }
    }

    private void SetPreviewState(PreviewState state)
    {
        var stateChanged = previewState != state;
        if (state == PreviewState.Analyzing && stateChanged)
            rangeEditor.Reset();
        previewState = state;
        var analyzed = state == PreviewState.Analyzed;
        var hasOptions = analyzed && analyzedMetadata?.MetadataOnly != true;
        previewPanel.Visible = state != PreviewState.PlaylistAnalyzed;
        playlistPreview.Visible = state == PreviewState.PlaylistAnalyzed;
        previewImage.Visible = analyzed && previewImage.Image is not null;
        sourceSummary.Visible = analyzed;
        previewPlaceholder.Visible = !previewImage.Visible;
        qualityLabel.Visible = hasOptions;
        quality.Visible = hasOptions;
        containerLabel.Visible = hasOptions;
        container.Visible = hasOptions;
        rangeEditor.Visible = hasOptions;
        rangeHint.Visible = hasOptions && rangeEditor.IsCustom;
        addButton.Visible = hasOptions;
        detailsButton.Visible = analyzed;
        advancedButton.Visible = hasOptions;
        clearPreviewButton.Visible = hasOptions;
        analysisProgress.Visible = state == PreviewState.Analyzing;
        feedback.Visible = analyzed || state == PreviewState.Failed;
        quality.Enabled = hasOptions && quality.Items.Count > 0;
        container.Enabled = hasOptions && container.Items.Count > 0;
        addButton.Enabled = quality.Enabled && quality.SelectedItem is not null && (!routeLocked || jobReviewed);
        detailsButton.Enabled = analyzedMetadata is not null;
        advancedButton.Enabled = analyzedMetadata is not null;
        addButton.Text = text["Downloads.AddToQueue"];
        if (state == PreviewState.Empty)
        {
            previewTitle.Text = text["Downloads.EmptyTitle"];
            previewFacts.Text = text["Downloads.EmptyBody"];
            feedback.Text = string.Empty;
        }
        else if (state == PreviewState.Analyzing)
        {
            previewTitle.Text = text["Downloads.AnalyzingTitle"];
            previewFacts.Text = text["Downloads.AnalyzingBody"];
            feedback.Text = string.Empty;
        }
        else if (state == PreviewState.Failed)
        {
            previewTitle.Text = text["Downloads.AnalysisFailedTitle"];
            previewFacts.Text = text["Downloads.AnalysisFailedBody"];
            feedback.Text = text["Error.Generic"];
        }


        UpdateLayout();
        if (stateChanged)
            AnimatePreviewState();
    }

    private void ClearAnalyzedPreview()
    {
        InvalidatePlaylistAnalysis();
        discovery = null;
        jobReviewed = false;
        UiCrashDiagnostics.VerifyUiThread("downloads.clear-preview");
        playlistPreview.CancelChecks();
        analyzedMetadata = null;
        preparedPreset = null;
        explicitEnhancements = false;
        previewImage.Image = null;
        currentSubtitles = services.Settings.Current.SubtitleDefaults.Copy();
        currentSubtitleLevel = YtDlpConfigurationLevel.Global;
        currentMedia = null;
        currentSponsorSelection = null;
        currentSponsorBlock = services.Settings.Current.SponsorBlockDefaults.Copy();
        quality.SelectedIndex = -1;
        quality.Items.Clear();
        container.SelectedIndex = -1;
        container.Items.Clear();
        rangeEditor.Reset();
        SetPreviewState(PreviewState.Empty);
        UiCrashDiagnostics.Record("preview.clear");
    }

    private void AnimatePreviewState()
    {
        previewPanel.CancelAnimations();
        previewPanel.Opacity = 0.86f;
        previewPanel.TranslationY = 6f;
        _ = Task.WhenAll(
            previewPanel.FadeToAsync(1f, 190, Easings.CubicOut),
            previewPanel.TranslateToAsync(0f, 0f, 190, Easings.CubicOut));
    }

    private void PopulateMetadata(VideoMetadata metadata)
    {
        sourceSummary.Multiline = true;
        var sourceFacts = ExtractorIdentityService.Facts(metadata);
        var sourceName = string.IsNullOrWhiteSpace(sourceFacts.Identity.DisplayName)
            ? text["Common.NotAvailable"] : sourceFacts.Identity.DisplayName;
        sourceSummary.Text = $"{text["Sources.Source"]}: {sourceName}" + Environment.NewLine +
            text[$"Sources.Type.{sourceFacts.Kind}"];
        previewTitle.Text = metadata.Title;
        previewFacts.Text = $"{metadata.DisplayChannel}  •  {FormatDuration(metadata.DurationSeconds)}  •  {FormatViews(metadata.ViewCount)}  •  {FormatDate(metadata.UploadDate)}";
        if (metadata.MetadataOnly)
        {
            quality.Items.Clear();
            container.Items.Clear();
            addButton.Enabled = false;
            feedback.Text = text["Analysis.MetadataOnly"];
        }
        else
        {
            PopulateContainers(SelectedContainer());
            PopulateAvailableQualities(metadata);
        }
        if (discovery is null) _ = LoadPreviewThumbnailAsync(metadata.ThumbnailUrl);
    }

    private void PopulateAvailableQualities(VideoMetadata metadata, string? selectedPresetId = null)
    {
        var currentPresetId = selectedPresetId ?? (quality.SelectedItem as LocalizedOption<QualityPreset>)?.Value.Id
            ?? services.Settings.Current.DefaultQualityPresetId;
        quality.Items.Clear();
        foreach (var preset in FormatSelector.GetAvailablePresets(metadata, SelectedContainer(), allowDirectOriginal: true))
            quality.Items.Add(new LocalizedOption<QualityPreset>(preset, text[$"Quality.{preset.Id}"]));
        if (quality.Items.Count == 0 && LocalRouteApproval.NeedsCombinedProbe(metadata, currentMedia))
            quality.Items.Add(new LocalizedOption<QualityPreset>(QualityPreset.Find("best"), text["Quality.best"]));
        // A saved audio choice or height limit needs an explicit change to Original.
        if (quality.Items.Count == 1 && quality.Items[0] is LocalizedOption<QualityPreset> only &&
            only.Value == QualityPreset.Original && currentPresetId is not ("best" or "original"))
            quality.SelectedIndex = -1;
        else SelectQuality(currentPresetId);
        quality.Enabled = quality.Items.Count > 0;
        UpdateQualityAction();
    }

    private void UpdateQualityAction()
    {
        addButton.Enabled = quality.Enabled && quality.SelectedItem is not null && (!routeLocked || jobReviewed);
        if (analyzedMetadata is { } source && FormatSelector.OffersOriginal(source, PreferredVideoContainer.Auto))
            feedback.Text = addButton.Enabled ? text.Get("Downloads.FormatsFound", source.Formats.Count) : text["Downloads.OriginalHint"];
    }

    private void PopulateContainers(PreferredVideoContainer selected)
    {
        container.SelectedIndex = -1;
        container.Items.Clear();
        foreach (var value in Enum.GetValues<PreferredVideoContainer>())
            container.Items.Add(new LocalizedOption<PreferredVideoContainer>(value, text[$"Container.{value}"]));
        SelectContainer(selected);
    }

    private PreferredVideoContainer SelectedContainer() =>
        (container.SelectedItem as LocalizedOption<PreferredVideoContainer>)?.Value
        ?? services.Settings.Current.PreferredVideoContainer;

    private void SelectContainer(PreferredVideoContainer selected)
    {
        for (var index = 0; index < container.Items.Count; index++)
            if (container.Items[index] is LocalizedOption<PreferredVideoContainer> option && option.Value == selected)
            {
                container.SelectedIndex = index;
                return;
            }
        if (container.Items.Count > 0)
            container.SelectedIndex = 0;
    }

    private void ContainerChanged(object? sender, EventArgs e)
    {
        if (analyzedMetadata is { MetadataOnly: false })
            PopulateAvailableQualities(analyzedMetadata);
    }

    private void SelectQuality(string presetId)
    {
        for (var index = 0; index < quality.Items.Count; index++)
        {
            if (quality.Items[index] is LocalizedOption<QualityPreset> option && option.Value.Id == presetId)
            {
                quality.SelectedIndex = index;
                return;
            }
        }
        if (quality.Items.Count > 0)
            quality.SelectedIndex = 0;
    }

    private Task LoadPreviewThumbnailAsync(string? url)
    {
        if (!services.Settings.Current.DownloadThumbnail) return Task.CompletedTask;
        var expectedMetadata = analyzedMetadata;
        return ThumbnailImageBinding.For(previewImage).LoadAsync(services.Thumbnails, url, lifetimeCancellation.Token,
            () => { previewImage.Visible = true; previewPlaceholder.Visible = false; },
            () => !disposed && ReferenceEquals(expectedMetadata, analyzedMetadata));
    }

    private bool checkingHistoryDuplicates;

    private async Task<bool> ConfirmHistoryDuplicatesAsync(IEnumerable<string> sources, string acceptText, Func<bool>? stillCurrent = null)
    {
        if (checkingHistoryDuplicates || disposed) return false;
        checkingHistoryDuplicates = true;
        Task<DialogResult> Show(Form dialog, Form owner) => stillCurrent?.Invoke() == false
            ? Task.FromResult(DialogResult.Cancel)
            : ShowDuplicateReview?.Invoke(dialog, owner) ?? dialog.ShowDialog(owner);
        try
        {
            return await HistoryDuplicateDialog.ConfirmAsync(services, FindForm(), sources, acceptText,
                lifetimeCancellation.Token, show: Show) && !disposed && stillCurrent?.Invoke() != false;
        }
        finally { checkingHistoryDuplicates = false; }
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        var review = discovery;
        if (routeLocked && (review is null || !jobReviewed || !Current(review)))
        {
            CheckReview();
            if (analyzedMetadata is not null) AdvancedClicked(sender, e);
            return;
        }
        if (analyzedMetadata is not { MetadataOnly: false } || quality.SelectedItem is not LocalizedOption<QualityPreset> selected)
            return;
        try
        {
            if (!rangeEditor.TryGetRange(analyzedMetadata.DurationSeconds,
                    analyzedMetadata.IsLive == true || analyzedMetadata.LiveStatus == "is_live",
                    out var requestedRange, out var rangeError))
            {
                feedback.Text = text[rangeError!];
                return;
            }
            if (currentSponsorSelection is null && services.Queue.ContainsPendingOrActive(analyzedMetadata.Id, selected.Value.Id, SelectedContainer(),
                    requestedRange, currentSubtitles, currentSponsorBlock, currentMedia))
            {
                feedback.Text = text["Downloads.AlreadyQueued"];
                return;
            }
            var selectedContainer = SelectedContainer();
            if (!CanQueueWithEnhancements(requestedRange, out var enhancementError))
            {
                feedback.Text = enhancementError;
                return;
            }
            var item = DownloadPreparation.PrepareVideo(analyzedMetadata, selected.Value, selectedContainer,
                requestedRange, currentSubtitles, currentSponsorBlock, preparedPreset, currentSubtitleLevel,
                currentMedia, explicitEnhancements, allowLocalWorkingAudio: true, localSponsor: currentSponsorSelection, localDownloads: true);
            var approved = analyzedMetadata;
            if (!await ConfirmHistoryDuplicatesAsync([item.SourceUrl], addButton.Text) ||
                !ReferenceEquals(approved, analyzedMetadata)) return;
            if (item.SponsorApproval is { } approval)
            {
                await new SponsorServers(services.Paths).ResolveAsync(approval, lifetimeCancellation.Token);
                if (disposed || !ReferenceEquals(approved, analyzedMetadata)) return;
            }
            if (review is not null && (!await ConfirmCurrentRouteAsync(review) ||
                !ReferenceEquals(approved, analyzedMetadata) || item.MediaIntent != currentMedia)) return;
            if (services.Queue.AddRangeSkippingDuplicates([item]).Added == 0)
            {
                feedback.Text = text["Downloads.AlreadyQueued"];
                return;
            }
            if (currentSponsorSelection is { } granted)
                currentSponsorSelection = granted with { Consent = false, Reencode = false, KeepFull = false };
            if (review is not null) InvalidateReview();
            else if (currentMedia?.Workflow?.Network is { RequiresRouteReview: true } network)
            {
                currentMedia = currentMedia with { Workflow = currentMedia.Workflow with
                {
                    Network = network with { DisableAutomaticXff = false, VerificationProxy = null }
                } };
            }
            selectedItemId = item.Id;
            feedback.Text = text.Get("Downloads.Added", item.Title);
        }
        catch (OperationCanceledException) when (disposed || lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            services.Logger.Error("Adding a queue item failed.", ex);
            feedback.Text = text[ex is ArgumentException { Message: "CommentOptions.Scope" or "Network.RouteJob" }
                ? ex.Message : DownloadFailureClassifier.Classify(ex).UserMessageKey];
        }
    }

    private ApprovedPlaylistInputs? stagedInputs;
    private bool playlistAdmissionPending;
    private long playlistAnalysis;
    private QueueBatchAddResult? lastPlaylistResult;

    private void InvalidatePlaylistAnalysis()
    {
        // A cleared preview can still retain its model, and a new analysis can have the same URL.
        playlistAnalysis++;
        if (lastPlaylistResult is not null) ShowPreviousPlaylistResult();
    }

    private void ShowPreviousPlaylistResult()
    {
        previousPlaylistResult.Text = previousPlaylistResult.AccessibleName = lastPlaylistResult is { } result
            ? text.Get("Playlist.PreviousSelectionResult", result.Added, result.DuplicatesSkipped)
            : text["Playlist.PreviousSelectionCancelled"];
        previousPlaylistResult.Visible = true;
    }

    private void LayoutPreviousPlaylistResult()
    {
        if (!previousPlaylistResult.Visible) return;
        previousPlaylistResult.SetBounds(0, queueToolbar.Height, queueToolbar.Width, AppTypography.TextHeight(46));
        queueToolbar.Height = previousPlaylistResult.Bottom;
    }

    private async void PlaylistAddRequested(object? sender, EventArgs e)
    {
        if (disposed || playlistAdmissionPending || previewState != PreviewState.PlaylistAnalyzed ||
            playlistPreview.Selection is not { } selection) return;
        var analysis = playlistAnalysis;
        bool StillCurrent() => !disposed && analysis == playlistAnalysis &&
            previewState == PreviewState.PlaylistAnalyzed && ReferenceEquals(selection, playlistPreview.Selection);
        playlistAdmissionPending = true;
        lastPlaylistResult = null;
        previousPlaylistResult.Visible = false;
        try
        {
            if (!playlistPreview.TryGetRange(out var requestedRange, out var rangeError))
            {
                playlistPreview.SetFeedback(text[rangeError!]);
                return;
            }
            if (!CanQueueWithEnhancements(requestedRange, out var enhancementError))
            {
                playlistPreview.SetFeedback(enhancementError);
                return;
            }
            var effective = explicitEnhancements ? currentMedia : preparedPreset?.Media;
            if (selection.IsSearch)
            {
                var approved = DownloadPreparation.PreparePlaylist(selection, playlistPreview.SelectedPreset,
                    playlistPreview.SelectedContainer, requestedRange, currentSubtitles, currentSponsorBlock,
                    preparedPreset, currentSubtitleLevel, currentMedia, explicitEnhancements);
                if (approved.Count == 0 || !await ConfirmHistoryDuplicatesAsync(approved.Select(job => job.SourceUrl), text["Batch.Add"], StillCurrent) ||
                    !StillCurrent())
                    return;
                lastPlaylistResult = services.Queue.AddRangeSkippingDuplicates(approved);
                // This preview represents one approval. New results require a new search.
                if (StillCurrent()) ClearAnalyzedPreview();
                return;
            }
            var scope = stagedInputs?.SecondPolicy ?? effective?.Workflow?.Selection;
            var secondStop = stagedInputs?.SecondStopReason;
            var candidates = secondStop is not null ? [] : DownloadPreparation.PreparePlaylist(selection,
                playlistPreview.SelectedPreset, playlistPreview.SelectedContainer,
                requestedRange, currentSubtitles, currentSponsorBlock, preparedPreset, currentSubtitleLevel,
                currentMedia, explicitEnhancements, stagedInputs?.SecondPolicy);
            var group = stagedInputs is not null || scope?.BreakPerInput is not null;
            if (group)
            {
                var input = new ApprovedPlaylistInput(selection.Playlist, effective?.Output, candidates,
                    secondStop is null && scope is not null && selection.Preview(scope).StoppedByFilter);
                var jobs = await ReviewPlaylistInputGroupAsync(input, scope!, StillCurrent);
                if (jobs is null || !StillCurrent()) return;
                candidates = jobs;
            }
            else
            {
                if (!await ConfirmHistoryDuplicatesAsync(candidates.Select(item => item.SourceUrl), text["Batch.Add"], StillCurrent) ||
                    !StillCurrent()) return;
                if (!await ConfirmCheckedPositionsAsync(selection, candidates.Count) || !StillCurrent()) return;
                if (!await ConfirmPlaylistMetadataAsync(selection.Playlist, candidates, effective?.Output, StillCurrent) ||
                    !StillCurrent()) return;
            }
            // From here the queue owns this transaction. Its synchronous Changed event may open another source.
            var result = lastPlaylistResult = services.Queue.AddRangeSkippingDuplicates(candidates);
            if (group) stagedInputs = null;
            if (!StillCurrent()) return;
            var unavailable = selection.Playlist.EntryCount - selection.AvailableCount;
            playlistPreview.SetFeedback(text.Get("Playlist.AddSummary", result.Added, result.DuplicatesSkipped, unavailable));
            if (!group && result.Added > 0)
                selectedItemId = services.Queue.Snapshot().LastOrDefault()?.Id;
        }
        catch (OperationCanceledException) when (disposed || lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            services.Logger.Error("Adding selected playlist entries failed.", ex);
            if (!StillCurrent()) return;
            playlistPreview.SetFeedback(ex.Message == "Comments.SingleVideo" ||
                ex.Message.StartsWith("Playlist.Metadata", StringComparison.Ordinal) ? text[ex.Message] :
                ex is ArgumentException ? text["Range.Error.Duration"] : text["Error.Generic"]);
        }
        finally
        {
            playlistAdmissionPending = false;
            if (!disposed)
            {
                if (!StillCurrent()) ShowPreviousPlaylistResult();
                UpdateLayout();
            }
        }
    }

    private async Task<IReadOnlyList<DownloadQueueItem>?> ReviewPlaylistInputGroupAsync(
        ApprovedPlaylistInput input, YtDlpSelectionIntent scope, Func<bool> stillCurrent)
    {
        if (FindForm() is not { } owner) return null;
        if (stagedInputs is null)
        {
            var mode = text[scope.BreakPerInput == true ? "Selection.StopThisInput" : "Selection.StopGroup"];
            using var stage = AppMessageBox.Confirmation(text["Selection.BreakPerInput"], mode + Environment.NewLine +
                text["Selection.GroupScope"], text["Selection.StageInput"], text["Common.Cancel"], "GroupStage");
            stage.Size = new(Math.Max(620, stage.Size.Width), AppTypography.TextHeight(300));
            if (await playlistPreview.ShowPlaylistDialog(stage, owner) == DialogResult.Yes && stillCurrent())
            {
                stagedInputs = new(input, scope);
                playlistPreview.SetFeedback(text["Selection.InputStaged"]);
            }
            return null;
        }

        var group = stagedInputs;
        if (StringComparer.Ordinal.Equals(group.First.Playlist.SourceUrl, input.Playlist.SourceUrl))
        {
            using var discard = AppMessageBox.Confirmation(text["Selection.BreakPerInput"], text["Selection.InputStaged"],
                text["Selection.DiscardGroup"], text["Common.Cancel"], "GroupDiscard");
            if (await playlistPreview.ShowPlaylistDialog(discard, owner) == DialogResult.Yes && stillCurrent()) stagedInputs = null;
            return null;
        }
        var body = text.Get("Selection.GroupPreview", group.First.Playlist.Title, group.First.Jobs.Count,
            input.Playlist.Title, input.Jobs.Count);
        if (group.SecondStopReason is { } reason) body += Environment.NewLine + text[reason];
        using var approve = AppMessageBox.Confirmation(text["Selection.BreakPerInput"], body + Environment.NewLine +
            text["Selection.GroupScope"], text["Batch.Add"], text["Selection.DiscardGroup"], "GroupApprove");
        approve.Size = new(Math.Max(660, approve.Size.Width), AppTypography.TextHeight(355));
        var answer = await playlistPreview.ShowPlaylistDialog(approve, owner);
        if (!stillCurrent()) return null;
        if (answer != DialogResult.Yes)
        {
            stagedInputs = null;
            return null;
        }
        var jobs = group.Bind(input);
        if (!await ConfirmHistoryDuplicatesAsync(jobs.Select(item => item.SourceUrl), text["Batch.Add"], stillCurrent) ||
            !stillCurrent()) return null;
        if (!await ConfirmPlaylistMetadataAsync(group.First.Playlist, group.First.Jobs, group.First.Output, stillCurrent) ||
            !stillCurrent() || !await ConfirmPlaylistMetadataAsync(input.Playlist, input.Jobs, input.Output, stillCurrent))
            return null;
        return jobs;
    }

    private async Task<bool> ConfirmPlaylistMetadataAsync(PlaylistMetadata playlist, IReadOnlyList<DownloadQueueItem> candidates,
        YtDlpOutputIntent? output, Func<bool> stillCurrent)
    {
        var plan = PlaylistMetadataPublication.Preview(playlist, candidates, output, services.Settings.Current);
        if (plan is null && (output?.PlaylistMetafiles != true || candidates.Count == 0)) return true;
        if (FindForm() is not { } owner) return false;
        var message = plan is null ? text["Details.None"] : plan.Destination + Environment.NewLine +
            string.Join(Environment.NewLine, plan.Suffixes.Select(suffix => plan.BaseName + "." + suffix)) +
            Environment.NewLine + text["Playlist.MetadataPublication"];
        using var confirm = AppMessageBox.Confirmation(text["OutputOptions.PlaylistMetafiles"], message,
            text["Batch.Add"], text["Common.Cancel"], "PlaylistMetadataConfirm");
        confirm.Size = new(Math.Max(620, confirm.Size.Width), AppTypography.TextHeight(320));
        if (await playlistPreview.ShowPlaylistDialog(confirm, owner) != DialogResult.Yes || !stillCurrent()) return false;
        if (plan is not null)
            await new PlaylistMetadataPublication(services.Paths, services.Queue.Storage).PrepareAsync(
                plan, playlist, candidates, services.Thumbnails, lifetimeCancellation.Token);
        return stillCurrent();
    }

    private async void DetailsClicked(object? sender, EventArgs e)
    {
        if (analyzedMetadata is not { } metadata || FindForm() is not { } owner)
            return;

        var videoId = string.IsNullOrWhiteSpace(metadata.Id) ? "<unknown>" : metadata.Id;
        services.Logger.Info($"Opening video details for id={videoId}.");
        try
        {
            using var form = new VideoDetailsForm(metadata, text, services.Thumbnails);
#if DEBUG
            using var automationRegistration = RegisterDetailsForAutomation?.Invoke(form);
#endif
            await form.ShowDialog(owner);
            services.Logger.Info($"Closed video details for id={videoId}.");
        }
        catch (Exception ex)
        {
            services.Logger.Error($"Opening video details failed for id={videoId}.", ex);
            feedback.Text = text["Details.OpenFailed"];
            feedback.Visible = true;
        }
    }

    private async void AdvancedClicked(object? sender, EventArgs e)
    {
        if (FindForm() is not { } owner) return;
        var reviewed = discovery;
        var videoAtOpen = analyzedMetadata;
        var analysisAtOpen = playlistAnalysis;
        try
        {
            using var form = new AdvancedDownloadOptionsForm(text, services.Settings.Current,
                previewState == PreviewState.Analyzed ? analyzedMetadata : null,
                currentSubtitles, currentSponsorBlock,
                previewState == PreviewState.PlaylistAnalyzed ? playlistPreview.SelectedContainer : SelectedContainer(), currentMedia,
                services.Archives, allowWorkingAudio: previewState == PreviewState.Analyzed,
                presetTools: reviewed is null && previewState == PreviewState.Analyzed ? services.Tools : null,
                sponsorServers: reviewed is null && previewState == PreviewState.Analyzed ? new SponsorServers(services.Paths) : null,
                initialServer: currentSponsorSelection, localRoute: previewState == PreviewState.Analyzed,
                reviewedDiscovery: reviewed is not null);
#if DEBUG
            using var automationRegistration = RegisterAdvancedForAutomation?.Invoke(form);
#endif
            if (await ShowAdvancedOptions(form, owner) != DialogResult.OK) return;
            if (disposed || analysisAtOpen != playlistAnalysis || !ReferenceEquals(videoAtOpen, analyzedMetadata) ||
                !ReferenceEquals(reviewed, discovery)) return;
            if (reviewed is not null)
            {
                if (!Current(reviewed) || form.Media?.Workflow?.Network != reviewed.Network)
                {
                    InvalidateReview();
                    return;
                }
                jobReviewed = true;
            }
            currentSubtitles = form.Subtitles;
            currentSubtitleLevel = YtDlpConfigurationLevel.Job;
            currentSponsorBlock = form.SponsorBlock;
            currentSponsorSelection = form.LocalSponsor;
            var combined = LocalRouteApproval.NeedsCombinedProbe(analyzedMetadata, currentMedia);
            currentMedia = form.Media;
            explicitEnhancements = true;
            if (reviewed is not null) UpdateQualityAction();
            if (previewState == PreviewState.Analyzed && analyzedMetadata is { } video &&
                combined != LocalRouteApproval.NeedsCombinedProbe(video, currentMedia))
                PopulateAvailableQualities(video);
            if (previewState == PreviewState.PlaylistAnalyzed) await ApplyPlaylistScopeAsync();
            if (disposed || analysisAtOpen != playlistAnalysis) return;
            if (currentSponsorSelection is { } choice)
                feedback.Text = choice.Processor == SponsorProcessor.NativeKeyframes ? text["SponsorBlock.RemoveExperimentalWarning"] :
                    text[currentSponsorBlock.Mode == SponsorBlockMode.Mark ? "SponsorCut.Mark" : "SponsorCut.Exact"] + " · MP4 · " + choice.Server.Origin;
            else if (currentSponsorBlock.Mode == SponsorBlockMode.Remove)
                feedback.Text = text["SponsorBlock.RemoveExperimentalWarning"];
        }
        catch (Exception ex)
        {
            services.Logger.Error("Opening advanced download options failed.", ex);
            if (disposed || analysisAtOpen != playlistAnalysis) return;
            if (previewState == PreviewState.PlaylistAnalyzed)
                playlistPreview.SetFeedback(text["Error.Generic"]);
            else feedback.Text = text["Error.Generic"];
        }
    }

    private async Task ApplyPlaylistScopeAsync()
    {
        var target = playlistPreview.Selection;
        if (target is { IsSearch: false })
        {
            await playlistPreview.ApplyArchiveAsync(services.Archives,
                (explicitEnhancements ? currentMedia : preparedPreset?.Media ?? currentMedia)?.Workflow?.Archive, lifetimeCancellation.Token);
            if (disposed || !ReferenceEquals(playlistPreview.Selection, target)) return;
        }
        await playlistPreview.ApplyScopeAsync(currentMedia?.Workflow?.Selection,
            services.Queue.Snapshot().Where(item => item.Status is DownloadStatus.Queued or DownloadStatus.Waiting or
                DownloadStatus.DownloadingAudio or DownloadStatus.DownloadingVideo).Select(item => item.SourceUrl),
            services.History.Snapshot().Select(item => item.SourceUrl));
        if (target is not { IsSearch: true }) return;
        var archive = currentMedia?.Workflow?.Archive?.Name ?? preparedPreset?.Media?.Workflow?.Archive?.Name ?? "default";
        try
        {
            var matches = await services.Archives.FindYoutubeIdsAsync(archive, target.Playlist.Entries.Select(row => row.Id), lifetimeCancellation.Token);
            if (!disposed && ReferenceEquals(playlistPreview.Selection, target)) playlistPreview.SetArchiveMatches(matches);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { if (!disposed && ReferenceEquals(playlistPreview.Selection, target)) playlistPreview.SetFeedback(text["Archive.InvalidStore"]); }
    }

    private async Task<bool> ConfirmCheckedPositionsAsync(PlaylistSelection selection, int accepted)
    {
        if (!selection.RequiresChecks && !selection.SelectedOrdinals.Any(i => selection.CheckAt(i).State != PlaylistCheckState.Unchecked))
            return true;
        if (accepted == 0 || FindForm() is not { } owner) return false;
        var omitted = selection.SelectedOrdinals.Where(i => !selection.CanAdmit(i)).ToArray();
        var details = omitted.Take(12).Select(i =>
            selection.Playlist.Entries[i].PlaylistIndex + ". " + text["Discovery.Check." + selection.CheckAt(i).State]);
        var message = text.Get("Discovery.CheckSummary", accepted, selection.SelectedCount - accepted) + Environment.NewLine +
            string.Join(Environment.NewLine, details);
        using var form = AppMessageBox.Confirmation(text["Playlist.AddSelected"], message, text["Batch.Add"], text["Common.Cancel"], "PlaylistCheckedReview");
        form.Size = new(Math.Max(620, form.Size.Width), AppTypography.TextHeight(325));
        return await playlistPreview.ShowPlaylistDialog(form, owner) == DialogResult.Yes && !disposed &&
            ReferenceEquals(playlistPreview.Selection, selection);
    }

    private bool CanQueueWithEnhancements(MediaTimeRange range, out string error)
    {
        error = string.Empty;
        var selectedContainer = previewState == PreviewState.PlaylistAnalyzed
            ? playlistPreview.SelectedContainer : SelectedContainer();
        var issue = DownloadOptionCompatibilityValidator.Check(range, currentSubtitles,
            currentSponsorSelection is null or { Processor: SponsorProcessor.NativeKeyframes } ? currentSponsorBlock : new(), selectedContainer);
        if (issue != DownloadOptionIssue.None)
            error = text[DownloadOptionCompatibilityValidator.MessageKey(issue)];
        return error.Length == 0;
    }

    private void QueueChanged(object? sender, QueueChangedEventArgs e)
    {
        Application.RunOnUIThread(() =>
        {
            if (disposed) return;
            pauseButton.Text = services.Queue.IsPaused ? text["Queue.Resume"] : text["Queue.Pause"];
            if (dashboard) DashboardVisual.Icon(pauseButton, services.Queue.IsPaused ? AppIconKind.Play : AppIconKind.Pause);
            UpdateAdmissionCountdown();
            if (e.Kind is QueueChangeKind.Collection or QueueChangeKind.Order)
            {
                queueStructureDirty = true;
                if (e.Kind == QueueChangeKind.Collection) pendingQueueReveal = e.ItemId;
            }
            else if (e.ItemId is { } id && cards.TryGetValue(id, out var card) && services.Queue.Find(id) is { } item)
                card.UpdateItem(item, selectedItemId == id);
            // Refreshed when opened, not recreated on every byte tick.
            if (!dashboard) return;
            if (e.Kind == QueueChangeKind.Collection) queueTitle.Text = text.Get("Dashboard.QueueTitle", services.Queue.Count);
            if (e.Kind is QueueChangeKind.Collection or QueueChangeKind.Order || e.ItemId is not null && e.ItemId == selectedItemId)
                RefreshDashboardSelection();
        });
    }

    private void ToolStatusChanged(object? sender, EventArgs e)
        => Application.RunOnUIThread(() => { CheckReview(); UpdateEngineStatus(); });

    private void SettingsChanged(object? sender, EventArgs e)
        => Application.RunOnUIThread(() =>
        {
            CheckReview();
            UpdateQueuePositionBadges(services.Queue.Snapshot());
            UpdateAdmissionCountdown();
        });

    private void UpdateAdmissionCountdown()
    {
        var storage = services.Queue.Storage.State;
        var changed = storageWarning.Visible != storage.IsBlocked || storage.IsBlocked &&
            storageWarning.Height != AppTypography.TextHeight(storage.PersistenceDegraded ? 136 : 108);
        storageWarning.Visible = storage.IsBlocked;
        storageWarning.Text = storage.IsBlocked ? text[storage.MessageKey] +
            (storage.PersistenceDegraded && storage.Kind != StorageFailureKind.None ? "\n" + text["Storage.PersistenceDegraded"] : "") +
            (storage.Directory is { Length: > 0 } directory ? "\n" + directory : "") : "";
        if (changed) UpdateLayout();
        var remaining = services.Processor.RemainingAdmissionDelay;
        var seconds = remaining is { } delay ? (int)Math.Ceiling(delay.TotalSeconds) : 0;
        var countdownChanged = admissionCountdown.Visible != (seconds > 0);
        admissionCountdown.Visible = seconds > 0;
        if (seconds > 0) admissionCountdown.Text = text.Get("Queue.NextDownloadIn", seconds);
        if (dashboard && countdownChanged) UpdateLayout();
    }

    private void UpdateEngineStatus()
    {
        var engine = services.Tools.EngineStatus;
        toolStatus.Text = engine switch
        {
            DownloadEngineStatus.Ready => text["Header.EngineReady"],
            DownloadEngineStatus.Degraded => text["Header.EngineDegraded"],
            DownloadEngineStatus.Failed => text["Header.EngineFailed"],
            _ => text["Header.EnginePreparing"]
        };
        AppUi.BindBackground(toolStatusDot, engine switch
        {
            DownloadEngineStatus.Ready => AppThemeTokens.Success,
            DownloadEngineStatus.Degraded => AppThemeTokens.Warning,
            DownloadEngineStatus.Failed => AppThemeTokens.Error,
            _ => AppThemeTokens.Info
        });
    }

    private void BuildQueueCards(Guid? scrollToItemId = null, bool rebuildPresentation = false)
    {
        var logger = services.Logger;
        var measured = logger.IsEnabled(DiagnosticLevel.Debug);
        var started = measured ? Stopwatch.GetTimestamp() : 0;
        try
        {
            if (dashboard) BuildGroupedQueueCards(scrollToItemId, rebuildPresentation);
            else BuildClassicQueueCards(scrollToItemId, rebuildPresentation);
        }
        catch (Exception error)
        {
            logger.Event(new(DiagnosticModule.Queue, DiagnosticStage.Controls, DiagnosticOutcome.Failed,
                DiagnosticLevel.Error, Exception: error));
            throw;
        }
        if (measured) logger.Event(new(DiagnosticModule.Queue, DiagnosticStage.Controls, DiagnosticOutcome.Completed,
            DiagnosticLevel.Debug, DurationMs: (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            Counts: new(Items: cards.Count, Total: services.Queue.Count, Context: dashboard ? 1 : 0)));
    }

    private void BuildClassicQueueCards(Guid? scrollToItemId, bool rebuildPresentation)
    {
        foreach (var group in groupCards.Values) { queueHost.Controls.Remove(group); group.Dispose(); }
        groupCards.Clear();
        UiCrashDiagnostics.VerifyUiThread("downloads.queue-rebuild");
        UiCrashDiagnostics.Record("queue.rebuild.begin", "queueHost", queueHost.Controls.Count);
        var previousIds = cards.Keys.ToHashSet();
        var items = services.Queue.Snapshot();
        var pageSize = QueueCardPage.Size;
        var currentPage = queuePage;
        if (scrollToItemId is { } reveal)
        {
            var index = Array.FindIndex(items.ToArray(), item => item.Id == reveal);
            if (index >= 0) currentPage = index / pageSize;
        }
        currentPage = Math.Clamp(currentPage, 0, Math.Max(0, (items.Count - 1) / pageSize));
        queuePage = currentPage;
        var visibleItems = items.Skip(currentPage * pageSize).Take(pageSize).ToArray();
        var visibleIds = visibleItems.Select(item => item.Id).ToHashSet();
        if (selectedItemId is { } selected && items.All(item => item.Id != selected))
            selectedItemId = null;
        queueHost.SuspendLayout();
        try
        {
            foreach (var cachedId in cards.Keys.Where(cachedId => rebuildPresentation || !visibleIds.Contains(cachedId)).ToArray())
            {
                var old = cards[cachedId]; queueHost.Controls.Remove(old); old.Dispose(); cards.Remove(cachedId);
            }
            foreach (var item in visibleItems)
            {
                if (!cards.TryGetValue(item.Id, out var card))
                {
                    card = new QueueItemCard(services.Thumbnails, text);
                    card.SetDashboard(false);
                    card.KeyDown += DashboardKeys;
                    card.ActionRequested += CardActionRequested;
                    cards[item.Id] = card;
                    queueHost.Controls.Add(card);
                }
                card.BringToFront();
                card.UpdateItem(item, selectedItemId == item.Id);
                if (queueBuilt && items.Count <= 40 && !previousIds.Contains(item.Id))
                {
                    card.Opacity = 0f;
                    card.TranslationY = 8f;
                    _ = Task.WhenAll(
                        card.FadeToAsync(1f, 190, Easings.CubicOut),
                        card.TranslateToAsync(0f, 0f, 190, Easings.CubicOut));
                }
            }
        }
        finally { queueHost.ResumeLayout(false); }
        UpdateQueuePositionBadges(items);
        queueBuilt = true;
        queueEmpty.Visible = items.Count == 0;
        queueHost.Visible = items.Count != 0;
        if (queueEmpty.Visible)
            queueEmpty.BringToFront();
        else
            queueHost.BringToFront();
        ResizeCards();
        queueHost.PerformLayout();
        if (scrollToItemId is { } id && !previousIds.Contains(id) && cards.ContainsKey(id))
            ScrollQueueCardIntoView(id);
        BuildQueueMenu();
        UpdateQueueSummary();
        UiCrashDiagnostics.Record("queue.rebuild.end", "queueHost", queueHost.Controls.Count);
    }

    private void UpdateQueuePositionBadges(IReadOnlyList<DownloadQueueItem> items)
    {
        var positions = QueuePositionPresenter.Build(items, services.Settings.Current.ShowQueuePositionNumbers);
        foreach (var (id, card) in cards)
            card.SetQueuePosition(positions.GetValueOrDefault(id));
    }

    internal void RevealQueueItem(Guid itemId)
    {
        if (services.Queue.Find(itemId) is null) return;
        if (!cards.ContainsKey(itemId)) BuildQueueCards(itemId);
        selectedItemId = itemId;
        RefreshSelection();
        ScrollQueueCardIntoView(itemId);
    }

    private void ScrollQueueCardIntoView(Guid itemId)
    {
        if (!cards.TryGetValue(itemId, out var card))
            return;

        var scroll = queueHost.VerticalScrollProperties;
        var targetValue = QueueScrollPlanner.CalculateVerticalValue(
            queueHost.DisplayRectangle,
            card.Bounds,
            scroll.Value,
            scroll.Minimum,
            scroll.Maximum);
        if (targetValue != scroll.Value)
            scroll.Value = targetValue;
    }

    private bool resizingQueueCards;
    private void ResizeCards()
    {
        if (resizingQueueCards) return;
        resizingQueueCards = true;
        queueHost.SuspendLayout();
        try
        {
        // DisplayRectangle reflects the space left after FlowLayoutPanel padding and any
        // visible vertical scrollbar. Size cards to that viewport so vertical overflow does
        // not create a secondary horizontal scrollbar.
        var width = Math.Max(dashboard ? 320 : 520, queueHost.DisplayRectangle.Width - 4);
        foreach (var card in cards.Values)
            card.Width = width;
        foreach (var card in groupCards.Values) card.Width = width;
        }
        finally { queueHost.ResumeLayout(true); resizingQueueCards = false; }
    }

    private void BuildQueueMenu()
    {
        var items = services.Queue.Snapshot();
        var selectedIndex = selectedItemId is { } id ? Array.FindIndex(items.ToArray(), item => item.Id == id) : -1;
        var selected = selectedIndex >= 0 ? items[selectedIndex] : null;
        var movable = selected?.Status is DownloadStatus.Queued or DownloadStatus.Waiting;
        var removable = selected is not null && selected.Status is not (
            DownloadStatus.Waiting or DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or
            DownloadStatus.Merging or DownloadStatus.Finalizing);
        var cancellable = selected?.Status is DownloadStatus.Waiting or DownloadStatus.DownloadingVideo or
            DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing;
        var retryable = selected?.Status is DownloadStatus.Failed or DownloadStatus.Cancelled or
            DownloadStatus.Partial or DownloadStatus.Interrupted;
        queueMenu.Items.Clear();
        AddQueueMenu(text["Queue.Batch.Title"], () => _ = ShowQueueBatchAsync(), items.Count > 0);
        AddQueueMenu(text["Preset.Title"], () => _ = ShowNamedPresetsAsync());
        AddQueueMenu(text["Queue.Schedule.Title"], () =>
        {
            if (selected is not null) _ = ShowVodScheduleAsync(selected.Id);
        }, selected is { Status: DownloadStatus.Queued, LiveSession: null } && !services.Queue.IsReadOnly);
        if (dashboard)
            AddQueueMenu((AppearancePresentation.Current.ModernDashboardShell.GroupPlaylists ? "✓ " : "") + text["PlaylistGroup.Preference"], () => _ = TogglePlaylistGroupingAsync());
        AddQueueMenu(text["Queue.ClearPending"], () => services.Queue.RemoveAllPending(),
            items.Any(item => item.Status is DownloadStatus.Queued or DownloadStatus.Waiting));
        queueMenu.Items.Add(new MenuSeparatorItem());
        AddQueueMenu(text["Queue.MoveFirst"], () => MoveSelectedTo(0), movable && selectedIndex > 0);
        AddQueueMenu(text["Queue.MoveUp"], () => MoveSelectedBy(-1), movable && selectedIndex > 0);
        AddQueueMenu(text["Queue.MoveDown"], () => MoveSelectedBy(1), movable && selectedIndex < items.Count - 1);
        AddQueueMenu(text["Queue.MoveLast"], () => MoveSelectedTo(int.MaxValue), movable && selectedIndex < items.Count - 1);
        queueMenu.Items.Add(new MenuSeparatorItem());
        AddQueueMenu(text["Queue.RetrySelected"], RetrySelected, retryable);
        if (selected?.FailureMessageKey?.StartsWith("YtDlp.Job.", StringComparison.Ordinal) == true)
            AddQueueMenu(text["YtDlp.Job.Reconfigure"], () => _ = AcceptDesktopUrlAsync(selected.SourceUrl));
        AddQueueMenu(text["Queue.RemoveSelected"], RemoveSelected, removable);
        AddQueueMenu(text["Queue.CancelSelected"], CancelSelected, cancellable);
    }

    private void AddQueueMenu(string label, Action action, bool enabled = true)
    {
        var item = queueMenu.Items.Add(label, null, (_, _) => action());
        item.Enabled = enabled;
    }

    private async Task ShowQueueBatchAsync()
    {
        if (FindForm() is not { } owner) return;
        using var form = new QueueBatchForm(services);
        await form.ShowDialog(owner);
    }

    private async Task ShowVodScheduleAsync(Guid id)
    {
        if (FindForm() is not { } owner ||
            services.Queue.Find(id) is not { Status: DownloadStatus.Queued, LiveSession: null } item) return;
        using var form = new VodScheduleForm(services, item);
        await form.ShowDialog(owner);
    }

    private void CapturePresetBaseline()
    {
        var playlist = previewState == PreviewState.PlaylistAnalyzed;
        presetBaselineQuality = playlist ? playlistPreview.SelectedPreset.Id :
            (quality.SelectedItem as LocalizedOption<QualityPreset>)?.Value.Id;
        presetBaselineContainer = playlist ? playlistPreview.SelectedContainer : SelectedContainer();
    }

    private async Task ShowNamedPresetsAsync()
    {
        if (routeLocked) return;
        if (FindForm() is not { } owner) return;
        var playlist = previewState == PreviewState.PlaylistAnalyzed;
        var expectedAnalysis = analyzeCancellation;
        var metadata = analyzedMetadata;
        var playlistSelection = playlistPreview.Selection;
        using var form = new NamedDownloadPresetsForm(services, playlist || previewState == PreviewState.Analyzed);
        await form.ShowDialog(owner);
        if (disposed || form.SelectedPreset is not { } selected || !PreviewIsCurrent()) return;

        void SetFeedback(string message)
        {
            if (playlist) playlistPreview.SetFeedback(message);
            else feedback.Text = message;
        }
        bool PreviewIsCurrent() => ReferenceEquals(expectedAnalysis, analyzeCancellation) &&
            (playlist ? previewState == PreviewState.PlaylistAnalyzed && ReferenceEquals(playlistSelection, playlistPreview.Selection)
                : previewState == PreviewState.Analyzed && ReferenceEquals(metadata, analyzedMetadata));

        try
        {
            MediaTimeRange range;
            string? rangeError;
            var usableRange = playlist
                ? playlistPreview.TryGetRange(out range, out rangeError)
                : rangeEditor.TryGetRange(metadata?.DurationSeconds, false, out range, out rangeError);
            if (!usableRange) { SetFeedback(text[rangeError!]); return; }
            var currentQuality = playlist ? playlistPreview.SelectedPreset.Id :
                (quality.SelectedItem as LocalizedOption<QualityPreset>)?.Value.Id;
            var currentContainer = playlist ? playlistPreview.SelectedContainer : SelectedContainer();
            var explicitQuality = currentQuality != presetBaselineQuality ? currentQuality : null;
            var explicitContainer = currentContainer != presetBaselineContainer ? currentContainer : (PreferredVideoContainer?)null;
            var preset = DownloadPresetLibrary.Resolve(services.Settings.Current, selected, range,
                explicitQuality, explicitContainer, explicitEnhancements ? currentSubtitles : null,
                explicitEnhancements ? currentSponsorBlock : null, explicitMedia: currentMedia, hasExplicitMedia: explicitEnhancements);
            if (metadata is not null)
            {
                var available = FormatSelector.GetAvailablePresets(metadata, preset.Container, allowDirectOriginal: true);
                if (available is [var only] && only == QualityPreset.Original && preset.Quality.Id is not ("best" or "original"))
                {
                    SetFeedback(text["MediaOptions.OriginalConstraints"]);
                    return;
                }
                var effectiveQuality = available.FirstOrDefault(value => value.Id == preset.Quality.Id) ?? available.FirstOrDefault();
                if (effectiveQuality is null) { SetFeedback(text["Preset.Invalid"]); return; }
                preset = preset with { Quality = effectiveQuality };
            }
            var taskOverrides = new List<string>(4);
            if (explicitQuality is not null) taskOverrides.Add(text["Downloads.Quality"]);
            if (explicitContainer is not null) taskOverrides.Add(text["Downloads.Container"]);
            if (explicitEnhancements)
            {
                taskOverrides.Add(text["Settings.Subtitles"]);
                taskOverrides.Add(text["Settings.SponsorBlock"]);
            }
            if (!await NamedDownloadPresetsForm.ConfirmAsync(services, owner, preset, taskOverrides) || disposed || !PreviewIsCurrent()) return;
            preparedPreset = preset;
            currentSubtitles = preset.Subtitles;
            currentSubtitleLevel = preset.SubtitleLevel;
            currentSponsorBlock = preset.SponsorBlock;
            if (!explicitEnhancements) currentMedia = preset.Media;
            if (playlist)
            {
                playlistPreview.SetOptions(preset.Quality.Id, preset.Container);
                await ApplyPlaylistScopeAsync();
                if (disposed || !PreviewIsCurrent()) return;
            }
            else if (metadata is not null)
            {
                SelectContainer(preset.Container);
                PopulateAvailableQualities(metadata, preset.Quality.Id);
            }
            if (explicitQuality is null) presetBaselineQuality = preset.Quality.Id;
            if (explicitContainer is null) presetBaselineContainer = preset.Container;
            SetFeedback(text.Get("Preset.Applied", preset.Name, preset.Directory));
        }
        catch (DownloadOptionException error)
        {
            SetFeedback(text[DownloadOptionCompatibilityValidator.MessageKey(error.Issue)]);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            SetFeedback(text["Preset.Invalid"]);
            services.Logger.Error("Could not prepare a named download preset.", error);
        }
    }

    private async void CardActionRequested(object? sender, QueueItemActionEventArgs e)
    {
        selectedItemId = e.ItemId;
        switch (e.Action)
        {
            case QueueItemAction.Select: RefreshSelection(); break;
            case QueueItemAction.Remove: services.Queue.Remove(e.ItemId); break;
            case QueueItemAction.MoveUp: MoveSelectedBy(-1); break;
            case QueueItemAction.MoveDown: MoveSelectedBy(1); break;
            case QueueItemAction.MoveFirst: MoveSelectedTo(0); break;
            case QueueItemAction.MoveLast: MoveSelectedTo(int.MaxValue); break;
            case QueueItemAction.Retry: services.Queue.Retry(e.ItemId); break;
            case QueueItemAction.RetryCommentExport: await RetryCommentExportAsync(e.ItemId); break;
            case QueueItemAction.Details: await ShowQueueDetailsAsync(e.ItemId); break;
            case QueueItemAction.JoinCompleted: await OpenCompletedJoinAsync(e.ItemId); break;
            case QueueItemAction.Cancel:
                if (!services.Queue.CancelWaitingPlaylistJoin(e.ItemId)) services.Processor.CancelActive(e.ItemId);
                break;

            case QueueItemAction.OpenFile: ShellService.OpenFile(services.Queue.Find(e.ItemId)?.FinalFile); break;
            case QueueItemAction.OpenFolder: ShellService.OpenFolderForFile(services.Queue.Find(e.ItemId)?.FinalFile); break;
        }
        BuildQueueMenu();
    }

    internal async Task RetryCommentExportAsync(Guid id)
    {
        if (services.Queue.Find(id) is not { } item) return;
        try
        {
            var results = await services.VODExecutor.RetryCommentExportAsync(item, lifetimeCancellation.Token, services.Queue);
            var stillMissing = results.Any(artifact => artifact.Kind == DownloadArtifactKind.Metadata &&
                artifact.State == DownloadArtifactState.OptionalMissing);
            if (!disposed) feedback.Text = text[stillMissing ? "Comments.ExportFailed" : "Comments.Exported"];
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (!disposed) feedback.Text = text[error.Message is "OutputOptions.OutputCollision" or "Refresh.Pending" ? error.Message : "Comments.ExportFailed"];
        }
    }

    internal static string CompletedMediaDetails(DownloadQueueItem item, LocalizationService text)
    {
        if (item.Status != DownloadStatus.Completed || item.FinalFile is not { Length: > 0 } path) return "";
        var primary = item.Artifacts?.FirstOrDefault(a => a.Kind == DownloadArtifactKind.PrimaryMedia &&
            a.State == DownloadArtifactState.Published && string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
        if (primary?.MediaProbe is not { } probe) return path;
        var values = new[] { text["MediaOptions.Verified"], probe.Container, probe.VideoCodec, probe.AudioCodec };
        return string.Join(" · ", values.Where(value => !string.IsNullOrWhiteSpace(value))) + Environment.NewLine + path;
    }

    private async Task ShowQueueDetailsAsync(Guid itemId)
    {
        var item = services.Queue.Find(itemId);
        var owner = FindForm();
        if (item is null || owner is null)
            return;
        if (item.PlaylistJoin is not null)
        {
            await ShowSavedJoinAsync(item, owner);
            return;
        }

        if (item is { Status: DownloadStatus.Failed, LiveSession: null })
        {
            using var diagnostics = new DiagnosticsCenterForm(services, QueueFailureContext.From(item));
            await diagnostics.ShowDialog(owner);
            return;
        }

        if (DownloadArtifactPublisher.JsonRefresh.Offered(item))
        {
            using var refresh = new JsonRefreshForm(services, item);
            await ShowJsonDetails(refresh, owner);
            return;
        }
        var status = text[$"Status.{item.Status}"];
        var localizedDetail = item.StatusMessageKey is { Length: > 0 } key ? text[key] : item.StatusMessage;
        var failure = item.FailureMessageKey is { Length: > 0 } failureKey
            ? text[failureKey] : item.ErrorMessage;
        var detail = failure is { Length: > 0 }
            ? $"{localizedDetail}\n\n{failure}\n\n{text["Error.Suggestion"]}" : localizedDetail;
        if (item.FailureTechnicalSummary is { Length: > 0 } technical)
            detail += $"\n\n{text["Error.Details"]}\n{technical}";
        var title = text.Get("Queue.DetailsTitle", item.Title);
        if (CompletedMediaDetails(item, text) is { Length: > 0 } mediaDetails)
            detail += "\n\n" + mediaDetails;
        var message = text.Get("Queue.DetailsBody", status, detail);
        var record = item.Status == DownloadStatus.Completed ? services.History.Find(item.Id) : null;
        if (record is not null && MediaVerificationService.Eligible(record) &&
            string.Equals(item.FinalFile, record.FinalPath, StringComparison.OrdinalIgnoreCase))
        {
            using var details = AppMessageBox.Confirmation(title, message, text["MediaVerification.Verify"], text["Common.Close"], "QueueMediaVerify");
            if (await details.ShowDialog(owner) == DialogResult.Yes && !disposed)
            {
                using var verify = new MediaVerificationForm(services, record);
                await verify.ShowDialog(owner);
            }
            return;
        }
        using var dialog = new MessageBoxForm(
            title, message);
        await dialog.ShowDialog(owner);
    }

    private void RefreshSelection()
    {
        RefreshPlaylistGroups();
        RefreshDashboardSelection();
        foreach (var pair in cards)
        {
            if (services.Queue.Find(pair.Key) is { } item)
                pair.Value.UpdateItem(item, selectedItemId == pair.Key);
        }
    }

    private void MoveSelectedBy(int offset)
    {
        if (selectedItemId is { } id)
            services.Queue.MoveBy(id, offset);
    }

    private void MoveSelectedTo(int target)
    {
        if (selectedItemId is not { } id)
            return;
        var items = services.Queue.Snapshot();
        services.Queue.Move(id, target == int.MaxValue ? items.Count - 1 : target);
    }

    private void RetrySelected()
    {
        if (selectedItemId is { } id)
            services.Queue.Retry(id);
    }

    private void RemoveSelected()
    {
        if (selectedItemId is { } id && services.Queue.Remove(id))
            selectedItemId = null;
    }

    private void CancelSelected()
    {
        if (selectedItemId is { } id)
            services.Processor.CancelActive(id);
    }

    private void ApplyLocalization()
    {
        if (previousPlaylistResult.Visible) ShowPreviousPlaylistResult();
        pageTitle.Text = text["Downloads.Title"];
        pageSubtitle.Text = text["Downloads.Subtitle"];
        bindingInputMode = true;
        var selectedInput = Math.Max(0, inputMode.SelectedIndex);
        inputMode.Items.Clear();
        inputMode.Items.Add(text["Discovery.Address"]);
        inputMode.Items.Add(text["Discovery.Search"]);
        inputMode.SelectedIndex = selectedInput;
        inputMode.AccessibleName = text["Discovery.InputMode"];
        bindingInputMode = false;
        UpdateInputText();
        supportedSourcesButton.Text = text["Sources.Link"];
        pasteButton.AccessibleName = text["Downloads.PasteTooltip"];
        pasteToolTip.SetToolTip(pasteButton, text["Downloads.PasteTooltip"]);
        pasteToolTip.SetToolTip(pasteIcon, text["Downloads.PasteTooltip"]);
        pasteToolTip.SetToolTip(clearPreviewButton, text["Downloads.ClearPreview"]);
        qualityLabel.Text = text["Downloads.Quality"];
        containerLabel.Text = text["Downloads.Container"];
        rangeHint.Text = text["Range.KeyframeWarning"];
        addButton.Text = text["Downloads.AddToQueue"];
        detailsButton.Text = text["Common.Details"];
        advancedButton.Text = text["Advanced.MoreOptions"];
        queueTitle.Text = text["Downloads.QueueTitle"];
        pauseButton.Text = services.Queue.IsPaused ? text["Queue.Resume"] : text["Queue.Pause"];
        queueEmptyTitle.Text = text["Downloads.QueueEmptyTitle"];
        queueEmptyBody.Text = text["Downloads.QueueEmptyBody"];
        UpdateEngineStatus();
        SetPreviewState(previewState);
        if (analyzedMetadata is not null) PopulateMetadata(analyzedMetadata);
        BuildQueueMenu();
        LocalizeDashboard();
        UpdateQueueSummary();
    }

    private void UpdateInputText()
    {
        urlLabel.Text = SearchMode ? text.Get("Discovery.ProviderLimit", LocalVodSearch.ResultLimit) : text["Downloads.UrlLabel"];
        urlInput.Placeholder = SearchMode ? text["Discovery.Phrase"] : text["Downloads.UrlPlaceholder"];
        analyzeButton.Text = text[SearchPending || discovery is not null && analyzeCancellation is not null
            ? "Common.Cancel" : SearchMode ? "Discovery.Search" : "Common.Analyze"];
        if (dashboardAdd is not null)
        {
            dashboardAdd.AccessibleName = text[SearchMode ? "Discovery.Search" : "Dashboard.QuickQueue"];
            if (!SearchMode) dashboardAdd.Enabled = true;
        }
        UpdateLayout();
    }

    private void UpdateQueueSummary()
    {
        if (disposed) return;
        var summary = services.Queue.ReadProgressSummary();
        var showSummary = !dashboard && summary.Total > 0;
        var showPaging = !dashboard && summary.Total > QueueCardPage.Size;
        var layoutChanged = queueSummary.Visible != showSummary || queuePageText.Visible != showPaging;
        queueSummary.Visible = queueProgress.Visible = showSummary;
        queuePageText.Visible = queuePrevious.Visible = queueNext.Visible = showPaging;
        queueProgress.Value = (int)summary.Percent;
        queueSummary.Text = text.Get("Queue.Overall", summary.Settled, summary.Total, summary.Completed, summary.Failed,
            (summary.KnownBytes / 1073741824d).ToString("N2", text.Culture), summary.UnknownSizes,
            summary.TransferRemaining is { } eta ? eta.ToString(@"d\.hh\:mm\:ss") : "—");
        var pages = Math.Max(1, (summary.Total + QueueCardPage.Size - 1) / QueueCardPage.Size);
        queuePrevious.Enabled = queuePage > 0; queueNext.Enabled = queuePage + 1 < pages;
        queuePageText.Text = text.Get("Sources.Page", queuePage + 1, pages, summary.Total);
        if (layoutChanged) UpdateLayout();
    }

    private string FormatViews(long? views)
        => views is null ? text["Common.NotAvailable"] : text.Get("Downloads.Views", views.Value.ToString("N0", text.Culture));

    private static string FormatDuration(double? seconds)
        => seconds is null ? "—" : TimeSpan.FromSeconds(seconds.Value).ToString(@"hh\:mm\:ss");

    private string FormatDate(string? value)
        => value is { Length: 8 } && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("d", text.Culture)
            : value ?? text["Common.NotAvailable"];

    private void ViewSizeChanged(object? sender, EventArgs e) => UpdateLayout();
    private void ViewVisibleChanged(object? sender, EventArgs e)
    {
        if (!disposed && dashboard && Visible) UpdateLayout();
    }
    private void QueueHostSizeChanged(object? sender, EventArgs e) => ResizeCards();
    private void LanguageChanged(object? sender, EventArgs e) => Application.RunOnUIThread(ApplyLocalization);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            disposed = true;
            lifetimeCancellation.Cancel();
            services.Queue.Changed -= QueueChanged;
            services.Settings.Changed -= SettingsChanged;
            services.Tools.Changed -= ToolStatusChanged;
            text.LanguageChanged -= LanguageChanged;
            playlistPreview.AddRequested -= PlaylistAddRequested;
            playlistPreview.JoinRequested -= PlaylistJoinRequested;
            playlistPreview.AdvancedOptionsRequested -= AdvancedClicked;
            SizeChanged -= ViewSizeChanged;
            VisibleChanged -= ViewVisibleChanged;
            queueHost.SizeChanged -= QueueHostSizeChanged;
            pasteToolTip.Dispose();
            admissionCountdownTimer.Dispose();
            groupMenu.Dispose();
            analyzeCancellation?.Cancel();
            lifetimeCancellation.Dispose();
        }
        base.Dispose(disposing);
    }
}
