using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class ExpertSkipListForm : Form
{
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Label scope = AppUi.Muted(), count = AppUi.Muted();
    private readonly TextBox source = new AppThemeTextBox { AccessibleAutomationId = "SkipSource" };
    private readonly TextBox preview = ReadOnlyBox("SkipPreview"), status = ReadOnlyBox("SkipStatus");
    private readonly Button simulate = new() { AccessibleAutomationId = "SkipSimulate" };
    private readonly Button export = new() { AccessibleAutomationId = "SkipExport" };
    private readonly Button cancel = new() { AccessibleAutomationId = "SkipCancel" };
    private readonly AppScrollFlowLayoutPanel rows = new()
    {
        AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false
    };
    private readonly List<CheckBox> choices = [];
    private readonly ExpertSkipList list;
    private readonly LocalizationService text;
    private readonly Func<Form, Task<string?>> choose;
    private CancellationTokenSource? active;
    private bool closed, exporting;

    internal ExpertSkipListForm(ExpertSkipList list, string version, LocalizationService text, Func<Form, Task<string?>>? choose)
    {
        this.list = list;
        this.text = text;
        this.choose = choose ?? PickAsync;
        Text = text["SkipList.Title"] + " · yt-dlp " + version;
        AccessibilityObject.AutomationId = "ExpertSkipListWindow";
        Size = new(790, 660);
        MinimumSize = new(630, 545);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(body);
        AppUi.BindBackground(rows);
        scope.Multiline = true;
        scope.Text = text["SkipList.Scope"];
        source.AccessibleName = source.Placeholder = "https://www.youtube.com/watch?v=…";
        preview.AccessibleName = text["Expert.Preview"];
        preview.Text = ExpertSkipList.Preview;
        AppTypography.BindMonospace(preview);
        foreach (var box in new[] { source, preview, status }) AppUi.Input(box);
        simulate.Text = text["SkipList.Simulate"];
        export.Text = text["SkipList.Export"];
        cancel.Text = text["Common.Cancel"];
        AppUi.Primary(simulate);
        AppUi.Secondary(export);
        AppUi.Secondary(cancel);
        source.TextChanged += (_, _) => { if (!exporting) active?.Cancel(); RefreshActions(); };
        simulate.Click += async (_, _) => await RunAsync(false);
        export.Click += async (_, _) => await RunAsync(true);
        cancel.Click += (_, _) => { if (active is null) Close(); else active.Cancel(); };
        Closed += (_, _) => { closed = true; active?.Cancel(); };
        body.Controls.AddRange([scope, source, simulate, preview, rows, status, count, export, cancel]);
        Controls.Add(body);
        body.SizeChanged += (_, _) => Arrange();
        Arrange();
        RefreshActions();
    }

    private static TextBox ReadOnlyBox(string id) => new AppThemeTextBox
    {
        AccessibleAutomationId = id, MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Both
    };

    private async Task<string?> PickAsync(Form owner)
    {
        var picker = new SaveFileDialog { Title = export.Text, FileName = "youtube.txt", DefaultExtension = "txt" };
        picker.AddFilter("TXT", "*.txt");
        return await picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }

    private void RefreshActions()
    {
        if (closed) return;
        source.Enabled = !exporting;
        simulate.Enabled = active is null && choices.Count < ExpertSkipList.Maximum && ExpertSkipList.VideoId(source.Text) is not null;
        rows.Enabled = active is null;
        export.Enabled = active is null && choices.Any(row => row.Checked);
        var hint = choices.Count == ExpertSkipList.Maximum ? text["SkipList.Full"] :
            source.Text.Length > 0 && ExpertSkipList.VideoId(source.Text) is null ? text["SkipList.Invalid"] : "";
        count.Text = $"{choices.Count} / {ExpertSkipList.Maximum}  {hint}";
    }

    private async Task RunAsync(bool save)
    {
        if (closed || active is not null || !(save ? export : simulate).Enabled) return;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        exporting = save;
        RefreshActions();
        var previous = status.Text;
        status.Text = text["Expert.Running"];
        string? outcome = null;
        try
        {
            if (save)
            {
                var selection = Enumerable.Range(0, choices.Count).Where(i => choices[i].Checked).ToHashSet();
                if (await choose(this) is not { } target || closed) return;
                await list.ExportAsync(target, selection, attempt.Token);
                outcome = "SkipList.Saved";
            }
            else if (await list.AddAsync(source.Text, attempt.Token))
            {
                if (closed) return;
                var entry = list.Entries[^1];
                var row = new CheckBox { Text = entry.Line + "   " + entry.Title, Checked = true,
                    AccessibleAutomationId = "SkipRow" + choices.Count, Height = 32 };
                row.AccessibleName = row.Text;
                AppUi.BindForeground(row);
                AppUi.BindBackground(row);
                row.CheckedChanged += (_, _) => RefreshActions();
                choices.Add(row);
                rows.Controls.Add(row);
                Arrange();
                outcome = "SkipList.Added";
            }
            else outcome = "SkipList.Duplicate";
        }
        catch (OperationCanceledException) { outcome = "Expert.Cancelled"; }
        catch (TimeoutException) { outcome = "Expert.Timeout"; }
        catch (Exception error)
        {
            outcome = error.Message switch
            {
                "OutputOptions.OutputCollision" or "Expert.ManagedFolder" or "Expert.RuntimeUnavailable" or
                "SkipList.Invalid" or "SkipList.Full" or "ExpertCache.Busy" => error.Message,
                _ => save ? "Expert.ExportFailed" : "SkipList.Failed"
            };
        }
        finally
        {
            active = null;
            exporting = false;
            if (!closed)
            {
                status.Text = outcome is null ? previous :
                    text[outcome] + Environment.NewLine + previous[..Math.Min(previous.Length, 2000)];
                RefreshActions();
            }
        }
    }

    private void Arrange()
    {
        var width = Math.Max(580, body.ClientSize.Width);
        var height = Math.Max(450, body.ClientSize.Height);
        scope.SetBounds(16, 10, width - 32, 75);
        source.SetBounds(16, 92, width - 252, 34);
        simulate.SetBounds(width - 226, 92, 210, 34);
        preview.SetBounds(16, 136, width - 32, 80);
        count.SetBounds(16, 222, width - 32, 28);
        rows.SetBounds(16, 252, width - 32, height - 402);
        foreach (var row in choices) row.Width = width - 76;
        status.SetBounds(16, height - 144, width - 32, 80);
        export.SetBounds(16, height - 54, width - 202, 36);
        cancel.SetBounds(width - 176, height - 54, 160, 36);
    }
}
