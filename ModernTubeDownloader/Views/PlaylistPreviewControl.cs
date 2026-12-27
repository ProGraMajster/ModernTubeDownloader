using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using SkiaSharp;

namespace ModernTubeDownloader.Views;

internal sealed class PlaylistPreviewControl : UserControl
{
    private const int PageSize = 40;
    private readonly LocalizationService text;
    private readonly Label title;
    private readonly Label facts;
    private readonly Label selectedCount;
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Label qualityLabel;
    private readonly ComboBox quality;
    private readonly Label containerLabel;
    private readonly ComboBox container;
    private readonly MediaRangeEditor rangeEditor;
    private readonly Label rangeHint;
    private readonly Label feedback;
    private readonly AppScrollFlowLayoutPanel entries;
    private readonly Button previousPage;
    private readonly Button nextPage;
    private readonly Label pageText;
    private readonly Button addSelected;
    private readonly Button join = new DashboardButton { AccessibleAutomationId = "PlaylistJoin" };
    private readonly Button advancedOptions;
    private readonly Button checkSelected = new DashboardButton { AccessibleAutomationId = "PlaylistCheckSelected" };
    private readonly Button checkNext = new DashboardButton { AccessibleAutomationId = "PlaylistCheckNext" };
    private readonly Button cancelCheck = new DashboardButton { AccessibleAutomationId = "PlaylistCancelCheck" };
    private readonly Label checkStatus = AppUi.Muted();
    private readonly Func<PlaylistEntry, CancellationToken, Task<PlaylistFormatCheck>>? inspect;
    private CancellationTokenSource? checking;
    private long reviewGeneration;
    internal Func<Form, Form, Task<DialogResult>> ShowPlaylistDialog { get; set; } =
        (dialog, owner) => dialog.ShowDialog(owner);
    private HashSet<string> archived = [];
    private int archiveRevision;
    private bool archiveBusy;
    internal bool HasChecks => inspect is not null && selection is { IsSearch: false };
    private readonly List<PlaylistEntryRow> rows = [];
    private PlaylistSelection? selection;
    private YtDlpSelectionIntent? scope;
    private CancellationTokenSource? scopeLifetime;
    private bool scopeBusy;
    private HashSet<string> queuedSources = [], historySources = [];
    private int page;
    private readonly Dictionary<int, int> pageScroll = [];
    private bool binding;
    private bool dashboard;
    private readonly ThumbnailCacheService? thumbnails;
    private CancellationTokenSource? pageLifetime;
    private readonly Button closePreview;
    private readonly Button previewOptions = new DashboardButton { AccessibleAutomationId = "PlaylistSharedOptionsToggle", Visible = false };
    private readonly Button collapseEntries = new DashboardButton { AccessibleAutomationId = "PlaylistEntriesToggle", Visible = false };
    private bool optionsExpanded;
    private bool entriesCollapsed;
    public event EventHandler? DashboardLayoutChanged;
    public int DashboardHeight { get; private set; } = 370;


