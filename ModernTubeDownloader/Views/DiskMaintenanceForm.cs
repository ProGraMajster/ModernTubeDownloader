using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>Shared disk inventory. Every action consumes the exact plan returned by the owners.</summary>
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
    private readonly DiskSpaceService disk;
    private readonly Dictionary<DiskCategory, (CheckBox Choice, Label Details)> inventory = [];
    private readonly Label totals = AppUi.Muted();
    private DiskSpaceReview? plan;
    private int revision;
    private bool closed, arranging;
    internal Func<Form, IDisposable?>? RegisterDialog { get; init; }
    internal Func<MessageBoxForm, Task<DialogResult>>? Confirm { get; set; }

    internal DiskMaintenanceForm(AppServices services)
    {
        this.services = services;
        disk = new(services);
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
        caption.Text = budget.AccessibleName = text["Diagnostics.Center.Thumbnail"] + " · " + text["Maintenance.Budget"];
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
            if (plan is not { } approved) return;
            var selection = Selected(approved);
            await RunAsync(token => ConfirmRemovalAsync(approved, selection, token));
        };
        cancel.Click += (_, _) => active?.Cancel();
        close.Click += (_, _) => Close();
        totals.AccessibleAutomationId = "MaintenanceTotal";
        totals.Multiline = true;
        totals.Text = text["ExpertCache.Review"] + "\n" + string.Join(" · ", Enum.GetValues<DiskCategory>().Select(Category));
        content.Controls.AddRange([caption, budget, save, policy, sizes, eligible, summary, status, totals]);
        foreach (var category in Enum.GetValues<DiskCategory>())
        {
            var box = new CheckBox { Text = Category(category), AccessibleAutomationId = "Disk" + category, Visible = false };
            AppUi.BindForeground(box);
            box.GotFocus += (_, _) => content.ScrollControlIntoView(box);
            box.CheckedChanged += (_, _) => { if (plan is not null) UpdateActions(); };
            var details = AppUi.Muted();
            details.Multiline = true;
            details.AccessibleAutomationId = "DiskDetails" + category;
            inventory.Add(category, (box, details));
            content.Controls.AddRange([box, details]);
        }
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

    private bool Matches(DiskSpaceReview review) => CurrentBudget &&
        (review.ThumbnailStats is null || review.BudgetBytes == (long)budget.Value * 1024 * 1024);

    private string Category(DiskCategory category) => text[category switch
    {
        DiskCategory.Thumbnails => "Diagnostics.Center.Thumbnail",
        DiskCategory.Notifications => "Notification.SettingsTitle",
        DiskCategory.Tools => "Tools.Storage.Title",
        DiskCategory.Cache => "Data.Cache",
        DiskCategory.Logs => "Diagnostics.Center.Logs",
        DiskCategory.Diagnostics => "Settings.Category.Diagnostics",
        DiskCategory.Backups => "Data.Backup",
        DiskCategory.Staging => "Settings.TemporaryDirectory",
        _ => "Data.Unfinished"
    }];

    private string Reason(DiskReason reason) => text[reason switch
    {
        DiskReason.Ready => "Tools.Storage.Reason.Eligible",
        DiskReason.Protected => "Data.Protected",
        DiskReason.OverBudget => "Data.Over",
        DiskReason.Partial => "Maintenance.Partial",
        DiskReason.Busy => "Tools.Storage.Reason.InUse",
        DiskReason.Changed => "Tools.Storage.Reason.Unsafe",
        DiskReason.Unavailable => "ExpertCache.Entry.Unavailable",
        DiskReason.Cancelled => "Status.Cancelled",
        _ => "Tools.Storage.Reason.Unrecognized"
    }];

    private DiskSpaceRow[] Selected(DiskSpaceReview review) => review.Rows.Where(row =>
        row.CandidateCount > 0 && inventory[row.Category].Choice.Checked).ToArray();

    private void ClearReview()
    {
        plan = null;
        sizes.Text = eligible.Text = summary.Text = status.Text = totals.Text = "";
        foreach (var (choice, details) in inventory.Values)
        {
            choice.Visible = choice.Checked = false;
            details.Text = "";
        }
    }

    private void UpdateActions()
    {
        var idle = active is null;
        budget.Enabled = idle && !services.Settings.LoadFailed;
        save.Enabled = budget.Enabled && !CurrentBudget;
        review.Enabled = idle && CurrentBudget;
        remove.Enabled = idle && plan is { } approved && Matches(approved) && Selected(approved).Length > 0;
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
        var result = await disk.InspectAsync(token);
        if (closed || before != revision || !Matches(result)) return;
        if (result.ThumbnailStats is { } stats) Display(stats, applied: false);
        totals.Text = text.Get("Data.Space", result.Rows.Sum(r => r.Bytes), result.Rows.Sum(r => r.CandidateBytes))
            + "\n" + text.Get("Maintenance.Summary", text[result.Complete ? "Maintenance.Complete" : "Maintenance.Partial"],
                result.Elapsed.TotalMilliseconds, result.Rows.Sum(r => r.Skipped));
        foreach (var row in result.Rows)
        {
            var (choice, details) = inventory[row.Category];
            choice.Visible = true;
            choice.Enabled = row.CandidateCount > 0 && !token.IsCancellationRequested;
            choice.Checked = choice.Enabled && row.Category == DiskCategory.Thumbnails;
            var oldest = row.OldestUtc?.ToLocalTime().ToString("g", text.Culture) ?? "—";
            details.Text = $"{Reason(row.Reason)} · {row.Count:N0} · {text["Data.Oldest"]} {oldest}\n" +
                $"{text.Get("Data.Space", row.Bytes, row.CandidateBytes)} · {text["Batch.Status.Skipped"]} {row.Skipped}\n" +
                $"{row.Owner} · {row.Location}";
        }
        if (token.IsCancellationRequested) status.Text = text["Maintenance.Cancelled"];
        else plan = result;
    }

    private async Task ConfirmRemovalAsync(DiskSpaceReview approved, DiskSpaceRow[] selection, CancellationToken token)
    {
        if (!Matches(approved) || selection.Length == 0) return;
        var before = revision;
        using var prompt = AppMessageBox.Confirmation(Text,
            string.Join(", ", selection.Select(r => Category(r.Category))) + "\n" +
            text.Get("Data.Delete", selection.Sum(r => r.CandidateCount), selection.Sum(r => r.CandidateBytes)),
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
        var result = await disk.ApplyAsync(approved, selection.Select(r => r.Category).ToArray(), true, token);
        if (closed) return;
        if (result.ThumbnailStats is { } stats) Display(stats, applied: true);
        status.Text = text.Get("ExpertCache.Cleared", result.Rows.Sum(r => r.RemovedCount), result.Rows.Sum(r => r.RemovedBytes));
        totals.Text = text["Data.Free"] + " · " + (result.FreeSpaceChangeBytes is long bytes ? $"{bytes:+#,0;-#,0;0} B" : "—");
        foreach (var row in result.Rows)
            inventory[row.Category].Details.Text = $"{Category(row.Category)} · {row.CandidateBytes:N0} B → {row.RemovedBytes:N0} B\n" +
                $"{(row.Reason == DiskReason.Ready ? text["Maintenance.Complete"] : Reason(row.Reason))} · {text["Batch.Status.Skipped"]} {row.Skipped}";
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
                void Place(Label label)
                {
                    if (label.Text.Length == 0) { label.SetBounds(left, top, width, 0); return; }
                    label.SetBounds(left, top, width, DashboardVisual.LabelHeight(label, width, 20));
                    top = label.Bottom + 12;
                }
                foreach (var label in new[] { policy, sizes, eligible, summary, status, totals }) Place(label);
                foreach (var (choice, details) in inventory.Values)
                {
                    if (choice.Visible)
                    {
                        choice.SetBounds(left, top, width, ProfileDataForm.CheckHeight(choice, width));
                        top = choice.Bottom + 5;
                    }
                    Place(details);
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
