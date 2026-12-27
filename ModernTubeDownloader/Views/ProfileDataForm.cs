using ModernFormsNext;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>Shared, keyboard-scrollable rows for profile operations in either shell.</summary>
internal abstract class ProfileDataForm : Form
{
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly ExperienceScrollPanel scroll = new() { AutoScroll = true };
    private readonly Panel rows = new();
    private readonly Button cancel = new DashboardButton(), close = new DashboardButton();
    private readonly List<Control[]> lines = [];
    private readonly Label status = AppUi.Muted();
    private CancellationTokenSource? active;
    private bool arranging;
    protected bool IsClosed { get; private set; }
    protected AppServices App { get; }
    protected string T(string key, params object?[] values) => App.Localization.Get(key, values);
    protected string Flag(bool value) => T(value ? "Sources.Yes" : "Sources.No");
    internal Func<MessageBoxForm, Task<DialogResult>>? Confirm { get; set; }

    protected ProfileDataForm(AppServices app, string id, string title)
    {
        App = app;
        Text = T(title);
        AccessibilityObject.AutomationId = id + "Window";
        Size = new(850, 730);
        MinimumSize = new(510, 420);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        foreach (var panel in new Panel[] { surface, scroll, rows }) ExperienceVisual.Surface(panel);
        status.Multiline = true;
        status.AccessibleAutomationId = id + "Status";
        cancel.AccessibleAutomationId = id + "Cancel";
        close.AccessibleAutomationId = id + "Close";
        cancel.Text = T("Common.Cancel");
        close.Text = T("Common.Close");
        ExperienceVisual.Action(close);
        ExperienceVisual.Action(cancel);
        cancel.Enabled = false;
        cancel.Click += (_, _) => active?.Cancel();
        close.Click += (_, _) => Close();
        scroll.Controls.Add(rows);
        surface.Controls.AddRange([scroll, status, cancel, close]);
        Controls.Add(surface);
        AppTypography.RegisterLayout(surface, ArrangeRows);
        surface.SizeChanged += (_, _) => ArrangeRows();
        scroll.ViewportChanged += (_, _) => ArrangeRows();
        Closed += (_, _) => Stop();
    }

    protected void Line(params Control[] group)
    {
        lines.Add(group);
        foreach (var control in group)
        {
            rows.Controls.Add(control);
            control.GotFocus += (_, _) => scroll.ScrollControlIntoView(control);
        }
    }

    protected Label Note(string id, string caption = "", bool heading = false)
    {
        var label = heading ? AppUi.Heading("", 12) : AppUi.Muted();
        label.Multiline = true;
        label.AccessibleAutomationId = id;
        label.Text = caption;
        Line(label);
        return label;
    }

    protected C Field<C>(string id, string key, C input) where C : Control
    {
        input.AccessibleAutomationId = id;
        input.AccessibleName = T(key);
        Note(id + "Label", input.AccessibleName);
        AppUi.Input(input);
        Line(input);
        return input;
    }

    protected NumericUpDown Number(string id, string key, int min, int max) =>
        Field(id, key, new NumericUpDown { Maximum = max, Minimum = min });

    protected CheckBox Option(string id, string caption)
    {
        var check = new CheckBox { AccessibleAutomationId = id, Text = caption };
        AppUi.BindForeground(check);
        Line(check);
        return check;
    }

    protected Button Command(string id, string key, Func<CancellationToken, Task> action, bool primary = false)
    {
        var button = new DashboardButton { AccessibleAutomationId = id, Text = T(key) };
        ExperienceVisual.Action(button, primary);
        button.Click += async (_, _) => await RunAsync(action);
        return button;
    }

    protected async Task<bool> ApproveAsync(string id, string message, string action, CancellationToken token)
    {
        using var prompt = AppMessageBox.Confirmation(Text, message, T(action), T("Common.Cancel"), id);
        var answer = await (Confirm?.Invoke(prompt) ?? prompt.ShowDialog(this));
        token.ThrowIfCancellationRequested();
        if (IsClosed || answer != DialogResult.Yes) { Report(T("Data.Cancelled")); return false; }
        return true;
    }

