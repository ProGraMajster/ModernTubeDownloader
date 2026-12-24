using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>Local thumbnail maintenance. The cache owner alone inventories and removes entries.</summary>
internal sealed class DiskMaintenanceForm : Form
{
    private readonly AppServices services;
    private readonly LocalizationService text;
    private readonly Panel surface = new() { Dock = DockStyle.Fill }, footer = new();
    private readonly ExperienceScrollPanel content = new() { AutoScroll = true };
    private readonly Label caption = AppUi.Heading("", 12), policy = AppUi.Muted(), sizes = AppUi.Muted();
    private readonly Label eligible = AppUi.Heading("", 11), summary = AppUi.Muted(), status = AppUi.Muted();
    private readonly NumericUpDown budget = new()
    {
        Minimum = 0, Maximum = AppSettings.MaximumThumbnailDiskBudgetMiB, AccessibleAutomationId = "MaintenanceBudget"
    };
    private readonly Button save = new DashboardButton { AccessibleAutomationId = "MaintenanceSave" };
    private readonly Button review = new DashboardButton { AccessibleAutomationId = "MaintenanceReview" };
    private readonly Button remove = new DashboardButton { AccessibleAutomationId = "MaintenanceRemove" };
    private readonly Button cancel = new DashboardButton { AccessibleAutomationId = "MaintenanceCancel" };
    private readonly Button close = new DashboardButton { AccessibleAutomationId = "MaintenanceClose" };
    private CancellationTokenSource? active;
    private ThumbnailRetentionReview? plan;
    private int revision;
    private bool closed, arranging;
    internal Func<Form, IDisposable?>? RegisterDialog { get; init; }
    internal Func<MessageBoxForm, Task<DialogResult>>? Confirm { get; set; }

    internal DiskMaintenanceForm(AppServices services)
    {
        this.services = services;
        text = services.Localization;
        Text = text["Maintenance.Title"];
        AccessibilityObject.AutomationId = "DiskMaintenanceWindow";
        Size = new(800, 570);
        MinimumSize = new(570, 460);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        ExperienceVisual.Surface(surface);
        ExperienceVisual.Surface(content);
        AppUi.BindGradient(footer, DownloadsVisual.Panel, DownloadsVisual.PanelEnd);
        foreach (var label in new[] { caption, policy, sizes, eligible, summary, status }) label.Multiline = true;
        sizes.AccessibleAutomationId = "MaintenanceSizes";
        eligible.AccessibleAutomationId = "MaintenanceEligible";
        summary.AccessibleAutomationId = "MaintenanceSummary";
        status.AccessibleAutomationId = "MaintenanceStatus";
        caption.Text = budget.AccessibleName = text["Maintenance.Budget"];
        policy.Text = text["Maintenance.Policy"];
        AppUi.Input(budget);
        budget.Value = services.Settings.Current.ThumbnailDiskBudgetMiB;
        budget.ValueChanged += (_, _) =>
        {
            if (closed) return;
            revision++;
            ClearReview();
            UpdateActions();
        };
        save.Text = text["Settings.Save"];
        review.Text = text["ExpertCache.Review"];
        remove.Text = text["Maintenance.Remove"];
        cancel.Text = text["Common.Cancel"];
        close.Text = text["Common.Close"];
        foreach (var button in new[] { save, review, remove, cancel, close }) ExperienceVisual.Action(button, button == review);
        save.Click += async (_, _) => await RunAsync(SaveBudgetAsync);
        review.Click += async (_, _) => await RunAsync(ReviewAsync);
        remove.Click += async (_, _) =>
        {
            if (plan is { } approved) await RunAsync(token => ConfirmRemovalAsync(approved, token));
        };
        cancel.Click += (_, _) => active?.Cancel();
        close.Click += (_, _) => Close();
        content.Controls.AddRange([caption, budget, save, policy, sizes, eligible, summary, status]);
        footer.Controls.AddRange([review, remove, cancel, close]);
        surface.Controls.AddRange([content, footer]);
        Controls.Add(surface);
        AppTypography.RegisterLayout(surface, Arrange);
        surface.SizeChanged += (_, _) => Arrange();
        content.ViewportChanged += (_, _) => Arrange();
        Closed += (_, _) => Stop();
        if (services.Settings.LoadFailed) status.Text = text["Maintenance.Failed"];
        UpdateActions();
    }

    private bool CurrentBudget => !services.Settings.LoadFailed &&
        budget.Value == services.Settings.Current.ThumbnailDiskBudgetMiB;

    private bool Matches(ThumbnailRetentionReview review) => CurrentBudget &&
        review.Stats.BudgetBytes == (long)budget.Value * 1024 * 1024;

    private void ClearReview()
    {
        plan = null;
        sizes.Text = eligible.Text = summary.Text = status.Text = "";
    }

    private void UpdateActions()
    {
        var idle = active is null;
        budget.Enabled = idle && !services.Settings.LoadFailed;
        save.Enabled = budget.Enabled && !CurrentBudget;
        review.Enabled = idle && CurrentBudget;
        remove.Enabled = idle && plan is { Stats.CandidateCount: > 0 } approved && Matches(approved);
        cancel.Enabled = !idle;
        Arrange();
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation)
    {
        if (active is not null || closed) return;
        using var request = new CancellationTokenSource();
        active = request;
        // Consume any approval before opening a modal or yielding to another event.
        ClearReview();
        UpdateActions();
        try { await operation(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closed) status.Text = text["Maintenance.Cancelled"];
        }
        catch (Exception)
        {
            // I/O exception messages can contain private paths. Only show a localizable outcome.
            if (!closed) status.Text = text["Maintenance.Failed"];
        }
        finally
        {
            active = null;
            if (!closed) UpdateActions();
        }
    }

