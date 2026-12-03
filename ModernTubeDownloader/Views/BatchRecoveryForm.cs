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
    private readonly ComboBox sessions = new() { AccessibleAutomationId = "BatchRecoverySessions" };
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
        AccessibilityObject.AutomationId = "BatchRecoveryWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(actions);
        AppUi.Input(sessions);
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
        surface.Controls.AddRange([summary, sessions, details, status, actions]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        sessions.SelectedIndexChanged += (_, _) => UpdateSelection();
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
    private BatchRecoveryResult? Current => sessions.SelectedIndex is var index && index >= 0 && index < results.Length ? results[index] : null;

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
        sessions.Items.Clear();
        foreach (var result in results)
        {
            var name = string.IsNullOrWhiteSpace(result.DisplayName) ? "" : result.DisplayName + " · ";
            sessions.Items.Add($"{name}{result.SessionId?.ToString("N")[..12] ?? "—"} · {Message("State." + result.State)}");
        }
        var matching = selected is { } id ? Array.FindIndex(results, value => value.SessionId == id) : -1;
        if (results.Length > 0) sessions.SelectedIndex = Math.Max(0, matching);
        var healthy = results.Count(value => value.State == BatchRecoveryState.Healthy);
        summary.Text = services.Localization.Get("Batch.Recovery.Summary", healthy, results.Length - healthy);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        details.Text = Current is { } result ? string.Join(Environment.NewLine,
            Message("State." + result.State),
            Message("Reason." + result.Reason),
            services.Localization.Get("Batch.Recovery.Rows", result.VerifiedRows, result.ExportableRows, result.RowsToReview?.ToString() ?? "—"),
            "",
            services.Localization.Get("Batch.Recovery.Diagnostic", result.SessionId?.ToString("N") ?? "—",
                result.SchemaVersion?.ToString() ?? "—", (int)result.Reason)) : "";
        var idle = operation is null;
        refresh.Enabled = idle;
        sessions.Enabled = idle && results.Length > 0;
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
        actions.SetBounds(20, surface.ClientSize.Height - actionHeight - 14, width, actionHeight);
        status.SetBounds(20, actions.Top - height - 6, width, height);
        summary.SetBounds(20, 14, width, height);
        sessions.SetBounds(20, summary.Bottom + 8, width, height);
        details.SetBounds(20, sessions.Bottom + 8, width, Math.Max(48, status.Top - sessions.Bottom - 16));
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