    protected void Report(string message)
    {
        if (IsClosed) return;
        status.Text = message;
        ArrangeRows();
    }

    protected async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (active is not null || IsClosed) return;
        using var source = new CancellationTokenSource();
        active = source;
        rows.Enabled = false;
        cancel.Enabled = true;
        Report(T("Batch.Status.Pending") + "…");
        try
        {
            await action(source.Token);
            if (!IsClosed && status.Text == T("Batch.Status.Pending") + "…") Report("");
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { Report(T("Data.Cancelled")); }
        catch (InvalidDataException ex) when (ex.Message is "Preset.Invalid" or "Preset.Changed" or
            "Archive.Invalid" or "Organizer.MissingChanged" or "Discovery.Identity")
        {
            Report(T(ex.Message));
        }
        catch (InvalidDataException ex) when (ex.Message == "ProfileBackup.Invalid") { Report(T("Data.InvalidBackup")); }
        catch (IOException ex) when (ex.Message == "ProfileBackup.Space") { Report(T("Data.NoSpace")); }
        catch (Exception) { Report(T("Data.Failure")); }
        finally
        {
            active = null;
            if (!IsClosed)
            {
                rows.Enabled = true;
                cancel.Enabled = false;
                ArrangeRows();
            }
        }
    }

    protected void Reveal(Control target)
    {
        ArrangeRows();
        if (!IsClosed) scroll.ScrollControlIntoView(target);
    }

    protected void ArrangeRows()
    {
        if (IsClosed || arranging || surface.ClientSize.Width < 80) return;
        arranging = true;
        try
        {
            var line = AppTypography.TextHeight(36);
            var width = surface.ClientSize.Width;
            var footer = Math.Max(0, surface.ClientSize.Height - line - 14);
            var half = (width - 40) / 2;
            cancel.SetBounds(16, footer, half, line);
            close.SetBounds(cancel.Right + 8, footer, half, line);
            var h = status.Text.Length == 0 ? 0 : DashboardVisual.LabelHeight(status, width - 32, 3);
            status.SetBounds(16, footer - h - 8, width - 32, h);
            scroll.SetBounds(0, 0, width, Math.Max(1, status.Top - 6));
            for (var pass = 0; pass < 3; pass++)
            {
                var rect = scroll.DisplayRectangle;
                var inner = Math.Max(1, rect.Width - 40);
                int y = 16;
                foreach (var group in lines)
                {
                    int x = 16, height = 0;
                    foreach (var item in group)
                    {
                        if (!item.Visible || item is Label { Text.Length: 0 })
                        {
                            item.SetBounds(0, y, 0, 0);
                            continue;
                        }
                        var w = item is Button button ? Math.Min(inner, DashboardVisual.ActionWidth(button)) : inner;
                        if (x != 16 && x + w > 16 + inner) { y += height + 8; x = 16; height = 0; }
                        var measured = item switch
                        {
                            Label label => DashboardVisual.LabelHeight(label, inner, 48),
                            CheckBox check => CheckHeight(check, inner),
                            _ => line
                        };
                        item.SetBounds(x, y, w, measured);
                        height = Math.Max(height, measured);
                        x += w + 8;
                    }
                    if (height > 0) y += height + 9;
                }
                rows.SetBounds(rect.X, rect.Y, inner + 32, y + 8);
                if (rect == scroll.DisplayRectangle) break;
            }
        }
        finally { arranging = false; }
    }

    internal static int CheckHeight(CheckBox control, int width)
    {
        var style = control.CurrentStyle;
        var measured = TextMeasurer.MeasureText(control.Text, style.GetFont(), style.GetFontSize(),
            new System.Drawing.Size(Math.Max(1, width - 52), int.MaxValue), AppTypography.TextStyle(control));
        return Math.Max(AppTypography.TextHeight(30), (int)Math.Ceiling(measured.Height) + 10);
    }

    private void Stop()
    {
        if (IsClosed) return;
        IsClosed = true;
        active?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
    }
}
