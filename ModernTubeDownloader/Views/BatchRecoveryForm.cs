using System.Diagnostics;
using ModernFormsNext;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>Both Batch hosts use the same recovery actions and the canonical session store.</summary>
internal sealed class BatchRecoveryForm : Form
{
    private readonly AppServices services;
    private const int PageSize = 25;
    private readonly ReviewTable sessions;
    private readonly Label page = AppUi.Muted(), problem = AppUi.Heading("", 11);
    private readonly Button previous = ActionButton("Previous"), next = ActionButton("Next"), technical = ActionButton("Technical");
    private int pageIndex;
    private readonly Label summary = AppUi.Muted(), status = AppUi.Muted();
    private readonly TextBox details = new AppThemeTextBox
    {
        MultiLine = true, TextAlign = ContentAlignment.TopLeft, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleAutomationId = "BatchRecoveryDetails"
    };
    private readonly Button refresh = ActionButton("Refresh"), repair = ActionButton("Repair"), export = ActionButton("Export"),
        resume = ActionButton("Continue"), location = ActionButton("Location"), inspect = ActionButton("Diagnostics"),
        close = ActionButton("Close");
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel actions = new() { WrapContents = true };
    private BatchRecoveryResult[] results = [];
    private CancellationTokenSource? operation;
    private FailureEvidence? actionFailure;
    private bool disposing;
    public Guid? SelectedSession { get; private set; }

    private static Button ActionButton(string action) => new DashboardButton { AccessibleAutomationId = "BatchRecovery" + action };

