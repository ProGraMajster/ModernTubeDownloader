using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class ExpertCacheForm : Form
{
    private readonly ExpertCache cache;
    private readonly ExpertCacheScope scope;
    private readonly LocalizationService text;
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly Label summary = AppUi.Muted(), details = AppUi.Muted(), status = AppUi.Muted();
    private readonly ComboBox mode = new() { AccessibleAutomationId = "ExpertCacheMode" };
    private readonly ComboBox selection = new() { AccessibleAutomationId = "ExpertCacheSelection", Enabled = false };
    private readonly TextBox inventory = new AppThemeTextBox
        { AccessibleAutomationId = "ExpertCacheInventory", ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Both };
    private readonly Button review = new() { AccessibleAutomationId = "ExpertCacheReview" };
    private readonly Button clear = new() { AccessibleAutomationId = "ExpertCacheConfirm" };
    private readonly Button close = new(), cancel = new();
    private ExpertCache.ClearPlan? approved;
    private ExpertCacheReview? reviewedInventory;
    private CancellationTokenSource? active;
    private bool closed;

    internal bool CacheEnabled => mode.SelectedIndex == 1;

    internal ExpertCacheForm(ExpertCache cache, ExpertCacheScope scope, LocalizationService text, bool enabled)
    {
        this.cache = cache;
        this.scope = scope;
        this.text = text;
        Text = text["ExpertCache.Title"];
        AccessibilityObject.AutomationId = "ExpertCacheWindow";
        Size = new(760, 545);
        MinimumSize = new(650, 485);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(content);
        foreach (var label in new[] { summary, details, status }) label.Multiline = true;
        summary.Text = text.Get("ExpertCache.Scope", scope.Version);
        mode.AccessibleName = text["ExpertCache.Title"];
        mode.Items.Add(text["ExpertCache.Disabled"]);
        mode.Items.Add(text["ExpertCache.Private"]);
        mode.SelectedIndex = enabled ? 1 : 0;
        AppUi.Input(mode);
        AppUi.Input(selection);
        selection.AccessibleName = text["ExpertCache.Clear"];
        selection.Items.Add(text["Expert.SelectionApproved"]);
        selection.SelectedIndex = 0;
        AppUi.Input(inventory);
        inventory.AccessibleName = text["ExpertCache.Review"];
        ButtonText(review, "ExpertCache.Review");
        ButtonText(clear, "ExpertCache.Clear");
        ButtonText(close, "Common.Close");
        ButtonText(cancel, "Common.Cancel");
        clear.Enabled = false;
        cancel.Enabled = false;
        Shown += async (_, _) => await LoadAsync(reviewed: false);
        review.Click += async (_, _) => await LoadAsync(reviewed: true);
        selection.SelectedIndexChanged += (_, _) =>
        {
            if (approved is not { } plan || reviewedInventory is not { } review) return;
            if (selection.SelectedIndex <= 0) UpdateSummary(review);
            else
            {
                var chosen = plan.Approved[selection.SelectedIndex - 1].Entry;
                details.Text = text.Get("ExpertCache.Size", 1, chosen.Bytes, review.Rows.Count - 1);
            }
        };
        clear.Click += async (_, _) => await ClearAsync();
        cancel.Click += (_, _) => active?.Cancel();
        close.Click += (_, _) => Close();
        Closed += (_, _) => { closed = true; approved = null; active?.Cancel(); };
        content.Controls.AddRange([summary, mode, selection, details, inventory, status, review, clear, cancel, close]);
        Controls.Add(content);
        content.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    private async Task LoadAsync(bool reviewed)
    {
        await ExecuteAsync(async token =>
        {
            var result = await cache.InspectAsync(scope, token);
            if (closed) return;
            ShowInventory(result);
            if (reviewed && result.Plan is not null)
            {
                approved = result.Plan;
                reviewedInventory = result;
                foreach (var (entry, number) in approved.Approved)
                    selection.Items.Add($"#{number} [{entry.Key.ToString("N")[..8]}]  ·  {entry.Bytes:N0} B");
                status.Text = text["ExpertCache.Confirm"];
            }
        });
    }

    private async Task ClearAsync()
    {
        if (approved is not { } plan || selection.SelectedIndex < 0 || selection.SelectedIndex > plan.Approved.Count) return;
        Guid? receipt = selection.SelectedIndex == 0 ? null : plan.Approved[selection.SelectedIndex - 1].Entry.Key;
        await ExecuteAsync(async token =>
        {
            var result = await cache.ClearAsync(plan, token, receipt);
            if (closed) return;
            // Report the attempted entries even when cancellation prevents another inspection.
            inventory.Text = Rows(result.Rows);
            var removed = result.Rows.Where(row => row.State == ExpertCacheEntryState.Removed).ToArray();
            status.Text = text.Get("ExpertCache.Cleared", removed.Length, removed.Sum(row => row.Bytes)) +
                (result.State == ExpertCacheState.Ready ? "" : Environment.NewLine + text[$"ExpertCache.{result.State}"]);
            if (!token.IsCancellationRequested)
            {
                var after = await cache.InspectAsync(scope, token);
                if (!closed)
                {
                    UpdateSummary(after);
                    var attempted = result.Rows.Select(row => row.Receipt).ToHashSet();
                    var retained = after.Rows.Where(row => !attempted.Contains(row.Receipt));
                    inventory.Text = Rows(result.Rows.Concat(retained));
                }
            }
        });
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> work)
    {
        if (active is not null) return;
        using var request = new CancellationTokenSource();
        active = request;
        approved = null;
        reviewedInventory = null;
        selection.Items.Clear();
        selection.Items.Add(text["Expert.SelectionApproved"]);
        selection.SelectedIndex = 0;
        UpdateButtons();
        try { await work(request.Token); }
        catch (OperationCanceledException) { if (!closed) status.Text = text["Expert.Cancelled"]; }
        finally { active = null; if (!closed) UpdateButtons(); }
    }

    private void ShowInventory(ExpertCacheReview result)
    {
        UpdateSummary(result);
        status.Text = result.State == ExpertCacheState.Ready ? "" : text[$"ExpertCache.{result.State}"];
        inventory.Text = Rows(result.Rows);
    }

    private void UpdateSummary(ExpertCacheReview current)
    {
        if (current.State != ExpertCacheState.Ready)
        {
            details.Text = text[$"ExpertCache.{current.State}"];
            return;
        }
        var owned = current.Rows.Where(row => row.State == ExpertCacheEntryState.Approved).ToArray();
        details.Text = text.Get("ExpertCache.Size", owned.Length, owned.Sum(row => row.Bytes), current.Rows.Count - owned.Length);
    }

    private string Rows(IEnumerable<ExpertCacheRow> rows) =>
        string.Join(Environment.NewLine, rows.Select(row =>
            text.Get("ExpertCache.Row", row.Receipt is { } receipt ? $"{row.Number} [{receipt.ToString("N")[..8]}]" : row.Number.ToString(text.Culture),
                row.Bytes, text[$"ExpertCache.Entry.{row.State}"])));

    private void UpdateButtons()
    {
        review.Enabled = mode.Enabled = active is null;
        clear.Enabled = active is null && approved is not null;
        selection.Enabled = clear.Enabled;
        cancel.Enabled = active is not null;
    }

    private void ButtonText(Button button, string key) { button.Text = text[key]; AppUi.Secondary(button); }

    private void Arrange()
    {
        var width = Math.Max(610, content.ClientSize.Width);
        var height = Math.Max(435, content.ClientSize.Height);
        summary.SetBounds(18, 12, width - 36, 76);
        mode.SetBounds(18, 88, 244, 36);
        selection.SetBounds(274, 88, width - 292, 36);
        details.SetBounds(18, 132, width - 36, 45);
        inventory.SetBounds(18, 180, width - 36, height - 303);
        status.SetBounds(18, height - 118, width - 36, 65);
        review.SetBounds(18, height - 50, 180, 34);
        clear.SetBounds(206, height - 50, 175, 34);
        cancel.SetBounds(width - 218, height - 50, 94, 34);
        close.SetBounds(width - 116, height - 50, 98, 34);
    }
}
