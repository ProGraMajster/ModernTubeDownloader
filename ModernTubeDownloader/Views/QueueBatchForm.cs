using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>One paged selection and confirmation surface for both Downloads layouts.</summary>
internal sealed class QueueBatchForm : Form
{
    private const int PageSize = 30;
    private readonly AppServices services;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel rows = new()
    {
        AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false
    };
    private readonly ComboBox filter = new() { AccessibleAutomationId = "QueueBatchFilter" };
    private readonly ComboBox action = new() { AccessibleAutomationId = "QueueBatchAction" };
    private readonly ComboBox priority = new() { AccessibleAutomationId = "QueueBatchPriority" };
    private readonly Label summary = AppUi.Muted(), status = AppUi.Muted();
    private readonly Button previous = new(), next = new(), selectPage = new(), selectAll = new(),
        clear = new(), apply = new(), close = new();
    private readonly HashSet<Guid> selection = [];
    private readonly DownloadStatus[] statuses = Enum.GetValues<DownloadStatus>();
    private readonly QueueBatchAction[] actions = Enum.GetValues<QueueBatchAction>().Where(value => value != QueueBatchAction.Schedule).ToArray();
    private readonly DownloadPriority[] priorities = Enum.GetValues<DownloadPriority>();
    private readonly CancellationTokenSource lifetime = new();
    private Guid[] visible = [];
    private int page, total;
    private bool working, disposed;