    public PlaylistPreviewControl(LocalizationService text, ThumbnailCacheService? thumbnails = null,
        Func<PlaylistEntry, CancellationToken, Task<PlaylistFormatCheck>>? inspect = null)
    {
        this.text = text;
        this.thumbnails = thumbnails;
        this.inspect = inspect;
        checkStatus.AccessibleAutomationId = "PlaylistCheckProgress";
        checkStatus.AutoEllipsis = true;
        foreach (var button in new[] { checkSelected, checkNext, cancelCheck }) AppUi.Secondary(button);
        checkSelected.Click += async (_, _) => await CheckAsync(selectedOnly: true);
        checkNext.Click += async (_, _) => await CheckAsync(selectedOnly: false);
        cancelCheck.Click += (_, _) => checking?.Cancel();
        AccessibleAutomationId = "PlaylistPreview";
        AppUi.Card(this);
        closePreview = new Button { Text = "×", AccessibleAutomationId = "PlaylistClosePreview", Visible = false };
        AppUi.Secondary(closePreview);
        closePreview.Text = "";
        DashboardVisual.Icon(closePreview, AppIconKind.Close, true);
        closePreview.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        title = AppUi.Heading(string.Empty, 17f);
        title.AccessibleAutomationId = "PlaylistTitle";
        facts = AppUi.Muted();
        selectedCount = AppUi.Muted();
        selectedCount.AccessibleAutomationId = "PlaylistSelectedCount";
        selectAll = new Button { AccessibleAutomationId = "PlaylistSelectAllButton" };
        clearSelection = new Button { AccessibleAutomationId = "PlaylistClearSelectionButton" };
        AppUi.Secondary(selectAll);
        AppUi.Secondary(clearSelection);
        selectAll.Click += (_, _) => { selection?.SelectAll(); RefreshSelection(); };
        clearSelection.Click += (_, _) => { selection?.Clear(); RefreshSelection(); };

        qualityLabel = AppUi.Muted();
        quality = new ComboBox { AccessibleAutomationId = "PlaylistQualitySelector" };
        AppUi.Input(quality);
        foreach (var preset in QualityPreset.All)
            quality.Items.Add(new LocalizedOption<QualityPreset>(preset, text[$"Quality.{preset.Id}"]));
        quality.SelectedIndex = 0;
        containerLabel = AppUi.Muted();
        container = new ComboBox { AccessibleAutomationId = "PlaylistContainerSelector" };
        AppUi.Input(container);
        foreach (var value in Enum.GetValues<PreferredVideoContainer>())
            container.Items.Add(new LocalizedOption<PreferredVideoContainer>(value, text[$"Container.{value}"]));
        container.SelectedIndex = 0;
        rangeEditor = new MediaRangeEditor(text, "Playlist");
        rangeEditor.ModeChanged += (_, _) => LayoutControls();
        rangeHint = AppUi.Muted();
        rangeHint.AccessibleAutomationId = "PlaylistRangeKeyframeHint";
        feedback = AppUi.Muted();
        feedback.AccessibleAutomationId = "PlaylistAddResult";

        entries = new AppScrollFlowLayoutPanel
        {
            AccessibleAutomationId = "PlaylistEntriesList",
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(2)
        };
        AppUi.BindBackground(entries, AppThemeTokens.SurfaceSecondary);
        entries.SizeChanged += (_, _) => ResizeRows();

        previousPage = new Button { AccessibleAutomationId = "PlaylistPreviousPageButton" };
        nextPage = new Button { AccessibleAutomationId = "PlaylistNextPageButton" };
        AppUi.Secondary(previousPage);
        AppUi.Secondary(nextPage);
        previousPage.Click += (_, _) => ChangePage(page - 1);
        nextPage.Click += (_, _) => ChangePage(page + 1);
        pageText = AppUi.Muted();
        pageText.AccessibleAutomationId = "PlaylistPageCount";

        addSelected = new Button { AccessibleAutomationId = "PlaylistAddSelectedButton" };
        AppUi.Primary(addSelected);
        addSelected.Click += (_, _) => AddRequested?.Invoke(this, EventArgs.Empty);
        AppUi.Secondary(join);
        join.Click += (_, _) => JoinRequested?.Invoke(this, EventArgs.Empty);
        advancedOptions = new Button { AccessibleAutomationId = "PlaylistAdvancedOptionsButton" };
        AppUi.Secondary(advancedOptions);
        advancedOptions.Click += (_, _) => AdvancedOptionsRequested?.Invoke(this, EventArgs.Empty);
        Controls.AddRange([title, facts, selectedCount, selectAll, clearSelection, qualityLabel, quality,
            containerLabel, container, rangeEditor, rangeHint, feedback, entries,
            previousPage, nextPage, pageText, advancedOptions, addSelected, closePreview, checkSelected, checkNext, cancelCheck, checkStatus, join]);
        AppUi.Secondary(previewOptions); AppUi.Secondary(collapseEntries);
        previewOptions.Click += (_, _) => { optionsExpanded = !optionsExpanded; LayoutControls(); };
        collapseEntries.Click += (_, _) => { entriesCollapsed = !entriesCollapsed; LayoutControls(); };
        Controls.AddRange([previewOptions, collapseEntries]);
        quality.SelectedIndexChanged += (_, _) => RefreshSelectionCount();
        container.SelectedIndexChanged += (_, _) => RefreshSelectionCount();
        SizeChanged += (_, _) => LayoutControls();
        text.LanguageChanged += LanguageChanged;
        ApplyLocalization();
        LayoutControls();
    }

    public event EventHandler? CloseRequested;
    public void SetDashboard(bool value)
    {
        if (dashboard == value) return;
        dashboard = value;
        AppUi.BindForeground(selectedCount, value ? AppThemeTokens.Accent : AppThemeTokens.TextSecondary);
        selectedCount.AutoEllipsis = value;
        closePreview.Visible = value;
        previewOptions.Visible = collapseEntries.Visible = value;
        if (!value)
            foreach (var control in new Control[] { qualityLabel, quality, containerLabel, container, rangeEditor, entries, selectAll, clearSelection, previousPage, nextPage, pageText, advancedOptions }) control.Visible = true;
        rangeEditor.ResponsiveLayout = value;
        AppTypography.SetDashboardPresentation(this, value);
        if (value) DownloadsVisual.Card(this); else AppUi.Card(this);
        foreach (var row in rows) row.SetDashboard(value);
        pageLifetime?.Cancel(); pageLifetime?.Dispose();
        pageLifetime = value ? new CancellationTokenSource() : null;
        if (value && thumbnails is not null && pageLifetime is not null)
            _ = LoadPageImagesAsync(rows.ToArray(), pageLifetime.Token);
        ApplyLocalization();
    }
    public event EventHandler? AddRequested;
    internal event EventHandler? JoinRequested;
    internal SelectionDisposition? ScopeAt(int ordinal) => selection?.ScopeAt(ordinal);
    public event EventHandler? AdvancedOptionsRequested;
    public PlaylistSelection? Selection => selection;
    public QualityPreset SelectedPreset => quality.SelectedItem is LocalizedOption<QualityPreset> option ? option.Value : QualityPreset.All[0];
    public PreferredVideoContainer SelectedContainer => container.SelectedItem is LocalizedOption<PreferredVideoContainer> option
        ? option.Value : PreferredVideoContainer.Auto;
    public void SetFeedback(string message) { feedback.Text = message; LayoutControls(); }
    public bool TryGetRange(out MediaTimeRange range, out string? error)
        => rangeEditor.TryGetRange(null, false, out range, out error);

    public void SetOptions(string? qualityPresetId, PreferredVideoContainer preferredContainer)
    {
        for (var index = 0; index < quality.Items.Count; index++)
            if (quality.Items[index] is LocalizedOption<QualityPreset> qualityOption && qualityOption.Value.Id == qualityPresetId)
            {
                quality.SelectedIndex = index;
                break;
            }
        for (var index = 0; index < container.Items.Count; index++)
            if (container.Items[index] is LocalizedOption<PreferredVideoContainer> containerOption && containerOption.Value == preferredContainer)
            {
                container.SelectedIndex = index;
                break;
            }
    }