    private async Task SaveBudgetAsync(CancellationToken token)
    {
        var settings = services.Settings.Current;
        var previous = settings.ThumbnailDiskBudgetMiB;
        var requested = (int)budget.Value;
        if (services.Settings.LoadFailed || requested == previous) return;
        settings.ThumbnailDiskBudgetMiB = requested;
        try { await services.Settings.SaveAsync(token); }
        catch
        {
            if (ReferenceEquals(settings, services.Settings.Current) && settings.ThumbnailDiskBudgetMiB == requested)
                settings.ThumbnailDiskBudgetMiB = previous;
            throw;
        }
        if (!closed) status.Text = text[CurrentBudget ? "Settings.Saved" : "Maintenance.Failed"];
    }

    private async Task ReviewAsync(CancellationToken token)
    {
        if (!CurrentBudget) return;
        var before = revision;
        var result = await services.Thumbnails.InspectDiskAsync(token);
        token.ThrowIfCancellationRequested();
        if (closed || before != revision || !Matches(result)) return;
        Display(result.Stats, applied: false);
        if (result.Stats.CandidateCount > 0) plan = result;
    }

    private async Task ConfirmRemovalAsync(ThumbnailRetentionReview approved, CancellationToken token)
    {
        if (!Matches(approved) || approved.Stats.CandidateCount == 0) return;
        var before = revision;
        using var prompt = AppMessageBox.Confirmation(Text,
            text.Get("Maintenance.Confirm", approved.Stats.CandidateCount, approved.Stats.CandidateBytes),
            text["Maintenance.Remove"], text["Common.Cancel"], "MaintenanceConsent");
        using var registration = RegisterDialog?.Invoke(prompt);
        var choice = await (Confirm?.Invoke(prompt) ?? prompt.ShowDialog(this));
        token.ThrowIfCancellationRequested();
        if (closed) return;
        if (choice != DialogResult.Yes || before != revision || !Matches(approved))
        {
            status.Text = text["Maintenance.Cancelled"];
            return;
        }
        var result = await services.Thumbnails.ApplyRetentionAsync(approved, token);
        if (!closed) Display(result, applied: true);
    }

    private void Display(ThumbnailRetentionStats stats, bool applied)
    {
        sizes.Text = text.Get("Maintenance.Sizes", stats.StoredCount, stats.StoredBytes,
            stats.NotificationCount, stats.NotificationBytes, stats.UnmanagedCount, stats.UnmanagedBytes);
        eligible.Text = applied ? "" : text.Get("Maintenance.Eligible", stats.CandidateCount, stats.CandidateBytes);
        summary.Text = text.Get("Maintenance.Summary", text[stats.Complete ? "Maintenance.Complete" : "Maintenance.Partial"],
            stats.Elapsed.TotalMilliseconds, stats.SkippedCount);
        status.Text = applied ? text.Get("ExpertCache.Cleared", stats.ReclaimedCount, stats.ReclaimedBytes) : "";
    }

    private void Arrange()
    {
        if (closed || arranging) return;
        arranging = true;
        try
        {
            var available = Math.Max(1, surface.ClientSize.Width - 32);
            var line = AppTypography.TextHeight(36);
            var x = 16;
            var y = 12;
            foreach (var button in new[] { review, remove, cancel, close })
            {
                var width = Math.Min(available, DashboardVisual.ActionWidth(button));
                if (x > 16 && x + width > 16 + available) { x = 16; y += line + 8; }
                button.SetBounds(x, y, width, line);
                x += width + 8;
            }
            var footerHeight = y + line + 12;
            footer.SetBounds(0, Math.Max(0, surface.ClientSize.Height - footerHeight), surface.ClientSize.Width, footerHeight);
            content.SetBounds(0, 0, surface.ClientSize.Width, footer.Top);
            for (var pass = 0; pass < 3; pass++)
            {
                var viewport = content.DisplayRectangle;
                var left = viewport.X + 16;
                var width = Math.Max(1, viewport.Width - 32);
                caption.SetBounds(left, viewport.Y + 14, width, DashboardVisual.LabelHeight(caption, width, 4));
                var numberWidth = Math.Min(width, AppTypography.TextHeight(125));
                var saveWidth = Math.Min(width, DashboardVisual.ActionWidth(save));
                budget.SetBounds(left, caption.Bottom + 8, numberWidth, line);
                var stack = numberWidth + 10 + saveWidth > width;
                save.SetBounds(stack ? left : budget.Right + 10, stack ? budget.Bottom + 8 : budget.Top, saveWidth, line);
                var top = save.Bottom + 12;
                foreach (var label in new[] { policy, sizes, eligible, summary, status })
                {
                    if (label.Text.Length == 0) { label.SetBounds(left, top, width, 0); continue; }
                    label.SetBounds(left, top, width, DashboardVisual.LabelHeight(label, width, 20));
                    top = label.Bottom + 12;
                }
                if (content.DisplayRectangle == viewport) break;
            }
        }
        finally { arranging = false; }
    }

    private void Stop()
    {
        if (closed) return;
        closed = true;
        plan = null;
        active?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
    }
}
