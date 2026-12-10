using System.Diagnostics;
using ModernFormsNext;
using ModernFormsNext.WindowKit.Threading;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Views;

/// <summary>Explicit, bounded dry-run and recovery UI over the shared runtime organizer.</summary>
internal sealed partial class OrganizerForm : Form
{
    private readonly AppServices services;
    private readonly Panel surface = new() { Dock = DockStyle.Fill }, setup = new(), results = new(), inspector = new(), footer = new();
    private readonly ExperienceScrollPanel body = new() { AutoScroll = true }, rows = new() { AutoScroll = true, AccessibleAutomationId = "OrganizerRows" };
    private readonly Label description = AppUi.Muted(), sourceLabel = AppUi.Muted(), destinationLabel = AppUi.Muted(),
        summary = AppUi.Muted(), scanSummary = AppUi.Muted(), status = AppUi.Muted(), pageLabel = AppUi.Muted(), detailHeading = AppUi.Heading("", 12), journalLabel = AppUi.Muted();
    private readonly TextBox source = new AppThemeTextBox() { AccessibleAutomationId = "OrganizerSource" }, destination = new AppThemeTextBox() { AccessibleAutomationId = "OrganizerDestination" },
        details = new AppThemeTextBox() { MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleAutomationId = "OrganizerDetails" };
    private readonly ComboBox listChoice = new() { AccessibleAutomationId = "OrganizerLists" }, filter = new() { AccessibleAutomationId = "OrganizerFilter" },
        candidateChoice = new() { AccessibleAutomationId = "OrganizerCandidates" }, journals = new() { AccessibleAutomationId = "OrganizerJournals" };
    private readonly CheckBox recursive = new() { Checked = true, AccessibleAutomationId = "OrganizerRecursive" }, requireJson = new() { Checked = true, AccessibleAutomationId = "OrganizerRequireJson" };
    private readonly Button add = Button("OrganizerAddLists"), remove = Button("OrganizerRemoveList"), browseSource = Button("OrganizerBrowseSource"),
        browseDestination = Button("OrganizerBrowseDestination"), planButton = Button("OrganizerPlan"), selectPage = Button("OrganizerSelectPage"),
        previous = Button("OrganizerPrevious"), next = Button("OrganizerNext"), resolve = Button("OrganizerResolve"),
        move = Button("OrganizerMove"), pause = Button("OrganizerPause"), cancel = Button("OrganizerCancel"), close = Button("OrganizerClose"),
        refreshJournals = Button("OrganizerRefreshJournals"), recover = Button("OrganizerRecover"), undo = Button("OrganizerUndo"),
        recoverBatch = Button("OrganizerRecoverBatch");
    private readonly DashboardProgress progress = new() { Minimum = 0, Maximum = 1000, AccessibleAutomationId = "OrganizerProgress" };
    private readonly ModernFormsNext.Timer progressTimer = new() { Interval = 125 };
    private readonly ModernFormsNext.Timer destinationTimer = new() { Interval = 320 };
    private readonly List<OrganizerSourceList> lists = [];
    private readonly List<OrganizerJournalSummary> recent = [];
    private readonly List<ResultRow> visibleRows = [];
    private readonly HashSet<Guid> selection = [];
    private OrganizerPlan? plan;
    private OrganizerMatch? selectedMatch;
    private CancellationTokenSource? operation;
    private bool disposed, arranging, arrangingRows, rebuilding, closeRequested;
    private int page, selectedList = -1;
    private int destinationRevision;
    private string? invalidFolderField;
    private Guid? analysisOperation;
    private OrganizerProgress? latestProgress;
    public Func<Form, IDisposable?>? RegisterDialog { get; set; }
    private static Button Button(string id) => new DashboardButton { AccessibleAutomationId = id };