    public void ShowPlaylist(
        PlaylistMetadata playlist,
        string? defaultPresetId,
        PreferredVideoContainer defaultContainer = PreferredVideoContainer.Auto, bool requireChecks = false, bool isSearch = false)
    {
        CancelChecks();
        checking = null;
        selection = new PlaylistSelection(playlist, requireChecks, isSearch);
        archived.Clear();
        archiveBusy = false;
        checkStatus.Text = "";
        scopeLifetime?.Cancel();
        scopeLifetime?.Dispose();
        scopeLifetime = null;
        scope = null;
        scopeBusy = false;
        queuedSources.Clear();
        historySources.Clear();
        rangeEditor.Reset();
        page = 0;
        pageScroll.Clear();
        feedback.Text = string.Empty;
        SetOptions(defaultPresetId, defaultContainer);
        BuildPage();
        ApplyLocalization();
    }

    private void ChangePage(int target)
    {
        if (selection is null || target < 0 || target >= PageCount()) return;
        pageScroll[page] = entries.VerticalScrollProperties.Value;
        page = target;
        BuildPage();
        RefreshPageControls();
    }

    private int PageCount() => selection is null ? 0 : Math.Max(1, (selection.Playlist.EntryCount + PageSize - 1) / PageSize);

    private void BuildPage()
    {
        UiCrashDiagnostics.VerifyUiThread("playlist.page-rebuild");
        UiCrashDiagnostics.Record("playlist.rebuild.begin", "playlistEntries", entries.Controls.Count);
        pageLifetime?.Cancel(); pageLifetime?.Dispose();
        pageLifetime = new CancellationTokenSource();
        foreach (var row in rows) row.Dispose();
        rows.Clear();
        entries.Controls.Clear();
        if (selection is null) return;
        binding = true;
        try
        {
            var start = page * PageSize;
            var end = Math.Min(selection.Playlist.EntryCount, start + PageSize);
            for (var ordinal = start; ordinal < end; ordinal++)
            {
                var entry = selection.Playlist.Entries[ordinal];
                var row = new PlaylistEntryRow(ordinal, entry, selection.IsSelected(ordinal));
                row.Selector.CheckedChanged += RowCheckedChanged;
                row.Details.Click += async (_, _) => await ShowDetailsAsync(row.Ordinal);
                rows.Add(row);
                entries.Controls.Add(row);
                row.SetDashboard(dashboard);
            }
        }
        finally { binding = false; }
        if (dashboard && thumbnails is not null) _ = LoadPageImagesAsync(rows.ToArray(), pageLifetime.Token);
        RefreshSelection();
        ResizeRows();
        entries.VerticalScrollProperties.Value = pageScroll.GetValueOrDefault(page);
        UiCrashDiagnostics.Record("playlist.rebuild.end", "playlistEntries", entries.Controls.Count);
    }

