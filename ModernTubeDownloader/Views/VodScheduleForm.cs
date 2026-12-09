using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class VodScheduleForm : Form
{
    private const string InputFormat = "yyyy-MM-dd HH:mm";
    private readonly AppServices services;
    private readonly Guid id;
    private readonly VodSchedule? original;
    private readonly TimeZoneInfo zone = TimeZoneInfo.Local;
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly ExperienceScrollPanel fields = new() { AutoScroll = true, TabIndex = 0 };
    private readonly TextBox date = new AppThemeTextBox { AccessibleAutomationId = "VodScheduleDate", TabIndex = 0 };
    private readonly ComboBox offsets = new() { AccessibleAutomationId = "VodScheduleOffset", TabIndex = 1 };
    private readonly Label timeZone = AppUi.Muted(), details = AppUi.Muted(), status = AppUi.Muted();
    private readonly Button save = new() { AccessibleAutomationId = "VodScheduleSave", TabIndex = 1 };
    private readonly Button remove = new() { AccessibleAutomationId = "VodScheduleRemove", TabIndex = 2 };
    private readonly Button close = new() { AccessibleAutomationId = "VodScheduleClose", TabIndex = 3 };
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<TimeSpan> choices = [];
    private DateTime? value;
    private bool working, disposed, arranging;

    internal VodScheduleForm(AppServices services, DownloadQueueItem item)
    {
        this.services = services;
        id = item.Id;
        original = item.ScheduledStart;
        Text = T("Title");
        Size = new(680, 390);
        MinimumSize = new(550, 385);
        AccessibilityObject.AutomationId = "VodScheduleWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        date.Placeholder = InputFormat;
        date.AccessibleName = T("Date") + " · " + InputFormat;
        date.Text = (original is { } current ? TimeZoneInfo.ConvertTime(current.DueUtc, zone).DateTime : DateTime.Now.AddHours(1))
            .ToString(InputFormat, CultureInfo.InvariantCulture);
        offsets.AccessibleName = T("Offset");
        timeZone.Text = $"{T("Date")} · {InputFormat} · {zone.DisplayName}";
        timeZone.Multiline = details.Multiline = status.Multiline = true;
        details.Text = T("Scope");
        if (original is { } existing)
            details.Text += Environment.NewLine + services.Localization.Get("Live.ScheduledStart",
                $"{existing.OriginalTime.ToString("g", services.Localization.Culture)} · {existing.TimeZoneId}");
        save.Text = services.Localization["Live.SaveSchedule"];
        remove.Text = T("Remove");
        close.Text = services.Localization["Common.Close"];
        AppUi.BindBackground(content);
        AppUi.Input(date); AppUi.Input(offsets);
        AppUi.Primary(save); AppUi.Secondary(remove); AppUi.Secondary(close);
        fields.Controls.AddRange([timeZone, date, offsets, details, status]);
        content.Controls.AddRange([fields, save, remove, close]);
        Controls.Add(content);
        date.TextChanged += (_, _) => ReadDate();
        offsets.SelectedIndexChanged += (_, _) => UpdateButtons();
        content.SizeChanged += (_, _) => Arrange();
        fields.ViewportChanged += (_, _) => Arrange();
        AppTypography.RegisterLayout(content, Arrange);
        save.Click += async (_, _) =>
        {
            if (value is not { } valid || offsets.SelectedIndex < 0) return;
            await CommitAsync(VodSchedule.FromLocal(valid, zone, choices[offsets.SelectedIndex]));
        };
        remove.Click += async (_, _) => await CommitAsync(null);
        close.Click += (_, _) => Close();
        ReadDate();
        Arrange();
    }

    private string T(string key) => services.Localization["Queue.Schedule." + key];

    private void ReadDate()
    {
        value = DateTime.TryParseExact(date.Text.Trim(), InputFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) &&
            parsed.Year is > 1 and < 9999 ? parsed : null;
        choices = value is { } local ? VodSchedule.ValidOffsets(local, zone) : [];
        offsets.Items.Clear();
        foreach (var offset in choices)
            offsets.Items.Add($"UTC{(offset < TimeSpan.Zero ? '-' : '+')}{offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture)}");
        offsets.SelectedIndex = choices.Count == 1 ? 0 : -1;
        status.Text = T(value is null ? "Format" : choices.Count == 0 ? "Gap" : choices.Count > 1 ? "Offset" : "Scope");
        if (choices.Count == 1) status.Text = "";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        date.Enabled = !working;
        offsets.Enabled = !working && choices.Count > 1;
        save.Enabled = !working && offsets.SelectedIndex >= 0;
        remove.Enabled = !working && original is not null;
    }

    private async Task CommitAsync(VodSchedule? selected)
    {
        if (disposed || working) return;
        working = true;
        UpdateButtons();
        try
        {
            var preview = services.Queue.PreviewBatch(QueueBatchAction.Schedule, DownloadPriority.Normal,
                new HashSet<Guid> { id }, scheduledStart: selected);
            if (preview.Entries[0].ScheduledStart != original)
            { status.Text = services.Localization["Queue.Batch.Changed"]; return; }
            if (preview.Entries[0].Skip == QueueBatchSkip.NoChange) { Close(); return; }
            var result = await services.Queue.CommitBatchAsync(preview, lifetime.Token);
            if (disposed) return;
            if (result == QueueBatchResult.Committed) Close();
            else status.Text = services.Localization[$"Queue.Batch.{result}"];
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception error)
        {
            if (!disposed) status.Text = services.Localization["Queue.Batch.Failed"];
            services.Logger.Error("Could not save the VOD schedule.", error);
        }
        finally { working = false; if (!disposed) UpdateButtons(); }
    }

    private void Arrange()
    {
        if (arranging || disposed) return;
        arranging = true;
        try
        {
            const int inset = 20, gap = 8;
            var line = AppTypography.TextHeight(36);
            var available = Math.Max(1, content.Width - 2 * inset);
            var x = inset;
            var row = 0;
            foreach (var button in new[] { save, remove, close })
            {
                var buttonWidth = Math.Min(available, DashboardVisual.ActionWidth(button, withIcon: false));
                if (x != inset && x + buttonWidth > content.Width - inset)
                { x = inset; row++; }
                button.SetBounds(x, row * (line + gap), buttonWidth, line);
                x += buttonWidth + gap;
            }

            var footer = Math.Max(1, content.Height - inset - close.Bottom);
            foreach (var button in new[] { save, remove, close }) button.Top += footer;
            fields.SetBounds(0, 0, content.Width, Math.Max(1, footer - gap));

            for (var pass = 0; pass < 2; pass++)
            {
                var viewport = fields.DisplayRectangle;
                var width = Math.Max(1, viewport.Width - 2 * inset);
                var left = viewport.X + inset;
                timeZone.SetBounds(left, viewport.Y + 16, width, AppTypography.TextHeight(42));
                date.SetBounds(left, timeZone.Bottom + gap, Math.Max(1, width * 2 / 3), line);
                offsets.SetBounds(date.Right + gap, date.Top, Math.Max(1, width / 3 - gap), line);
                details.SetBounds(left, date.Bottom + 12, width, AppTypography.TextHeight(82));
                status.SetBounds(left, details.Bottom + gap, width, AppTypography.TextHeight(44));
                if (fields.DisplayRectangle.Width == viewport.Width) break;
            }
        }
        finally { arranging = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed) { disposed = true; lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
}