    public BatchRecoveryForm(AppServices services)
    {
        this.services = services;
        Text = TextFor("Recovery");
        Size = new(840, 518);
        MinimumSize = new(680, 500);
        surface.AutoScroll = true;
        AccessibilityObject.AutomationId = "BatchRecoveryWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(actions);
        sessions = new ReviewTable("BatchRecoverySessions", TextFor("Recovery"), TextFor("Recovery"),
            services.Localization["Organizer.Column.Status"], Message("Available"), Message("Recoverable"), Message("ReviewCount"));
        sessions.SizeChanged += (_, _) => sessions.FitColumns(0, 0, 180, 90, 110, 110);
        problem.Multiline = true;
        problem.AutoEllipsis = true;
        details.Visible = false;
        foreach (var (button, label) in new[] { (previous, "Batch.Previous"), (next, "Batch.Next"), (technical, "Common.Details") })
        {
            button.Text = services.Localization[label];
            AppUi.Secondary(button);
        }
        page.TextAlign = ContentAlignment.MiddleCenter;
        previous.Click += (_, _) => { pageIndex--; PresentPage(); };
        next.Click += (_, _) => { pageIndex++; PresentPage(); };
        technical.Click += (_, _) => { details.Visible = !details.Visible; Arrange(); };
        AppUi.Input(details);
        AppTypography.Bind(details, 11f);
        AppTypography.Bind(summary, 11f);
        summary.AccessibleAutomationId = "BatchRecoverySummary";
        status.AccessibleAutomationId = "BatchRecoveryStatus";
        summary.Multiline = status.Multiline = true;
        foreach (var (button, key) in new[] { (refresh, "Refresh"), (repair, "Repair"), (export, "Export"),
            (resume, "Continue"), (location, "Location") })
        {
            button.Text = TextFor("Recovery." + key);
            AppUi.Secondary(button);
            actions.Controls.Add(button);
        }
        AppUi.Secondary(close);
        AppUi.Secondary(inspect);
        inspect.Text = services.Localization["Diagnostics.Center.Title"];
        actions.Controls.AddRange([inspect, close]);
        surface.Controls.AddRange([summary, sessions, previous, page, next, problem, technical, details, status, actions]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        sessions.SelectionChanged += (_, _) => UpdateSelection();
        refresh.Click += async (_, _) => await ScanAsync();
        repair.Click += async (_, _) =>
        {
            if (Current is not { SessionId: { } id } || !Allows(BatchRecoveryActions.Repair)) return;
            await RunAsync(async token =>
            {
                var result = await services.Batch.RepairAsync(id, token);
                if (disposing) return;
                Replace(result);
                status.Text = Message(result.Reason == BatchRecoveryReason.None || result.Actions.HasFlag(BatchRecoveryActions.Continue)
                    ? "Verified" : "Review");
            });
        };
        export.Click += async (_, _) =>
        {
            if (Current is not { SessionId: { } id } || !Allows(BatchRecoveryActions.Export)) return;
            await RunAsync(async token =>
            {
                var picker = new SaveFileDialog { FileName = $"batch-recovery-{id:N}.jsonl", DefaultExtension = "jsonl" };
                picker.AddFilter("JSON Lines", "*.jsonl");
                if (await picker.ShowDialog(this) != DialogResult.OK) return;
                var result = await services.Batch.ExportRecoveryAsync(id, picker.FileName, token);
                if (disposing) return;
                Replace(result);
                status.Text = Message(result.Actions.HasFlag(BatchRecoveryActions.Export) ? "Exported" : "Review");
            });
        };
        location.Click += (_, _) =>
        {
            if (Current is not { SessionId: { } id } || !Allows(BatchRecoveryActions.OpenLocation)) return;
            try { Process.Start(new ProcessStartInfo(services.Batch.RecoveryLocation(id)) { UseShellExecute = true }); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || BatchSessionStore.IsStorageError(error))
            { status.Text = Message("Review"); }
        };
        resume.Click += (_, _) =>
        {
            if (Current is not { SessionId: { } id } || !Allows(BatchRecoveryActions.Continue)) return;
            SelectedSession = id;
            Close();
        };
        inspect.Click += async (_, _) =>
        {
            if (operation is null && (actionFailure ?? Current?.Evidence) is { } evidence)
                await DiagnosticsCenterForm.OpenContextAsync(services, this, evidence);
        };
        close.Click += (_, _) => { if (operation is { } active) active.Cancel(); else Close(); };
        Shown += async (_, _) => await ScanAsync();
        Arrange();
        UpdateSelection();
    }

    private string TextFor(string key) => services.Localization["Batch." + key];
    private string Message(string key) => TextFor("Recovery." + key);
    private bool Allows(BatchRecoveryActions action) => Current?.Actions.HasFlag(action) == true;
    private BatchRecoveryResult? Current => sessions.SelectedRowIndex >= 0 &&
        pageIndex * PageSize + sessions.SelectedRowIndex is var index && index < results.Length ? results[index] : null;

    private Task ScanAsync() => RunAsync(async token =>
    {
        var selected = Current?.SessionId;
        status.Text = Message("Scanning");
        // Coalesce progress across large collections. Posting every row would
        // outlive cancellation and can starve the window's event loop.
        var progress = new Progress<BatchRecoveryProgress>(value =>
        {
            if (!disposing && !token.IsCancellationRequested && operation?.Token == token)
                status.Text = services.Localization.Get("Batch.Recovery.Progress", value.Completed, value.Total);
        });
        var found = await services.Batch.ScanRecoveryAsync(new ScanProgress(progress), token);
        token.ThrowIfCancellationRequested();
        SetResults(found, selected);
        status.Text = "";
    });

    private sealed class ScanProgress(IProgress<BatchRecoveryProgress> progress) : IProgress<BatchRecoveryProgress>
    {
        private long lastUpdate;
        public void Report(BatchRecoveryProgress value)
        {
            var now = Environment.TickCount64;
            if (value.Completed != 0 && value.Completed != value.Total && now - lastUpdate < 100) return;
            lastUpdate = now;
            progress.Report(value);
        }
    }

    private void Replace(BatchRecoveryResult result)
        => SetResults(results.Select(value => value.SessionId == result.SessionId ? result : value), result.SessionId);

    private void SetResults(IEnumerable<BatchRecoveryResult> found, Guid? selected)
    {
        results = found.OrderBy(value => value.State == BatchRecoveryState.Healthy)
            .ThenBy(value => value.SessionId).ToArray();
        var matching = selected is { } id ? Array.FindIndex(results, value => value.SessionId == id) : -1;
        pageIndex = matching < 0 ? 0 : matching / PageSize;
        PresentPage(matching < 0 ? 0 : matching % PageSize);
        var healthy = results.Count(value => value.State == BatchRecoveryState.Healthy);
        summary.Text = services.Localization.Get("Batch.Recovery.Summary", healthy, results.Count(result => result.RequiresAttention));
    }

    private void PresentPage(int selected = 0)
    {
        sessions.Rows.Clear();
        foreach (var result in results.Skip(pageIndex * PageSize).Take(PageSize))
        {
            var name = string.IsNullOrWhiteSpace(result.DisplayName) ? result.SessionId?.ToString("N")[..8] ?? "—" : result.DisplayName;
            sessions.Rows.Add(name, Message("State." + result.State), Math.Max(result.ExportableRows, result.VerifiedRows).ToString("N0", services.Localization.Culture),
                ((result.Actions & (BatchRecoveryActions.Repair | BatchRecoveryActions.Continue)) != 0 ? result.VerifiedRows : 0)
                    .ToString("N0", services.Localization.Culture), result.RowsToReview?.ToString("N0", services.Localization.Culture) ?? "—");
        }
        sessions.SelectedRowIndex = sessions.Rows.Count == 0 ? -1 : selected;
        page.Text = $"{pageIndex + 1} / {Math.Max(1, (results.Length + PageSize - 1) / PageSize)}";
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var selected = Current;
        problem.Text = selected is { } result ? Message("Reason." + result.Reason) : "";
        details.Text = selected is null ? "" : services.Localization.Get("Batch.Recovery.Diagnostic",
            selected.SessionId?.ToString("N") ?? "—", selected.SchemaVersion?.ToString() ?? "—", (int)selected.Reason);
        technical.Enabled = selected is not null;
        if (selected is null) details.Visible = false;
        var idle = operation is null;
        refresh.Enabled = idle;
        sessions.Enabled = idle && results.Length > 0;
        previous.Enabled = idle && pageIndex > 0;
        next.Enabled = idle && (pageIndex + 1) * PageSize < results.Length;
        repair.Visible = Allows(BatchRecoveryActions.Repair);
        export.Visible = Allows(BatchRecoveryActions.Export);
        resume.Visible = Allows(BatchRecoveryActions.Continue);
        location.Visible = Allows(BatchRecoveryActions.OpenLocation);
        inspect.Visible = actionFailure is not null || Current?.Evidence is not null;
        inspect.Enabled = idle && inspect.Visible;
        foreach (var button in new[] { repair, export, resume, location }) button.Enabled = idle && button.Visible;
        close.Text = services.Localization[idle ? "Common.Close" : "Batch.Cancel"];
        Arrange();
    }

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (disposing || operation is not null) return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        actionFailure = null;
        status.Text = "";
        UpdateSelection();
        try { await work(cancellation.Token); }
        catch (OperationCanceledException) { if (!disposing) status.Text = Message("Cancelled"); }
        catch (Exception error) when (BatchSessionStore.IsStorageError(error) || error is InvalidOperationException)
        {
            if (!disposing)
            {
                var key = error is InvalidOperationException ? "Batch.Error.Busy" :
                    "Batch.Recovery.Reason." + BatchSessionStore.ErrorReason(error);
                status.Text = services.Localization[key];
                var evidence = error.Data[typeof(FailureEvidence)] as FailureEvidence;
                actionFailure = evidence is null ? new(DiagnosticModule.Batch, DiagnosticStage.Recover, null, MessageKey: key)
                    : evidence with { MessageKey = key };
            }
        }
        finally
        {
            operation = null;
            if (!disposing) UpdateSelection();
        }
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.ClientSize.Width - 40);
        var height = AppTypography.TextHeight(37);
        var buttonWidth = Math.Min(width, AppTypography.TextHeight(180));
        var slots = Math.Max(1, width / (buttonWidth + 8));
        var actionHeight = (int)Math.Ceiling(actions.Controls.Cast<Control>().Count(control => control.Visible) / (double)slots) * (height + 8);
        foreach (var button in actions.Controls.Cast<Control>())
        {
            button.Size = new(buttonWidth, height);
            button.Margin = new Padding(0, 0, 8, 8);
        }
        var origin = surface.DisplayRectangle.Location;
        var problemHeight = Math.Min(2 * height, DashboardVisual.LabelHeight(problem, width, 2));
        var detailsHeight = details.Visible ? height * 2 : 0;
        var footerTop = Math.Max(surface.ClientSize.Height - actionHeight - 14, height * 6 + problemHeight + detailsHeight + 50);
        actions.SetBounds(20, origin.Y + footerTop, width, actionHeight);
        status.SetBounds(20, actions.Top - height - 6, width, height);
        summary.SetBounds(20, origin.Y + 14, width, height);
        var gridHeight = Math.Max(height * 2, status.Top - summary.Bottom - height * 2 - problemHeight - detailsHeight - 24);
        sessions.SetBounds(20, summary.Bottom + 4, width, gridHeight);
        var pageWidth = Math.Min(width / 3, Math.Max(DashboardVisual.ActionWidth(previous), DashboardVisual.ActionWidth(next)));
        previous.SetBounds(20, sessions.Bottom + 3, pageWidth, height);
        next.SetBounds(20 + width - pageWidth, previous.Top, pageWidth, height);
        page.SetBounds(previous.Right, previous.Top, Math.Max(1, next.Left - previous.Right), height);
        problem.SetBounds(20, next.Bottom + 4, width, problemHeight);
        technical.SetBounds(20, problem.Bottom + 4, Math.Min(width, DashboardVisual.ActionWidth(technical)), height);
        details.SetBounds(20, technical.Bottom + 4, width, detailsHeight);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.disposing = true;
            operation?.Cancel();
        }
        base.Dispose(disposing);
    }
}