    public OrganizerForm(AppServices services, BatchImportSession? session = null)
    {
        this.services = services;
        Text = services.Localization["Organizer.Title"]; Size = new(1220, 900); MinimumSize = new(760, 620);
        AccessibilityObject.AutomationId = "OrganizerWindow"; AppBranding.Apply(this); ExperienceVisual.ApplyWindow(this);
        AppTypography.SetDashboardPresentation(surface, true); ExperienceVisual.Surface(surface); ExperienceVisual.Surface(body);
        Controls.Add(surface); surface.Controls.AddRange([body, footer]); body.Controls.AddRange([description, setup, results, inspector]);
        foreach (var panel in new[] { setup, results, inspector, footer }) DownloadsVisual.Card(panel);
        AppUi.BindGradient(rows, DownloadsVisual.Background, DownloadsVisual.BackgroundEnd);
        foreach (var check in new[] { recursive, requireJson })
        {
            DashboardVisual.Flat(check); AppUi.BindBackground(check, DownloadsVisual.Panel); AppUi.BindForeground(check);
            AppTypography.Bind(check, 10.5f);
        }
        foreach (var input in new[] { source, destination, details }) AppUi.Input(input);
        foreach (var input in new[] { listChoice, filter, candidateChoice, journals }) AppUi.Input(input);
        foreach (var button in new[] { add, remove, browseSource, browseDestination, planButton, selectPage, previous, next, resolve, move, pause, cancel, close, refreshJournals, recover, undo, recoverBatch })
            ExperienceVisual.Action(button, button == planButton || button == move);
        description.Multiline = summary.Multiline = scanSummary.Multiline = status.Multiline = true;
        scanSummary.AccessibleAutomationId = "OrganizerScanSummary";
        status.AccessibleAutomationId = "OrganizerStatus";
        setup.Controls.AddRange([add, listChoice, remove, sourceLabel, source, browseSource, destinationLabel, destination, browseDestination, recursive, requireJson, planButton]);
        results.Controls.AddRange([summary, scanSummary, filter, selectPage, rows, previous, pageLabel, next]);
        inspector.Controls.AddRange([detailHeading, details, candidateChoice, resolve, journalLabel, journals, refreshJournals, recover, undo, recoverBatch]);
        footer.Controls.AddRange([status, progress, move, pause, cancel, close]);
        source.Text = services.Settings.Current.FinalOutputDirectory;
        add.Click += async (_, _) => await AddListsAsync(); remove.Click += (_, _) => RemoveList();
        listChoice.SelectedIndexChanged += (_, _) => SelectList();
        destination.TextChanged += (_, _) => DestinationChanged();
        destinationTimer.Tick += async (_, _) => await RevalidateDestinationsAsync();
        source.TextChanged += (_, _) => { ClearFolderError("Organizer.Source"); InvalidatePlan(); };
        recursive.CheckedChanged += (_, _) => InvalidatePlan(); requireJson.CheckedChanged += (_, _) => InvalidatePlan();
        browseSource.Click += async (_, _) => await PickFolderAsync(source); browseDestination.Click += async (_, _) => await PickFolderAsync(destination);
        planButton.Click += async (_, _) => await AnalyzeAsync();
        progressTimer.Tick += (_, _) => RenderProgress();
        filter.SelectedIndexChanged += (_, _) => { if (!rebuilding) { page = 0; RenderRows(); } };
        selectPage.Click += (_, _) =>
        {
            if (plan is not { DestinationsCurrent: true } current) return;
            selection.UnionWith(Filtered().Skip(page * DownloadOrganizerService.PageSize).Take(DownloadOrganizerService.PageSize)
                .Where(OrganizerBulkReview.CanMove).Select(item => item.Id));
            ReportSelection(current, -1);
            RenderRows();
        };
        previous.Click += (_, _) => { page = Math.Max(0, page - 1); RenderRows(); }; next.Click += (_, _) => { page++; RenderRows(); };
        resolve.Click += async (_, _) =>
        {
            if (plan is not { DestinationsCurrent: true } || selectedMatch is null || candidateChoice.SelectedIndex < 0) return;
            var match = selectedMatch; var candidate = match.Candidates[candidateChoice.SelectedIndex];
            await RunAsync(async token => { await services.Organizer.ResolveCandidateAsync(plan, match.Id, candidate, token); selection.RemoveWhere(id => plan.Matches.First(value => value.Id == id).Status != OrganizerMatchStatus.Found); ShowDetails(match); RenderRows(); });
        };
        move.Click += async (_, _) => await MoveAsync();
        pause.Click += (_, _) => { services.Organizer.SetPaused(!services.Organizer.IsPaused); Localize(); };
        cancel.Click += (_, _) => operation?.Cancel(); close.Click += (_, _) => Close();
        refreshJournals.Click += async (_, _) => await RunAsync(RefreshJournalsAsync);
        recover.Click += async (_, _) => await JournalActionAsync(false); undo.Click += async (_, _) => await JournalActionAsync(true);
        recoverBatch.Click += async (_, _) => await ReviewRecoveryBatchAsync();
        journals.SelectedIndexChanged += (_, _) => RefreshEnabled();
        services.Organizer.ProgressChanged += ProgressChanged; services.Localization.LanguageChanged += LanguageChanged;
        InitializeWorkspace();
        Closing += (_, args) => { if (operation is not null) { args.Cancel = true; closeRequested = true; operation.Cancel(); } };
        SizeChanged += (_, _) => Arrange(); body.SizeChanged += (_, _) => Arrange(); body.ViewportChanged += (_, _) => Arrange();
        rows.ViewportChanged += (_, _) => ArrangeRows(); AppTypography.RegisterLayout(surface, Arrange);
        Localize(); RenderLists(); RenderRows(); Arrange();
        Shown += async (_, _) => await RunAsync(async token =>
        {
            services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Startup, DiagnosticOutcome.Completed));
            if (session is not null)
                await PrepareListsAsync([new OrganizerSourceList(session.FileName, session.OutputDirectory ?? "", Entries: session.Snapshot())
                {
                    DefaultQuality = session.DefaultQuality, DefaultContainer = session.DefaultContainer, PreparedPreset = session.PreparedPreset
                }], token);
            await RefreshJournalsAsync(token);
        });
    }

    private async Task AnalyzeAsync()
    {
        var id = Guid.NewGuid();
        services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Preview, DiagnosticOutcome.Requested,
            OperationId: id, Counts: new(Items: lists.Count, Context: string.IsNullOrWhiteSpace(source.Text) ? 0 : 1,
                Missing: lists.Count(list => string.IsNullOrWhiteSpace(list.DestinationDirectory)))));
        if (operation is not null || disposed || lists.Count == 0)
        {
            services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Preview, DiagnosticOutcome.Denied,
                DiagnosticLevel.Warn, id, Counts: new(Code: operation is not null ? 1 : disposed ? 2 : 3)));
            return;
        }
        await RunAsync(async token =>
        {
            InvalidatePlan();
            var result = await services.Organizer.BuildPlanAsync(lists.ToArray(), source.Text, recursive.Checked, requireJson.Checked, id, token);
            services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Dispatcher, DiagnosticOutcome.Requested,
                DiagnosticLevel.Debug, id));
            var dispatch = Stopwatch.StartNew();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (disposed) return;
                token.ThrowIfCancellationRequested();
                services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Dispatcher, DiagnosticOutcome.Started,
                    DiagnosticLevel.Debug, id, Counts: new(WaitMs: dispatch.ElapsedMilliseconds)));
                var watch = Stopwatch.StartNew();
                SetProgress("Organizer.Phase.PreparingPreview");
                for (var i = 0; i < lists.Count; i++)
                {
                    if (lists[i].RetryDestinationSuggestion)
                        lists[i] = lists[i] with { DestinationDirectory = result.ResolvedDestinations[i], RetryDestinationSuggestion = false };
                }
                SelectList();
                plan = result;
                selection.Clear();
                selectedMatch = null;
                page = 0;
                try { RenderRows(); }
                catch { plan = null; throw; }
                SetProgress("Organizer.Phase.Planned", result.Matches.Count, result.Matches.Count);
                services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Dispatcher, DiagnosticOutcome.Completed,
                    DiagnosticLevel.Info, id, DurationMs: watch.ElapsedMilliseconds, Counts: new(Items: result.Matches.Count)));
            });
        }, id);
    }

    private async Task AddListsAsync()
    {
        await RunAsync(async token =>
        {
            var dialog = new OpenFileDialog { AllowMultiple = true, Title = services.Localization["Organizer.AddLists"] };
            dialog.AddFilter("TXT / CSV / JSON", "*.txt", "*.csv", "*.json");
            if (await dialog.ShowDialog(this) != DialogResult.OK || disposed) return;
            token.ThrowIfCancellationRequested();
            var files = dialog.FileNames.Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(file => !lists.Any(list => string.Equals(list.SourceFile, file, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (files.Length > 100 - lists.Count) throw new IOException("Organizer.Error.Limit");

            await PrepareListsAsync(files.Select(file => new OrganizerSourceList(Path.GetFileName(file), "", file)).ToArray(), token);
        });
    }

    private async Task PrepareListsAsync(IReadOnlyList<OrganizerSourceList> incoming, CancellationToken token)
    {
        var defaultRoot = source.Text;
        var prepared = await Task.Run(() => incoming.Select(list =>
        {
            token.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(list.DestinationDirectory)) return (List: list, Error: (OrganizerPathException?)null);
            try
            {
                var folder = services.Organizer.SuggestDestinationWithDiagnostics(defaultRoot, Path.GetFileNameWithoutExtension(list.Name));
                return (List: list with { DestinationDirectory = folder }, Error: (OrganizerPathException?)null);
            }
            catch (OrganizerPathException error)
            {
                // Keep a failed automatic suggestion pending. Explicit entries
                // and other validation failures still require user input.
                return (List: list with { RetryDestinationSuggestion = error.Message == "Organizer.Error.DriveUnavailable" },
                    Error: (OrganizerPathException?)error);
            }
        }).ToArray(), token);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (disposed) return;
            token.ThrowIfCancellationRequested();
            var firstError = Array.FindIndex(prepared, item => item.Error is not null);
            if (firstError >= 0) selectedList = lists.Count + firstError;
            lists.AddRange(prepared.Select(item => item.List));
            InvalidatePlan();
            RenderLists();
            if (firstError >= 0) ShowError(prepared[firstError].Error!);
            else status.Text = "";
        });
    }

    private async Task PickFolderAsync(TextBox target)
    {
        var titleKey = target == source ? "Organizer.Source" : "Organizer.Destination";
        var dialog = new FolderBrowserDialog { Title = services.Localization[titleKey] };
        // ModernFormsNext treats an explicitly empty initial path as a DirectoryInfo input.
        if (Path.IsPathFullyQualified(target.Text) && Directory.Exists(target.Text))
            dialog.InitialDirectory = target.Text;

        try
        {
            if (await dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedPath is { } path) target.Text = path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            var listName = target == destination && selectedList >= 0 ? lists[selectedList].Name : null;
            var failure = new OrganizerPathException(titleKey, listName, error);
            services.Organizer.LogFailure(nameof(PickFolderAsync), failure);
            ShowError(failure);
        }
    }
    private void RemoveList() { if (selectedList < 0) return; lists.RemoveAt(selectedList); selectedList = -1; InvalidatePlan(); RenderLists(); }
    private void RenderLists()
    {
        rebuilding = true; listChoice.Items.Clear(); foreach (var list in lists) listChoice.Items.Add(list.Name);
        listChoice.SelectedIndex = lists.Count == 0 ? -1 : Math.Clamp(selectedList, 0, lists.Count - 1); rebuilding = false; SelectList();
    }
    private void SelectList()
    {
        if (rebuilding) return; selectedList = listChoice.SelectedIndex; rebuilding = true;
        destination.Text = selectedList >= 0 ? lists[selectedList].DestinationDirectory : ""; rebuilding = false; RefreshEnabled();
    }
    private void InvalidatePlan()
    {
        if (rebuilding || plan is null) return;
        destinationTimer.Stop();
        destinationRevision++;
        plan.RevokeDestinations();
        plan = null; selection.Clear(); selectedMatch = null; details.Text = ""; RenderRows();
    }

    private void DestinationChanged()
    {
        if (rebuilding || selectedList < 0 || selectedList >= lists.Count) return;
        ClearFolderError("Organizer.Destination");
        lists[selectedList] = lists[selectedList] with { DestinationDirectory = destination.Text, RetryDestinationSuggestion = false };
        if (plan is not { } current) return;
        current.RevokeDestinations();
        destinationRevision++;
        destinationTimer.Stop();
        destinationTimer.Start();
        RefreshEnabled();
        SetProgress("Organizer.Phase.Validating");
        if (selectedMatch is { } inspected) ShowDetails(inspected);
    }

    private async Task RevalidateDestinationsAsync()
    {
        destinationTimer.Stop();
        if (disposed || plan is not { DestinationsCurrent: false } sourcePlan) return;
        if (operation is not null) { destinationTimer.Start(); return; }
        var revision = destinationRevision;
        var operationId = Guid.NewGuid();
        var targets = lists.ToArray();
        services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Validate, DiagnosticOutcome.Requested,
            OperationId: operationId, ParentOperationId: sourcePlan.Id, Counts: new(Items: sourcePlan.Matches.Count, Total: targets.Length)));
        await RunAsync(async token =>
        {
            try
            {
                var result = await services.Organizer.RevalidateDestinationsAsync(sourcePlan, targets, operationId, token);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (disposed || plan != sourcePlan || revision != destinationRevision) return;
                    token.ThrowIfCancellationRequested();
                    var inspected = selectedMatch?.Id;
                    plan = result;
                    selection.IntersectWith(result.Matches.Where(match => match.Status == OrganizerMatchStatus.Found).Select(match => match.Id));
                    selectedMatch = result.Matches.FirstOrDefault(match => match.Id == inspected);
                    RenderRows();
                    if (selectedMatch is { } current) ShowDetails(current);
                    SetProgress("Organizer.Phase.Planned", result.Matches.Count, result.Matches.Count);
                });
            }
            catch
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!disposed && plan == sourcePlan && revision == destinationRevision) RenderRows();
                });
                throw;
            }
        }, operationId);
    }

    private (OrganizerMatchStatus Status, string Reason) DisplayOutcome(OrganizerMatch match)
        => plan is { DestinationsCurrent: false } && match.SourceOutcome is { } source ? source : (match.Status, match.ReasonKey);

    private OrganizerMatch[] Filtered() => plan?.Matches.Where(match => filter.SelectedIndex <= 0 ||
        (int)DisplayOutcome(match).Status == filter.SelectedIndex - 1).ToArray() ?? [];
    private void RenderRows()
    {
        foreach (var row in visibleRows) { rows.Controls.Remove(row.Panel); row.Panel.Dispose(); } visibleRows.Clear();
        var values = Filtered(); var pages = Math.Max(1, (values.Length + DownloadOrganizerService.PageSize - 1) / DownloadOrganizerService.PageSize);
        page = Math.Clamp(page, 0, pages - 1); previous.Enabled = page > 0; next.Enabled = page + 1 < pages;
        var pageValues = values.Skip(page * DownloadOrganizerService.PageSize).Take(DownloadOrganizerService.PageSize).ToArray();
        foreach (var match in pageValues)
        {
            var panel = new Panel(); DownloadsVisual.Card(panel);
            // Rows are assembled before attaching to the live tree. Give their subtree
            // its presentation recipe now so child ParentChanged applies dashboard sizes.
            AppTypography.SetDashboardPresentation(panel, true);
            var (outcome, reason) = DisplayOutcome(match);
            var selected = new CheckBox { Checked = selection.Contains(match.Id), Enabled = plan is { DestinationsCurrent: true } && OrganizerBulkReview.CanMove(match), AccessibleAutomationId = "OrganizerSelect-" + match.Id.ToString("N"), AccessibleName = match.ListName + " — " + match.Url };
            DashboardVisual.Flat(selected); AppUi.BindBackground(selected, DownloadsVisual.Panel); AppUi.BindForeground(selected);
            // Source information comes first: an exported list name can be longer
            // than the entire row and must not hide every URL behind ellipsis.
            var title = AppUi.Heading(match.MediaPath is null ? match.Url : Path.GetFileName(match.MediaPath), 11f);
            title.AutoEllipsis = true; title.AccessibleAutomationId = "OrganizerTitle-" + match.Id.ToString("N");
            title.AccessibleName = match.Url + " — " + match.ListName;
            var state = AppUi.Muted(services.Localization["Organizer.Status." + outcome]); state.AutoEllipsis = true;
            state.AccessibleName = state.Text + " · " + services.Localization[reason];
            AppTypography.Bind(state, 10.5f);
            AppUi.BindForeground(state, outcome == OrganizerMatchStatus.Found ? AppThemeTokens.Success : outcome is OrganizerMatchStatus.Missing or OrganizerMatchStatus.AlreadyOrganized ? AppThemeTokens.TextSecondary : AppThemeTokens.Warning);
            var inspect = Button("OrganizerInspect-" + match.Id.ToString("N")); inspect.Text = services.Localization["Organizer.Details"]; ExperienceVisual.Action(inspect);
            selected.CheckedChanged += (_, _) => { if (selected.Checked) selection.Add(match.Id); else selection.Remove(match.Id); RefreshEnabled(); };
            inspect.Click += (_, _) =>
            {
                ShowDetails(match);
                body.ScrollControlIntoView(detailHeading);
            };
            var list = ResultLabel(match.ListName);
            var from = LocationLabel(match.MediaPath, includeParent: true);
            var to = LocationLabel(plan is { DestinationsCurrent: true } ? match.DestinationDirectory : null, includeParent: false);
            var size = ResultLabel(match.Files.Count > 0 ? DashboardStyle.Bytes(match.Bytes) : "—");
            panel.Controls.AddRange([selected, title, state, list, from, to, size, inspect]);
            rows.Controls.Add(panel);
            visibleRows.Add(new(panel, selected, title, state, list, from, to, size, inspect));
        }
        pageLabel.Text = $"{page + 1} / {pages}";
        // Never describe an off-page successful match beside a page of missing
        // URLs. Filter and page changes retain the inspected row only if visible.
        if (selectedMatch is null || !pageValues.Any(match => match.Id == selectedMatch.Id))
        {
            if (pageValues.FirstOrDefault() is { } first) ShowDetails(first);
            else
            {
                selectedMatch = null; details.Text = ""; candidateChoice.Items.Clear(); candidateChoice.SelectedIndex = -1;
                detailHeading.Text = services.Localization["Organizer.Details"];
            }
        }
        RefreshEnabled(); Arrange();
    }
    private void ShowDetails(OrganizerMatch match)
    {
        selectedMatch = match; var t = services.Localization;
        var (outcome, reason) = DisplayOutcome(match);
        var targetCurrent = plan is { DestinationsCurrent: true };
        detailHeading.Text = t["Organizer.Details"] + " · " + t["Organizer.Status." + outcome];
        details.Text = string.Join(Environment.NewLine, new[] { t["Organizer.Status." + outcome] + " · " + t[reason], match.Url, match.Identity,
                "", ScanSummaryText(), t["Organizer.ScanExplanation"], "", t.Get("Organizer.ListLabel", match.ListName), match.MediaPath ?? "—",
                "→ " + (targetCurrent ? match.DestinationDirectory : "—"), "" }
            .Concat(match.Files.Select(file => $"{(file.CopyOnly ? t["Organizer.CopyMetadata"] : t["Organizer.MoveFile"])}  {file.Source}\n→ {(targetCurrent ? file.Destination : "—")}\n{DashboardStyle.Bytes(file.Length)} · SHA-256 {file.Sha256}")));
        details.SelectionStart = details.SelectionEnd = 0; details.ScrollToCaret();
        candidateChoice.Items.Clear(); foreach (var candidate in match.Candidates) candidateChoice.Items.Add(candidate); candidateChoice.SelectedIndex = match.Candidates.Length > 0 ? 0 : -1; RefreshEnabled();
    }
    private string ScanSummaryText() => plan is null ? "" : services.Localization.Get("Organizer.ScanSummary",
        plan.ScannedMediaFiles, plan.IdentifiedMediaFiles, plan.UnmatchedIdentifiedMediaFiles, plan.UnidentifiedMediaFiles);
    private async Task MoveAsync(bool all = false)
    {
        if (operation is not null || plan is not { DestinationsCurrent: true } selectedPlan ||
            OrganizerBulkReview.Create(selectedPlan, all ? null : selection) is not { } review) return;
        var request = Guid.NewGuid();
        services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Preview, DiagnosticOutcome.Requested,
            OperationId: request, ParentOperationId: selectedPlan.Id, Counts: new(Items: review.Ids.Length,
                Files: review.FileCount, Bytes: review.Bytes, Context: all ? 1 : 0)));
        using var confirm = new OrganizerReviewForm(services, review);
        using var registration = RegisterDialog?.Invoke(confirm);
        if (await confirm.ShowDialog(this) != DialogResult.Yes || plan != selectedPlan || !selectedPlan.DestinationsCurrent)
        {
            services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Preview, DiagnosticOutcome.Cancelled,
                OperationId: request, ParentOperationId: selectedPlan.Id));
            return;
        }
        await RunAsync(async token =>
        {
            await services.Organizer.MoveSelectedAsync(selectedPlan, review.Ids, request, token);
            InvalidatePlan();
            await RefreshJournalsAsync(token);
            status.Text = services.Localization.Get("Organizer.MoveComplete", review.Ids.Length, review.FileCount);
        }, request);
    }
    private async Task JournalActionAsync(bool reverse)
    {
        if (journals.SelectedIndex < 0 || journals.SelectedIndex >= recent.Count) return;
        var journal = recent[journals.SelectedIndex];
        using var confirm = AppMessageBox.Confirmation(services.Localization["Organizer.Title"], services.Localization[reverse ? "Organizer.ConfirmUndo" : "Organizer.ConfirmRecovery"],
            services.Localization[reverse ? "Organizer.Undo" : "Organizer.Recover"], services.Localization["Common.Cancel"], "OrganizerConfirmJournal");
        using var registration = RegisterDialog?.Invoke(confirm);
        if (await confirm.ShowDialog(this) != DialogResult.Yes) return;
        await RunAsync(async token => { if (reverse) await services.Organizer.UndoAsync(journal.Id, token); else await services.Organizer.RecoverAsync(journal.Id, token); InvalidatePlan(); await RefreshJournalsAsync(token); });
    }
    private async Task RefreshJournalsAsync(CancellationToken token)
    {
        var values = await Task.Run(() => services.Organizer.JournalsAsync(token), token); if (disposed) return;
        recent.Clear(); recent.AddRange(values); journals.Items.Clear();
        foreach (var journal in recent) journals.Items.Add(journal.Readable
            ? $"{journal.CreatedAt.ToLocalTime():g} · {services.Localization["Organizer.Journal." + journal.State]} · {journal.EntryCount}"
            : $"{journal.Id:N} · {services.Localization["Organizer.Error.Journal"]}");
        journals.SelectedIndex = recent.Count > 0 ? 0 : -1; RefreshEnabled();
    }
    private async Task RunAsync(Func<CancellationToken, Task> action, Guid? analysisId = null)
    {
        if (operation is not null || disposed) return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        analysisOperation = analysisId;
        Interlocked.Exchange(ref latestProgress, null);
        RefreshEnabled();
        SetProgress("Organizer.Working");
        progressTimer.Start();
        var outcome = DiagnosticOutcome.Completed;
        var elapsed = Stopwatch.StartNew();
        try { await action(cancellation.Token); }
        catch (Exception error)
        {
            outcome = error is OperationCanceledException ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Failed;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (error is not OperationCanceledException) services.Organizer.LogFailure("UI", error, analysisId);
                ShowError(error);
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (disposed) return;
                if (analysisId is null) RenderProgress();
                progressTimer.Stop();
                progress.IsIndeterminate = false;
                analysisOperation = null;
                operation = null;
                if (status.Text == services.Localization["Organizer.Working"])
                {
                    if (outcome == DiagnosticOutcome.Completed && plan is { DestinationsCurrent: true } ready)
                        SetProgress("Organizer.Phase.Planned", ready.Matches.Count, ready.Matches.Count);
                    else status.Text = "";
                }
                services.Organizer.SetPaused(false);
                RefreshEnabled();
                Localize();
                if (analysisId is { } id)
                    services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Preview, outcome,
                        outcome == DiagnosticOutcome.Failed ? DiagnosticLevel.Warn : DiagnosticLevel.Info, id,
                        DurationMs: elapsed.ElapsedMilliseconds, Counts: new(Items: plan?.Matches.Count)));
                if (closeRequested) Close();
            });
        }
    }
    private void ShowError(Exception error)
    {
        if (disposed) return;
        Interlocked.Exchange(ref latestProgress, null);
        progress.IsIndeterminate = false;
        progress.Value = 0;
        var text = services.Localization;
        var reason = error is OperationCanceledException && analysisOperation is not null
            ? text["Downloads.AnalysisCancelled"] : text[DownloadOrganizerService.SafeError(error)];
        invalidFolderField = (error as OrganizerPathException)?.ContextKey;
        if (error is OrganizerPathException pathError)
        {
            var context = text[pathError.ContextKey];
            if (pathError.ListName is { } list) context += " · " + text.Get("Organizer.ListLabel", list);
            status.Text = context + Environment.NewLine + reason;
        }
        else status.Text = reason;
    }

    private void ClearFolderError(string field)
    {
        if (invalidFolderField != field) return;
        invalidFolderField = null;
        status.Text = "";
    }

    private void ProgressChanged(object? sender, OrganizerProgress value) => Interlocked.Exchange(ref latestProgress, value);

    private void RenderProgress()
    {
        if (Interlocked.Exchange(ref latestProgress, null) is { } current && current.OperationId == analysisOperation)
            SetProgress(current.Phase, current.CompletedFiles, current.TotalFiles, current.CompletedBytes, current.TotalBytes, current.CurrentName);
        if (progress.IsIndeterminate && AppearancePresentation.Current.Global.Animations) progress.Invalidate();
    }

    private void SetProgress(string phase, int completed = 0, int total = 0, long bytes = 0, long totalBytes = 0, string? name = null)
    {
        invalidFolderField = null;
        if (phase == "Organizer.Phase.Planned") Interlocked.Exchange(ref latestProgress, null);
        progress.IsIndeterminate = total <= 0 && totalBytes <= 0 && phase != "Organizer.Phase.Planned";
        progress.Value = totalBytes > 0 ? (int)Math.Clamp(bytes * 1000d / totalBytes, 0, 1000)
            : total > 0 ? (int)Math.Clamp(completed * 1000d / total, 0, 1000) : 0;
        status.Text = services.Localization[phase] + (total > 0 ? $" · {completed} / {total}" : completed > 0 ? $" · {completed}" : "") +
            (totalBytes > 0 ? $" · {DashboardStyle.Bytes(bytes)} / {DashboardStyle.Bytes(totalBytes)}" : "") +
            (name is null ? "" : " · " + name);
    }
    private void RefreshEnabled()
    {
        var idle = operation is null;
        summary.Text = services.Localization.Get("Organizer.Summary", plan?.Matches.Count ?? 0, plan?.Matches.Count(match => match.Status == OrganizerMatchStatus.Found) ?? 0, selection.Count,
            DashboardStyle.Bytes(plan?.Matches.Sum(match => match.Bytes) ?? 0));
        scanSummary.Text = ScanSummaryText(); scanSummary.Visible = plan is not null;
        setup.Enabled = filter.Enabled = rows.Enabled = idle;
        selectPage.Enabled = idle && plan is { DestinationsCurrent: true };
        move.Enabled = idle && plan is { DestinationsCurrent: true } && selection.Count > 0; pause.Enabled = cancel.Enabled = !idle;
        remove.Enabled = destination.Enabled = browseDestination.Enabled = idle && selectedList >= 0; planButton.Enabled = idle && lists.Count > 0;
        resolve.Enabled = idle && plan is { DestinationsCurrent: true } &&
            selectedMatch is { Candidates.Length: > 0, Status: OrganizerMatchStatus.Ambiguous or OrganizerMatchStatus.Conflict };
        refreshJournals.Enabled = journals.Enabled = idle;
        var current = journals.SelectedIndex >= 0 && journals.SelectedIndex < recent.Count ? recent[journals.SelectedIndex] : null;
        recover.Enabled = idle && current is not null && current.State is not (OrganizerJournalState.Completed or OrganizerJournalState.Undone);
        recoverBatch.Enabled = idle;
        undo.Enabled = idle && current is { State: OrganizerJournalState.Completed, IsRelink: false };
        RefreshWorkspace(idle);
    }
    private void Localize()
    {
        var t = services.Localization; Text = t["Organizer.Title"]; description.Text = t["Organizer.Description"];
        add.Text = t["Organizer.AddLists"]; remove.Text = t["Organizer.RemoveList"]; sourceLabel.Text = source.AccessibleName = t["Organizer.Source"];
        destinationLabel.Text = destination.AccessibleName = t["Organizer.Destination"]; browseSource.Text = browseDestination.Text = t["Organizer.Browse"];
        recursive.Text = t["Organizer.Recursive"]; requireJson.Text = t["Organizer.RequireJson"]; planButton.Text = t["Organizer.Plan"]; selectPage.Text = t["Organizer.SelectPage"];
        previous.Text = "‹"; next.Text = "›"; previous.AccessibleName = t["Organizer.Previous"]; next.AccessibleName = t["Organizer.Next"];
        move.Text = t["Organizer.Move"]; pause.Text = t[services.Organizer.IsPaused ? "Organizer.Resume" : "Organizer.Pause"]; cancel.Text = t["Common.Cancel"]; close.Text = t["Common.Close"];
        resolve.Text = t["Organizer.Resolve"]; detailHeading.Text = t["Organizer.Details"] + (selectedMatch is null ? "" : " · " + t["Organizer.Status." + DisplayOutcome(selectedMatch).Status]); journalLabel.Text = t["Organizer.Journals"]; refreshJournals.Text = t["Organizer.Refresh"]; recover.Text = t["Organizer.Recover"]; undo.Text = t["Organizer.Undo"];
        recoverBatch.Text = t["Organizer.Recovery.ReviewAll"];
        rebuilding = true; var selected = filter.SelectedIndex; filter.Items.Clear(); filter.Items.Add(t["Organizer.All"]); foreach (var value in Enum.GetValues<OrganizerMatchStatus>()) filter.Items.Add(t["Organizer.Status." + value]); filter.SelectedIndex = Math.Max(0, selected); rebuilding = false;
        LocalizeWorkspace();
        Arrange();
    }
    private void LanguageChanged(object? sender, EventArgs args) => Application.RunOnUIThread(() => { if (!disposed) { Localize(); RenderRows(); if (selectedMatch is not null) ShowDetails(selectedMatch); } });
    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Shutdown, DiagnosticOutcome.Completed));
            disposed = true;
            operation?.Cancel();
            progressTimer.Dispose();
            destinationTimer.Dispose();
            services.Organizer.ProgressChanged -= ProgressChanged;
            services.Localization.LanguageChanged -= LanguageChanged;
        }
        base.Dispose(disposing);
    }
}