    internal QueueBatchForm(AppServices services)
    {
        this.services = services;
        Text = Label("Title");
        Size = new(800, 720);
        MinimumSize = new(670, 500);
        AccessibilityObject.AutomationId = "QueueBatchWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(rows, AppThemeTokens.Surface);
        summary.Multiline = status.Multiline = true;
        summary.AccessibleAutomationId = "QueueBatchSummary";
        status.AccessibleAutomationId = "QueueBatchStatus";
        filter.AccessibleName = Label("Filter");
        action.AccessibleName = Label("Action");
        priority.AccessibleName = Label("Priority");
        foreach (var picker in new[] { filter, action, priority }) AppUi.Input(picker);
        filter.Items.Add(Label("All"));
        foreach (var state in statuses) filter.Items.Add(services.Localization[$"Status.{state}"]);
        foreach (var choice in actions) action.Items.Add(ActionLabel(choice));
        foreach (var choice in priorities) priority.Items.Add(Label(choice.ToString()));
        filter.SelectedIndex = 0;
        action.SelectedIndex = 0;
        priority.SelectedIndex = 0;
        foreach (var (button, key) in new[]
        {
            (previous, "Previous"), (next, "Next"), (selectPage, "SelectPage"), (selectAll, "SelectAll"),
            (clear, "Clear"), (apply, "Review"), (close, "Close")
        })
        {
            button.AccessibleAutomationId = "QueueBatch" + key;
            button.Text = key == "Close" ? services.Localization["Common.Close"] : Label(key);
            AppUi.Secondary(button);
        }
        AppUi.Primary(apply);
        surface.Controls.AddRange([filter, action, priority, summary, rows, previous, next, selectPage, selectAll, clear, status, apply, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        filter.SelectedIndexChanged += (_, _) => { page = 0; selection.Clear(); status.Text = ""; Render(); };
        action.SelectedIndexChanged += (_, _) => { priority.Visible = actions[action.SelectedIndex] == QueueBatchAction.Priority; Arrange(); };
        previous.Click += (_, _) => { page--; Render(); };
        next.Click += (_, _) => { page++; Render(); };
        selectPage.Click += (_, _) => { selection.UnionWith(visible); Render(); };
        selectAll.Click += (_, _) =>
        {
            var state = SelectedStatus;
            selection.UnionWith(services.Queue.SelectIds(item => state is null || item.Status == state));
            Render();
        };
        clear.Click += (_, _) => { selection.Clear(); Render(); };
        apply.Click += async (_, _) => await ReviewAsync();
        close.Click += (_, _) => Close();
        Render();
    }

    private string Label(string key) => services.Localization["Queue.Batch." + key];
    private DownloadStatus? SelectedStatus => filter.SelectedIndex > 0 ? statuses[filter.SelectedIndex - 1] : null;
    private string ActionLabel(QueueBatchAction value) => value switch
    {
        QueueBatchAction.Retry => services.Localization["Queue.RetrySelected"],
        QueueBatchAction.Pause => Label("Pause"),
        QueueBatchAction.MoveUp => services.Localization["Queue.MoveUp"],
        QueueBatchAction.MoveDown => services.Localization["Queue.MoveDown"],
        QueueBatchAction.Remove => services.Localization["Queue.RemoveSelected"],
        QueueBatchAction.ApplyPreset => services.Localization["Preset.Use"],
        _ => Label("Priority")
    };

    private void Render()
    {
        var state = SelectedStatus;
        var listing = services.Queue.ReadPage(page * PageSize, PageSize, item => state is null || item.Status == state, lifetime.Token);
        total = listing.Total;
        var lastPage = Math.Max(0, (total - 1) / PageSize);
        if (page > lastPage)
        {
            page = lastPage;
            listing = services.Queue.ReadPage(page * PageSize, PageSize, item => state is null || item.Status == state, lifetime.Token);
        }
        visible = listing.Items.Select(entry => entry.Item.Id).ToArray();
        rows.SuspendLayout();
        try
        {
            foreach (var old in rows.Controls.Cast<Control>().ToArray()) { rows.Controls.Remove(old); old.Dispose(); }
            foreach (var (job, position) in listing.Items)
            {
                var id = job.Id;
                var line = $"{position:N0}. {job.Title} · {services.Localization[$"Status.{job.Status}"]} · {Label(job.Priority.ToString())}";
                var check = new CheckBox { Text = line, AccessibleName = line, Checked = selection.Contains(id),
                    Height = AppTypography.TextHeight(30), Width = Math.Max(1, rows.Width - 28), AccessibleAutomationId = "QueueBatchJob" };
                AppUi.BindForeground(check);
                AppUi.BindBackground(check, AppThemeTokens.Surface);
                check.CheckedChanged += (_, _) =>
                {
                    if (check.Checked) selection.Add(id);
                    else selection.Remove(id);
                    UpdateSummary();
                };
                rows.Controls.Add(check);
            }
        }
        finally { rows.ResumeLayout(true); }
        Arrange();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        summary.Text = services.Localization.Get("Queue.Batch.Selection", selection.Count, total, page + 1);
        previous.Enabled = !working && page > 0;
        next.Enabled = !working && (page + 1) * PageSize < total;
        selectPage.Enabled = !working && visible.Length > 0;
        selectAll.Enabled = !working && total > 0;
        clear.Enabled = apply.Enabled = !working && selection.Count > 0;
        rows.Enabled = filter.Enabled = action.Enabled = priority.Enabled = !working;
    }

    private async Task ReviewAsync()
    {
        if (working || selection.Count == 0) return;
        working = true;
        UpdateSummary();
        try
        {
            var snapshot = selection.ToHashSet();
            var operation = actions[action.SelectedIndex];
            var target = priorities[priority.SelectedIndex];
            EffectiveDownloadPreset? preset = null;
            if (operation == QueueBatchAction.ApplyPreset)
            {
                using var chooser = new NamedDownloadPresetsForm(services, true);
                await chooser.ShowDialog(this);
                if (disposed || chooser.SelectedPreset is not { } selected) return;
                preset = DownloadPresetLibrary.Resolve(services.Settings.Current, selected, MediaTimeRange.Full);
            }
            var preview = await Task.Run(() => services.Queue.PreviewBatch(operation, target, snapshot, preset), lifetime.Token);
            if (disposed) return;
            var counts = services.Localization.Get("Queue.Batch.Preview", preview.Entries.Count, preview.Eligible, preview.Entries.Count - preview.Eligible);
            var reasons = preview.Entries.Where(entry => entry.Skip != QueueBatchSkip.None).GroupBy(entry => entry.Skip)
                .Select(group => $"{Label(group.Key.ToString())} · {group.Count():N0}");
            var description = string.Join(Environment.NewLine, new[] { counts }.Concat(reasons));
            if (preview.Eligible == 0) { status.Text = description; return; }
            if (preset is not null)
            {
                var directories = preview.Entries.Where(entry => entry.Skip == QueueBatchSkip.None)
                    .Select(entry => entry.OutputDirectory).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                description += Environment.NewLine + NamedDownloadPresetsForm.Describe(services, preset, includeDirectory: false) +
                    Environment.NewLine + services.Localization.Get("Preset.Folders", directories.Length);
                if (directories.Length <= 3) description += Environment.NewLine + string.Join(Environment.NewLine, directories);
            }
            using var confirm = AppMessageBox.Confirmation(ActionLabel(operation), description, Label("Review"),
                services.Localization["Common.Cancel"], "QueueBatchConfirm");
            if (preset is not null) confirm.Size = new(Math.Max(680, confirm.Size.Width), AppTypography.TextHeight(510));
            if (await confirm.ShowDialog(this) != DialogResult.Yes || disposed) return;
            var result = await services.Queue.CommitBatchAsync(preview, lifetime.Token);
            if (disposed) return;
            status.Text = result == QueueBatchResult.Committed
                ? services.Localization.Get("Queue.Batch.Committed", preview.Eligible)
                : Label(result.ToString());
            if (result == QueueBatchResult.Committed) selection.Clear();
            Render();
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (DownloadOptionException error)
        {
            if (!disposed) status.Text = services.Localization[DownloadOptionCompatibilityValidator.MessageKey(error.Issue)];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            if (!disposed) status.Text = error is ArgumentException or InvalidDataException ? services.Localization["Preset.Invalid"] : Label("Failed");
            services.Logger.Error("Queue batch could not be committed.", error);
        }
        finally
        {
            if (!disposed) { working = false; UpdateSummary(); }
        }
    }

    private void Arrange()
    {
        var width = Math.Max(1, surface.Width - 32);
        var row = AppTypography.TextHeight(34);
        var gap = 8;
        var column = Math.Max(1, (width - 2 * gap) / 3);
        var top = 14;
        filter.SetBounds(16, top, column, row);
        action.SetBounds(16 + column + gap, top, column, row);
        priority.SetBounds(16 + 2 * (column + gap), top, column, row);
        top += row + gap;
        summary.SetBounds(16, top, width, row);
        top += row + gap;
        var bottom = Math.Max(top, surface.Height - (3 * row + 5 * gap));
        rows.SetBounds(16, top, width, Math.Max(1, bottom - top));
        foreach (var check in rows.Controls) check.Width = Math.Max(1, rows.Width - 28);
        top = bottom + gap;
        var buttonWidth = Math.Max(1, (width - 4 * gap) / 5);
        foreach (var (button, index) in new[] { previous, next, selectPage, selectAll, clear }.Select((button, index) => (button, index)))
            button.SetBounds(16 + index * (buttonWidth + gap), top, buttonWidth, row);
        top += row + gap;
        status.SetBounds(16, top, width, row);
        top += row + gap;
        apply.SetBounds(16, top, column, row);
        close.SetBounds(16 + column + gap, top, column, row);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