    private async Task LoadPageImagesAsync(PlaylistEntryRow[] pageRows, CancellationToken token)
    {
        // Sequential decode bounds transient full-resolution memory to one image.
        foreach (var row in pageRows)
        {
            if (token.IsCancellationRequested) return;
            if (row.HasImage) continue;
            SKBitmap? bitmap;
            try { bitmap = await thumbnails!.GetPreviewCopyAsync(row.ThumbnailUrl, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; } // The cache can close with its application owner.
            if (bitmap is null) continue;
            if (token.IsCancellationRequested) { bitmap.Dispose(); return; }
            Application.RunOnUIThread(() =>
            {
                if (token.IsCancellationRequested) bitmap.Dispose();
                else row.SetImage(bitmap);
            });
        }
    }

    private void RowCheckedChanged(object? sender, EventArgs e)
    {
        if (binding || selection is null || sender is not CheckBox { Tag: int ordinal } check) return;
        selection.Set(ordinal, check.Checked);
        RefreshSelectionCount();
        if (scope is not null) RefreshRowText();
    }

    private void RefreshSelection()
    {
        if (selection is null) return;
        binding = true;
        try
        {
            foreach (var row in rows)
                row.Selector.Checked = selection.IsSelected(row.Ordinal);
        }
        finally { binding = false; }
        RefreshSelectionCount();
        RefreshRowText();
    }

    private void RefreshSelectionCount()
    {
        if (selection is null) return;
        var summary = selection.ScopeSummary;
        selectedCount.Text = summary is { } result
            ? text.Get("Selection.Summary", result.Accepted, selection.Playlist.EntryCount - result.Accepted,
                result.Unknown, selection.Playlist.EntryCount)
            : text.Get("Playlist.SelectedCount", selection.SelectedCount, selection.Playlist.EntryCount);
        if (summary?.Partial == true || selection.Playlist.IsPartial) selectedCount.Text += " · " + text["Selection.Partial"];
        if (dashboard) selectedCount.Text += " · " + text[$"Quality.{SelectedPreset.Id}"] + " · " + text[$"Container.{SelectedContainer}"];
        var admissible = selection.AdmissibleCount;
        if (selection.SkipsArchive && summary is null)
            selectedCount.Text = text.Get("Discovery.CheckSummary", admissible, selection.SelectedCount - admissible);
        addSelected.Enabled = !archiveBusy && !scopeBusy && checking is null && (scope is null ? admissible > 0 : summary?.Accepted > 0);
        join.Enabled = !scopeBusy && checking is null && selection.SelectedCount > 0;
        var checksReady = checking is null && !scopeBusy && (scope is null || summary.HasValue);
        checkSelected.Enabled = checksReady && selection.SelectedCount > 0;
        checkNext.Enabled = checksReady && selection.HasNextChecks;
        cancelCheck.Enabled = checking is not null;
    }

    private void RefreshRowText()
    {
        if (selection is null) return;
        foreach (var row in rows)
        {
            var entry = selection.Playlist.Entries[row.Ordinal];
            var known = entry.SourceUrl;
            var identity = known.Length == 0 ? "" : BatchImportParser.Identity(known);
            var state = selection.CheckAt(row.Ordinal);
            var status = HasChecks ? text["Discovery.Check." + state.State] : null;
            if (state.MessageKey is { } failure && state.State == PlaylistCheckState.Failed) status = Decorate(status, text[failure]);
            if (selection.ScopeAt(row.Ordinal) is { } outcome && outcome != SelectionDisposition.Accepted)
                status = Decorate(status, text["Selection." + outcome]);
            if (selection.IsSearch)
            {
                if (entry.ErrorReason is { } reason) status = Decorate(status, text[reason]);
                else if (!entry.IsAvailable) status = Decorate(status, text["Playlist.Unavailable"]);
                else if (entry.DurationSeconds is null || string.IsNullOrWhiteSpace(entry.Channel) || string.IsNullOrWhiteSpace(entry.Title))
                    status = Decorate(status, text["Discovery.MissingFacts"]);
            }
            if (queuedSources.Contains(identity)) status = Decorate(status, text["Selection.InQueue"]);
            if (historySources.Contains(identity)) status = Decorate(status, text["Selection.InHistory"]);
            if (archived.Contains(entry.Id) && (selection.IsSearch || LocalVodSearch.IsYoutubeUrl(entry.SourceUrl, entry.Id)))
                status = Decorate(status, text["Discovery.InArchive"]);
            var canRetry = checking is null && !scopeBusy && selection.InCheckScope(row.Ordinal) &&
                state.State is PlaylistCheckState.Failed or PlaylistCheckState.Cancelled;
            row.SetDetails(state.Details is not null || canRetry, text[state.Details is not null ? "Common.Details" : "Common.Retry"]);
            row.SetText(text[entry.MetadataOnly ? "Batch.Status.MetadataOnly" : entry.ErrorReason == "Analysis.Incomplete" ?
                "Analysis.Incomplete" : "Playlist.Unavailable"], status, showFacts: selection.IsSearch);
        }
        static string Decorate(string? left, string right) => left is null ? right : left + " · " + right;
    }

    internal Task ApplyScopeAsync(YtDlpSelectionIntent? policy, IEnumerable<string> queued, IEnumerable<string> history)
    {
        scope = selection?.IsSearch == true ? null : policy;
        queuedSources = queued.Where(url => !string.IsNullOrWhiteSpace(url)).Select(BatchImportParser.Identity).ToHashSet(StringComparer.Ordinal);
        historySources = history.Where(url => !string.IsNullOrWhiteSpace(url)).Select(BatchImportParser.Identity).ToHashSet(StringComparer.Ordinal);
        return RefreshScopeAsync();
    }

    internal void SetArchiveMatches(HashSet<string> ids)
    {
        archived = ids;
        RefreshRowText();
    }

    internal async Task ApplyArchiveAsync(DownloadArchiveService archives, DownloadArchiveIntent? intent, CancellationToken token)
    {
        if (selection is not { IsSearch: false } target) return;
        var revision = ++archiveRevision;
        archiveBusy = true;
        target.SetArchiveExclusions(null);
        archived = [];
        RefreshSelectionCount();
        try
        {
            if (intent is { Mode: DownloadArchiveMode.SkipExisting })
            {
                var ids = await archives.FindYoutubeIdsAsync(intent.Name, target.Playlist.Entries.Select(row => row.Id), token);
                if (revision != archiveRevision || selection != target || token.IsCancellationRequested) return;
                archived = ids;
                // A stop must still reach the queue in its approved position, including across input boundaries.
                if (!intent.StopOnExisting) target.SetArchiveExclusions(ids);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (revision == archiveRevision && selection == target && !token.IsCancellationRequested)
                SetFeedback(text["Archive.InvalidStore"]);
        }
        finally
        {
            if (revision == archiveRevision && selection == target && !token.IsCancellationRequested)
            {
                archiveBusy = false;
                RefreshSelectionCount();
                RefreshRowText();
            }
        }
    }

    internal void CancelChecks()
    {
        reviewGeneration++;
        checking?.Cancel();
    }

    private async Task ShowDetailsAsync(int ordinal)
    {
        if (selection is not { } target || FindForm() is not { } owner) return;
        if (target.CheckAt(ordinal).Details is { } details)
        {
            using var form = new VideoDetailsForm(details.ForDisplay(target.Playlist.Entries[ordinal].SourceUrl), text, thumbnails,
                canRetryAnalysis: checking is null && !scopeBusy && target.InCheckScope(ordinal));
            var generation = reviewGeneration;
            if (await ShowPlaylistDialog(form, owner) != DialogResult.Retry || generation != reviewGeneration ||
                !ReferenceEquals(selection, target)) return;
        }
        await CheckAsync(selectedOnly: false, retryOrdinal: ordinal);
    }

    private async Task CheckAsync(bool selectedOnly, int? retryOrdinal = null)
    {
        if (!HasChecks || checking is not null || selection is not { } target || inspect is null ||
            scopeBusy || scope is not null && target.ScopeSummary is null ||
            retryOrdinal is { } retry && !target.InCheckScope(retry)) return;
        int[] ordinals = retryOrdinal is { } ordinal ? [ordinal]
            : selectedOnly ? target.SelectedOrdinals.Where(index => target.InCheckScope(index) && target.Playlist.Entries[index].IsAvailable).ToArray()
                : target.NextCheckBatch();
        if (ordinals.Length == 0) return;
        var range = text.Get("Discovery.CheckRange", target.Playlist.Entries[ordinals[0]].PlaylistIndex,
            target.Playlist.Entries[ordinals[^1]].PlaylistIndex, ordinals.Length);
        if (ordinals.Length > PlaylistSelection.CheckBatchSize)
        {
            if (FindForm() is not { } owner) return;
            using var confirm = AppMessageBox.Confirmation(text["Discovery.CheckSelected"], range,
                text["Common.Analyze"], text["Common.Cancel"], "PlaylistCheckConfirm");
            var generation = reviewGeneration;
            if (await ShowPlaylistDialog(confirm, owner) != DialogResult.Yes || generation != reviewGeneration ||
                !ReferenceEquals(selection, target) || checking is not null)
                return;
        }
        using var owned = new CancellationTokenSource();
        checking = owned;
        checkStatus.Text = range + " · 0/" + ordinals.Length;
        RefreshSelectionCount();
        var updates = new CheckProgress(count => Application.RunOnUIThread(() =>
        {
            if (!ReferenceEquals(selection, target) || !ReferenceEquals(checking, owned)) return;
            checkStatus.Text = range + " · " + count + "/" + ordinals.Length;
            RefreshRowText();
        }));
        try { await target.CheckEntriesAsync(ordinals, inspect, updates, owned.Token); }
        catch (OperationCanceledException) when (owned.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(checking, owned)) checking = null;
            if (ReferenceEquals(selection, target))
            {
                var accepted = target.AdmissibleCount;
                var totals = ordinals.CountBy(index => target.CheckAt(index).State).ToDictionary();
                checkStatus.Text = string.Join(" · ", totals.Select(pair => text["Discovery.Check." + pair.Key] + " " + pair.Value)) +
                    " · " + text.Get("Discovery.CheckSummary", accepted, target.SelectedCount - accepted);
                RefreshSelectionCount();
                RefreshRowText();
            }
        }
    }

    private sealed class CheckProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private async Task RefreshScopeAsync()
    {
        scopeLifetime?.Cancel();
        scopeLifetime?.Dispose();
        scopeLifetime = null;
        if (selection is not { } target) return;
        var lifetime = scopeLifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        scopeBusy = scope is not null;
        if (scopeBusy) RefreshSelectionCount();
        try
        {
            await target.PrepareScopeAsync(scope, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ArgumentException error) { if (ReferenceEquals(scopeLifetime, lifetime)) SetFeedback(text[error.Message]); }
        finally
        {
            if (ReferenceEquals(scopeLifetime, lifetime))
            {
                scopeBusy = false;
                RefreshSelectionCount();
                RefreshRowText();
            }
        }
    }

    private void ApplyLocalization()
    {
        closePreview.AccessibleName = text["Downloads.ClearPreview"];
        selectAll.Text = text["Playlist.SelectAll"];
        clearSelection.Text = text["Playlist.ClearSelection"];
        previousPage.Text = text["Playlist.PreviousPage"];
        nextPage.Text = text["Playlist.NextPage"];
        addSelected.Text = text["Playlist.AddSelected"];
        join.Text = text["Join.Action"];
        advancedOptions.Text = text["Advanced.MoreOptions"];
        checkSelected.Text = text["Discovery.CheckSelected"];
        checkNext.Text = text["Discovery.CheckNext"];
        cancelCheck.Text = text["Common.Cancel"];
        qualityLabel.Text = text["Downloads.Quality"];
        containerLabel.Text = text["Downloads.Container"];
        rangeHint.Text = text["Range.KeyframeWarning"];
        if (selection is not null)
        {
            title.Text = selection.IsSearch ? text["Discovery.Results"] :
                string.IsNullOrWhiteSpace(selection.Playlist.Title) ? text["Playlist.Untitled"] : selection.Playlist.Title;
            facts.Text = text.Get("Playlist.Facts", selection.Playlist.Channel ?? text["Common.NotAvailable"], selection.Playlist.EntryCount) +
                (dashboard ? " · " + text.Get("Playlist.Availability", selection.AvailableCount, selection.Playlist.EntryCount - selection.AvailableCount) : "");
            RefreshPageControls();
            RefreshRowText();
            RefreshSelectionCount();
        }
        var selectedId = SelectedPreset.Id;
        quality.Items.Clear();
        foreach (var preset in QualityPreset.All)
            quality.Items.Add(new LocalizedOption<QualityPreset>(preset, text[$"Quality.{preset.Id}"]));
        for (var index = 0; index < quality.Items.Count; index++)
            if (quality.Items[index] is LocalizedOption<QualityPreset> option && option.Value.Id == selectedId)
                quality.SelectedIndex = index;
        var selectedContainer = SelectedContainer;
        container.Items.Clear();
        foreach (var value in Enum.GetValues<PreferredVideoContainer>())
            container.Items.Add(new LocalizedOption<PreferredVideoContainer>(value, text[$"Container.{value}"]));
        for (var index = 0; index < container.Items.Count; index++)
            if (container.Items[index] is LocalizedOption<PreferredVideoContainer> option && option.Value == selectedContainer)
                container.SelectedIndex = index;
        LayoutControls();
    }

    private void LayoutControls()
    {
        if (dashboard) { LayoutDashboard(); return; }
        title.Multiline = false;
        facts.Multiline = false;
        var width = Math.Max(540, ClientSize.Width);
        title.SetBounds(20, 12, width - 40, 32);
        facts.SetBounds(20, 44, width - 40, 24);
        selectedCount.SetBounds(20, 70, Math.Max(180, width - 460), 26);
        selectAll.SetBounds(width - 284, 68, 126, 30);
        clearSelection.SetBounds(width - 150, 68, 130, 30);
        var optionWidth = Math.Min(220, Math.Max(150, (width - 60) / 2));
        qualityLabel.SetBounds(20, 101, optionWidth, 19);
        containerLabel.SetBounds(qualityLabel.Right + 10, 101, optionWidth, 19);
        quality.SetBounds(20, 122, optionWidth, 35);
        container.SetBounds(quality.Right + 10, 122, optionWidth, 35);
        if (width >= 960)
        {
            rangeEditor.SetBounds(width - 480, 122, 460, 34);
            rangeHint.SetBounds(20, 161, width - 40, 18);
            feedback.SetBounds(360, Height - 49, Math.Max(120, width - 610), 28);
            entries.SetBounds(20, rangeEditor.IsCustom ? 185 : 165, width - 40,
                Math.Max(90, Height - (rangeEditor.IsCustom ? 245 : 225)));
        }
        else
        {
            feedback.SetBounds(container.Right + 12, 125, Math.Max(100, width - container.Right - 32), 28);
            rangeEditor.SetBounds(20, 164, width - 40, 34);
            rangeHint.SetBounds(20, 201, width - 40, 18);
            entries.SetBounds(20, rangeEditor.IsCustom ? 225 : 205, width - 40,
                Math.Max(90, Height - (rangeEditor.IsCustom ? 285 : 265)));
        }
        rangeHint.Visible = rangeEditor.IsCustom;
        join.Visible = selection is { IsSearch: false, Playlist.IsMultiVideo: false } && JoinRequested is not null;
        if (join.Visible)
        {
            join.SetBounds(20, entries.Top, Math.Min(260, width - 40), 30);
            entries.SetBounds(entries.Left, entries.Top + 35, entries.Width, Math.Max(55, entries.Height - 35));
        }
        foreach (var control in new Control[] { checkSelected, checkNext, cancelCheck, checkStatus }) control.Visible = HasChecks;
        if (HasChecks)
        {
            var top = entries.Top;
            var actionWidth = (width - 56) / 3;
            checkSelected.SetBounds(20, top, actionWidth, 32);
            checkNext.SetBounds(checkSelected.Right + 8, top, actionWidth, 32);
            cancelCheck.SetBounds(checkNext.Right + 8, top, actionWidth, 32);
            checkStatus.SetBounds(20, top + 34, width - 40, 23);
            entries.SetBounds(entries.Left, top + 58, entries.Width, Math.Max(56, entries.Height - 58));
        }
        if (width >= 760)
        {
            previousPage.Text = text["Playlist.PreviousPage"];
            nextPage.Text = text["Playlist.NextPage"];
            previousPage.SetBounds(20, Height - 52, 92, 34);
            pageText.SetBounds(120, Height - 49, 130, 28);
            nextPage.SetBounds(252, Height - 52, 92, 34);
            advancedOptions.SetBounds(width - 360, Height - 53, 116, 36);
            addSelected.SetBounds(width - 234, Height - 53, 214, 36);
        }
        else
        {
            previousPage.Text = "‹";
            nextPage.Text = "›";
            previousPage.AccessibleName = text["Playlist.PreviousPage"];
            nextPage.AccessibleName = text["Playlist.NextPage"];
            previousPage.SetBounds(20, Height - 52, 64, 34);
            pageText.SetBounds(90, Height - 49, 64, 28);
            nextPage.SetBounds(160, Height - 52, 64, 34);
            advancedOptions.SetBounds(width - 308, Height - 53, 116, 36);
            addSelected.SetBounds(width - 184, Height - 53, 164, 36);
        }
        ResizeRows();
    }

    private void LayoutDashboard()
    {
        int T(int n) => AppTypography.TextHeight(n);
        var w = Math.Max(300, ClientSize.Width); const int inset = 16;
        closePreview.SetBounds(w - 52, 12, 36, 32);
        DashboardVisual.Icon(closePreview, AppIconKind.Close, true);
        title.Multiline = true; title.AutoEllipsis = true;
        title.SetBounds(inset, 12, w - 84, T(34));
        facts.Multiline = true; facts.AutoEllipsis = true;
        facts.SetBounds(inset, title.Bottom + 2, w - 32, T(24));
        selectedCount.SetBounds(inset, facts.Bottom + 4, w - 32, T(26));
        var y = selectedCount.Bottom + 6;
        previewOptions.Text = text["Playlist.SharedOptions"] + (optionsExpanded ? " ▴" : " ▾");
        collapseEntries.Text = text[entriesCollapsed ? "Playlist.ShowEntries" : "Playlist.HideEntries"];
        previewOptions.Visible = collapseEntries.Visible = true;
        // Primary action stays above the independently scrolled entry viewport.
        var x = inset;
        void Action(Button button)
        {
            var width = Math.Min(w - 32, DashboardVisual.ActionWidth(button));
            if (x > inset && x + width > w - inset) { x = inset; y += T(34) + 6; }
            button.SetBounds(x, y, width, T(34)); x = button.Right + 8;
        }
        join.Visible = selection is { IsSearch: false, Playlist.IsMultiVideo: false } && JoinRequested is not null;
        Action(addSelected);
        if (join.Visible) Action(join);
        Action(previewOptions); Action(collapseEntries);
        y += T(34) + 8;
        foreach (var control in new Control[] { qualityLabel, quality, containerLabel, container, rangeEditor, advancedOptions }) control.Visible = optionsExpanded;
        rangeHint.Visible = optionsExpanded && rangeEditor.IsCustom;
        if (optionsExpanded)
        {
            var fieldWidth = (w - 40) / 2;
            qualityLabel.SetBounds(inset, y, fieldWidth, T(22));
            containerLabel.SetBounds(inset + fieldWidth + 8, y, fieldWidth, T(22));
            quality.SetBounds(inset, qualityLabel.Bottom + 3, fieldWidth, T(34));
            container.SetBounds(containerLabel.Left, quality.Top, fieldWidth, T(34));
            rangeEditor.SetBounds(inset, quality.Bottom + 6, w - 32, T(36));
            rangeHint.SetBounds(inset, rangeEditor.Bottom + 4, w - 32, T(28));
            y = (rangeHint.Visible ? rangeHint.Bottom : rangeEditor.Bottom) + 6;
            advancedOptions.SetBounds(inset, y, Math.Min(w - 32, DashboardVisual.ActionWidth(advancedOptions)), T(32));
            y = advancedOptions.Bottom + 8;
        }
        feedback.Multiline = true;
        feedback.SetBounds(inset, y, w - 32, string.IsNullOrEmpty(feedback.Text) ? 0 : T(38));
        if (feedback.Height > 0) y = feedback.Bottom + 6;
        foreach (var control in new Control[] { checkSelected, checkNext, cancelCheck, checkStatus }) control.Visible = HasChecks && !entriesCollapsed;
        if (checkSelected.Visible)
        {
            x = inset; Action(checkSelected); Action(checkNext); Action(cancelCheck);
            y += T(34) + 4;
            checkStatus.SetBounds(inset, y, w - 32, T(24));
            y = checkStatus.Bottom + 6;
        }
        foreach (var control in new Control[] { entries, selectAll, clearSelection, previousPage, nextPage, pageText }) control.Visible = !entriesCollapsed;
        if (!entriesCollapsed)
        {
            x = inset; Action(selectAll); Action(clearSelection);
            previousPage.Text = "‹"; nextPage.Text = "›";
            previousPage.AccessibleName = text["Playlist.PreviousPage"]; nextPage.AccessibleName = text["Playlist.NextPage"];
            var pagingWidth = T(210);
            if (x + pagingWidth > w - inset) { x = inset; y += T(34) + 6; }
            previousPage.SetBounds(x, y, T(32), T(32));
            pageText.SetBounds(previousPage.Right + 6, y, T(128), T(32));
            nextPage.SetBounds(pageText.Right + 6, y, T(32), T(32));
            y += T(34) + 6;
            entries.SetBounds(inset, y, w - 32, Math.Max(154, T(76)));
            y = entries.Bottom + 12;
        }
        else y += 4;
        var heightChanged = DashboardHeight != y;
        DashboardHeight = y;
        ResizeRows();
        if (heightChanged) DashboardLayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshPageControls()
    {
        pageText.Text = text.Get("Playlist.Page", page + 1, PageCount());
        previousPage.Enabled = page > 0;
        nextPage.Enabled = page + 1 < PageCount();
    }

    private void ResizeRows()
    {
        var width = Math.Max(300, entries.DisplayRectangle.Width - 4);
        foreach (var row in rows) row.Width = width;
    }

    private void LanguageChanged(object? sender, EventArgs e) => Application.RunOnUIThread(ApplyLocalization);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { CancelChecks(); selection = null; text.LanguageChanged -= LanguageChanged; pageLifetime?.Cancel(); pageLifetime?.Dispose(); pageLifetime = null;
            scopeLifetime?.Cancel(); scopeLifetime?.Dispose(); scopeLifetime = null; }
        base.Dispose(disposing);
    }
}

internal sealed class PlaylistEntryRow : Panel
{
    private readonly PlaylistEntry entry;
    private readonly Label number;
    private readonly Label title;
    private readonly Label detail;
    private bool dashboard;
    private readonly DownloadsPictureBox image = new() { SizeMode = PictureBoxSizeMode.Zoom, RoundedPreview = true, Visible = false };
    private readonly PictureBox placeholder = new() { Image = AppBranding.Icon, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, Padding = new Padding(16) };
    private SKBitmap? ownedImage;
    public bool HasImage => ownedImage is not null;
    public string? ThumbnailUrl => entry.ThumbnailUrl;
    public void SetImage(SKBitmap bitmap) { image.Image = null; ownedImage?.Dispose(); ownedImage = bitmap; image.Image = bitmap; placeholder.Visible = false; }
    public void SetDashboard(bool value)
    {
        dashboard = value;
        ((PlaylistSelectionCheckBox)Selector).Dashboard = value;
        Selector.Invalidate();
        AppTypography.SetDashboardPresentation(this, value);
        image.Visible = value;
        RefreshSurface();
        Height = value ? AppTypography.TextHeight(76) : 42;
        LayoutContent();
    }
    private void RefreshSurface()
    {
        if (dashboard) AppUi.BindGradient(this, Selector.Checked ? DownloadsVisual.Selected : DownloadsVisual.Panel,
            Selector.Checked ? DownloadsVisual.SelectedEnd : DownloadsVisual.PanelEnd);
        else AppUi.BindInteractiveSurface(this, AppThemeTokens.SurfaceSecondary, AppThemeTokens.SurfaceHover);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { image.Image = null; ownedImage?.Dispose(); ownedImage = null; }
        base.Dispose(disposing);
    }

    public PlaylistEntryRow(int ordinal, PlaylistEntry entry, bool selected)
    {
        this.entry = entry;
        Ordinal = ordinal;
        AccessibleAutomationId = $"PlaylistEntryRow{ordinal + 1}";
        Height = 42;
        Margin = new Padding(0, 0, 0, 2);
        SetControlBehavior(ControlBehaviors.Hoverable);
        AppUi.BindInteractiveSurface(this, AppThemeTokens.SurfaceSecondary, AppThemeTokens.SurfaceHover);

        Selector = new PlaylistSelectionCheckBox
        {
            AccessibleAutomationId = $"PlaylistEntryToggle{ordinal + 1}",
            Checked = selected,
            Enabled = entry.IsAvailable,
            Tag = ordinal,
            Text = string.Empty
        };
        foreach (var style in new[] { Selector.Style, Selector.StyleHover, Selector.StyleFocused, Selector.StylePressed, Selector.StyleDisabled })
        {
            style.BackgroundBrush = null;
            style.BackgroundColor = SKColors.Transparent;
        }
        Selector.CheckedChanged += (_, _) => RefreshSurface();
        number = AppUi.Muted($"{entry.PlaylistIndex}.");
        number.TextAlign = ContentAlignment.MiddleRight;
        title = AppUi.Muted();
        title.AccessibleAutomationId = $"PlaylistEntryTitle{ordinal + 1}";
        title.AutoEllipsis = true;
        title.Multiline = true;
        AppTypography.Bind(title, 10.5f);
        AppUi.BindForeground(title, entry.IsAvailable ? AppThemeTokens.TextPrimary : AppThemeTokens.TextSecondary);
        detail = AppUi.Muted();
        detail.AccessibleAutomationId = $"PlaylistEntryDetail{ordinal + 1}";
        detail.TextAlign = ContentAlignment.MiddleRight;
        AppUi.BindBackground(image, AppThemeTokens.SurfaceSecondary);
        AppUi.BindBackground(placeholder, AppThemeTokens.SurfaceSecondary);
        image.Controls.Add(placeholder);
        AppUi.Secondary(Details);
        Controls.AddRange([Selector, number, title, detail, image, Details]);
        SizeChanged += (_, _) => LayoutContent();
        LayoutContent();
    }

    public int Ordinal { get; }
    public CheckBox Selector { get; }
    internal Button Details { get; } = new DashboardButton { Visible = false };

    internal void SetDetails(bool visible, string caption)
    {
        Details.AccessibleAutomationId = $"PlaylistEntryInfo{Ordinal + 1}";
        Details.Text = caption;
        if (Details.Visible == visible) return;
        Details.Visible = visible;
        LayoutContent();
    }

    public void SetText(string unavailable, string? scope = null, bool showFacts = false)
    {
        title.Text = string.IsNullOrWhiteSpace(entry.Title) ? unavailable : entry.Title;
        if (showFacts)
        {
            detail.Text = string.Join(" · ", new[] { entry.Channel, entry.DurationSeconds is { } duration ? FormatDuration(duration) : null, scope }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            detail.AccessibleName = detail.Text;
            return;
        }
        detail.Text = scope ?? (!entry.IsAvailable ? unavailable :
            entry.DurationSeconds is { } seconds ? FormatDuration(seconds) : dashboard ? "—" : string.Empty);
        detail.AccessibleName = detail.Text;
    }

    private static string FormatDuration(double seconds)
    {
        if (seconds >= TimeSpan.MaxValue.TotalSeconds - 1) return "—";
        var duration = TimeSpan.FromSeconds(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(long)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}");
    }

    private void LayoutContent()
    {
        if (dashboard)
        {
            Height = AppTypography.TextHeight(76);
            Selector.SetBounds(8, (Height - 26) / 2, 26, 26);
            number.SetBounds(36, (Height - AppTypography.TextHeight(28)) / 2, AppTypography.TextHeight(32), AppTypography.TextHeight(28));
            image.SetBounds(number.Right + 8, (Height - 54) / 2, 96, 54);
            var left = image.Right + 12;
            var detailsWidth = Details.Visible ? Math.Min(146, DashboardVisual.ActionWidth(Details)) : 0;
            Details.SetBounds(Width - detailsWidth - 10, 8, detailsWidth, AppTypography.TextHeight(32));
            title.SetBounds(left, 6, Math.Max(0, Width - left - 12 - detailsWidth), AppTypography.TextHeight(42));
            detail.TextAlign = ContentAlignment.MiddleLeft;
            detail.SetBounds(left, title.Bottom, Math.Max(0, Width - left - 12), AppTypography.TextHeight(22));
            return;
        }
        detail.TextAlign = ContentAlignment.MiddleRight;
        Selector.SetBounds(9, 9, 25, 25);
        number.SetBounds(40, 7, 40, 28);
        var buttonWidth = Details.Visible ? Math.Min(128, DashboardVisual.ActionWidth(Details)) : 0;
        Details.SetBounds(Width - buttonWidth - 8, 5, buttonWidth, 30);
        var detailWidth = Math.Min(390, Math.Max(82, (Width - buttonWidth) * 2 / 5));
        detail.SetBounds(Width - detailWidth - buttonWidth - 12, 7, detailWidth, 28);
        title.SetBounds(88, 7, Math.Max(0, Width - detailWidth - buttonWidth - 108), 28);
    }
}
