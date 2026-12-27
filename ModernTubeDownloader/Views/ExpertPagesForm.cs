using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class ExpertPagesForm : Form
{
    private readonly AppScrollPanel body = new() { AutoScroll = true, Dock = DockStyle.Fill };
    private readonly Panel content = new();
    private readonly Label scope = AppUi.Muted();
    private readonly TextBox source = new AppThemeTextBox { AccessibleAutomationId = "PageSource" };
    private readonly TextBox preview = Box("PagePreview"), status = Box("PageStatus"), data = Box("PageData");
    private readonly CheckBox approve = new() { AccessibleAutomationId = "PageApprove" };
    private readonly CheckBox include = new() { AccessibleAutomationId = "PageInclude" };
    private readonly ComboBox responses = new() { AccessibleAutomationId = "PageResponses" };
    private readonly Button simulate = new(), clear = new(), cancel = new(), reveal = new(), next = new(), back = new();
    private readonly Button folder = new(), save = new();
    private readonly HashSet<int> selected = [];
    private readonly AppServices app;
    private readonly YtDlpExpertService service;
    private readonly string version;
    private readonly ToolInfo tool;
    private readonly Func<Form, Task<string?>> choose;
    private CancellationTokenSource? active;
    private YtDlpExpertService.PageDestination? destination;
    private ExpertPageCapture? capture;
    private bool closed, changed, displaying, saving;
    private int revision, offset;
    private string T(string key) => app.Localization[key];
    private ExpertPage? Current => capture is { Outcome: PageOutcome.Complete } session &&
        responses.SelectedItem is ExpertPage page && session.Pages.Contains(page) ? page : null;

    internal ExpertPagesForm(YtDlpExpertService service, AppServices app, string version, Func<Form, Task<string?>>? choose)
    {
        this.app = app;
        this.service = service;
        this.version = version;
        tool = app.Tools.YtDlp;
        this.choose = choose ?? PickAsync;
        Text = $"{T("Pages.Title")} · yt-dlp {version}";
        AccessibilityObject.AutomationId = "ExpertPagesWindow";
        Size = new(960, 820);
        MinimumSize = new(680, 600);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(body);
        AppUi.BindBackground(content);
        scope.Text = scope.AccessibleName = T("Pages.Scope");
        scope.AccessibleAutomationId = "PageScope";
        scope.Multiline = true;
        source.AccessibleName = source.Placeholder = "https://…";
        preview.AccessibleName = T("Expert.Preview");
        preview.Text = YtDlpExpertService.PagePreview;
        responses.AccessibleName = T("Pages.Title");
        status.AccessibleName = T("Pages.Title") + " · SHA-256";
        data.AccessibleName = T("Pages.Reveal");
        foreach (var box in new Control[] { source, preview, responses, status, data }) AppUi.Input(box);
        AppTypography.BindMonospace(data);
        approve.Text = approve.AccessibleName = T("Pages.Approve");
        include.Text = include.AccessibleName = T("Pages.Include");
        AppUi.BindForeground(approve);
        AppUi.BindForeground(include);
        ActionButton(simulate, "Run", T("Pages.Run"));
        ActionButton(clear, "Clear", T("Queue.Batch.Clear"));
        ActionButton(cancel, "Cancel", T("Common.Cancel"));
        ActionButton(reveal, "Reveal", T("Pages.Reveal"));
        ActionButton(back, "Back", "−512 B");
        ActionButton(next, "Next", "+512 B");
        ActionButton(folder, "Folder", T("Pages.Folder"));
        ActionButton(save, "Save", T("Pages.Save"));
        AppUi.Primary(simulate);
        source.TextChanged += (_, _) => Reset();
        approve.CheckedChanged += (_, _) => RefreshActions();
        simulate.Click += async (_, _) => await RunAsync();
        clear.Click += (_, _) => { Reset(); source.Text = ""; };
        cancel.Click += (_, _) =>
        {
            if (active is null) Close();
            else if (saving) active.Cancel();
            else Reset();
        };
        responses.SelectedIndexChanged += (_, _) =>
        {
            HideContent();
            include.Checked = Current is { } page && selected.Contains(page.Number);
            ShowStatus();
        };
        include.CheckedChanged += (_, _) =>
        {
            if (Current is not { } page) return;
            if (include.Checked) selected.Add(page.Number);
            else selected.Remove(page.Number);
            destination = null;
            ShowStatus();
        };
        reveal.Click += (_, _) => { if (displaying) HideContent(); else View(0); };
        next.Click += (_, _) => View(offset + 512);
        back.Click += (_, _) => View(offset - 512);
        folder.Click += async (_, _) => await ExportAsync(false);
        save.Click += async (_, _) => await ExportAsync(true);
        content.Controls.AddRange([scope, source, preview, approve, simulate, clear, cancel, responses,
            status, reveal, back, next, data, include, folder, save]);
        body.Controls.Add(content);
        Controls.Add(body);
        body.SizeChanged += (_, _) => { HideContent(); Arrange(); };
        Closed += (_, _) => EndSession();
        app.Tools.Changed += ToolChanged;
        Arrange();
        RefreshActions();
    }

    private static TextBox Box(string id) => new AppThemeTextBox
        { AccessibleAutomationId = id, MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Both };

    private static void ActionButton(Button button, string id, string label)
    {
        button.AccessibleAutomationId = "Page" + id;
        button.Text = button.AccessibleName = label;
        AppUi.Secondary(button);
    }

    private void ToolChanged(object? sender, EventArgs e)
    {
        if (app.Tools.YtDlp != tool) Application.RunOnUIThread(InvalidateVersion);
    }

    internal void InvalidateVersion()
    {
        if (closed) return;
        changed = true;
        Reset();
        status.Text = T("Expert.RuntimeUnavailable");
    }

    private void EndSession()
    {
        if (closed) return;
        closed = true;
        app.Tools.Changed -= ToolChanged;
        Reset();
        source.Text = "";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) EndSession();
        base.Dispose(disposing);
    }

    private void Reset()
    {
        revision++;
        active?.Cancel();
        destination = null;
        capture = null;
        selected.Clear();
        responses.Items.Clear();
        approve.Checked = include.Checked = false;
        status.Text = "";
        HideContent();
    }

    private void HideContent()
    {
        displaying = false;
        data.Text = "";
        offset = 0;
        RefreshActions();
    }

    private void View(int start)
    {
        if (active is not null || Current is not { } page || start < 0 || start >= page.Length) return;
        offset = start;
        displaying = true;
        data.Text = $"{start + 1}–{Math.Min(start + 512, page.Length)} / {page.Length} B\n" + page.View(start);
        RefreshActions();
    }

    private void RefreshActions()
    {
        if (closed) return;
        var idle = active is null && !changed;
        source.Enabled = clear.Enabled = !saving;
        approve.Enabled = idle && YtDlpExpertService.IsPageSource(source.Text);
        simulate.Enabled = approve.Enabled && approve.Checked;
        responses.Enabled = idle && responses.Items.Count > 0;
        include.Enabled = reveal.Enabled = idle && Current is not null;
        reveal.Text = reveal.AccessibleName = T(displaying ? "Pages.Hide" : "Pages.Reveal");
        back.Enabled = reveal.Enabled && displaying && offset > 0;
        next.Enabled = reveal.Enabled && displaying && offset + 512 < Current!.Length;
        folder.Enabled = idle && selected.Count > 0;
        save.Enabled = folder.Enabled && destination is not null;
        cancel.Text = cancel.AccessibleName = T(active is null ? "Common.Close" : "Common.Cancel");
    }

    private void ShowStatus()
    {
        RefreshActions();
        if (capture is null) return;
        var key = capture.Outcome switch
        {
            PageOutcome.Changed => "Expert.RuntimeUnavailable", PageOutcome.Timeout => "Expert.Timeout",
            PageOutcome.Failed => "Expert.Failed", _ => "Pages." + capture.Outcome
        };
        status.Text = $"{T(key)}   ·   {capture.Pages.Count}   ·   exit {capture.Exit?.ToString() ?? "—"}" +
            (Current is { } page ? "\n" + page : "") +
            (destination is null ? "" : "\n" + destination.Description);
    }

    private async Task RunAsync()
    {
        if (closed || active is not null || !simulate.Enabled) return;
        var input = source.Text;
        Reset();
        var generation = revision;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        RefreshActions();
        status.Text = T("Expert.Running");
        try
        {
            var result = await service.CapturePagesAsync(input, version, attempt.Token);
            if (closed || generation != revision || attempt.IsCancellationRequested || source.Text != input) return;
            if (app.Tools.YtDlp != tool) { InvalidateVersion(); return; }
            capture = result;
            foreach (var page in result.Pages) responses.Items.Add(page);
            if (responses.Items.Count > 0) responses.SelectedIndex = 0;
            ShowStatus();
        }
        catch (Exception) { if (!closed && revision == generation) status.Text = T("Expert.Failed"); }
        finally { active = null; RefreshActions(); }
    }

    private async Task<string?> PickAsync(Form owner)
    {
        var dialog = new FolderBrowserDialog { Title = T("Pages.Folder") };
        return await dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private async Task ExportAsync(bool publish)
    {
        if (closed || active is not null || capture is null || !(publish ? save : folder).Enabled) return;
        if (app.Tools.YtDlp != tool) { InvalidateVersion(); return; }
        var generation = revision;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        saving = true;
        var plan = destination;
        destination = null;
        HideContent();
        try
        {
            if (!publish)
            {
                var chosen = capture.Pages.Where(p => selected.Contains(p.Number)).ToArray();
                ShowStatus();
                var path = await choose(this);
                if (closed || generation != revision || attempt.IsCancellationRequested || path is null) return;
                destination = service.ReviewPageFolder(path, chosen);
                ShowStatus();
                return;
            }
            var results = await Task.Run(() => plan!.Save(attempt.Token));
            if (!closed && revision == generation)
            {
                if (attempt.IsCancellationRequested) Reset();
                else if (results.Any(result => !result.Created))
                {
                    // A retry requires another folder review. Keep only the previously selected failures.
                    var saved = results.Where(result => result.Created).Select(result => result.Name).ToHashSet();
                    selected.RemoveWhere(number => capture.Pages.Any(page => page.Number == number && saved.Contains(page.FileName)));
                    include.Checked = Current is { } page && selected.Contains(page.Number);
                }
                status.Text = string.Join("\n", results.Select(r => $"{r.Name}   ·   {T(r.Created ? "Pages.Saved" : "Expert.ExportFailed")}"));
            }
        }
        catch (Exception) { if (!closed && generation == revision) status.Text = T("Expert.ExportFailed"); }
        finally { active = null; saving = false; RefreshActions(); }
    }

    private void Arrange()
    {
        int w = Math.Max(596, body.ClientSize.Width - 56);
        int h = AppTypography.TextHeight(36);
        var y = 12;
        void Row(Control control, int height)
        {
            control.SetBounds(14, y, w, height);
            y += height + 8;
        }
        Row(scope, DashboardVisual.LabelHeight(scope, w, 10));
        Row(source, h);
        Row(preview, h * 2);
        Row(approve, h);
        var third = (w - 16) / 3;
        simulate.SetBounds(14, y, third, h);
        clear.SetBounds(22 + third, y, third, h);
        cancel.SetBounds(30 + third * 2, y, third, h);
        y += h + 8;
        Row(responses, h);
        Row(status, h * 3);
        reveal.SetBounds(14, y, w - 260, h);
        back.SetBounds(w - 238, y, 122, h);
        next.SetBounds(w - 108, y, 122, h);
        y += h + 8;
        Row(data, h * 3);
        Row(include, h);
        folder.SetBounds(14, y, (w - 8) / 2, h);
        save.SetBounds(22 + (w - 8) / 2, y, (w - 8) / 2, h);
        content.SetBounds(body.DisplayRectangle.X, body.DisplayRectangle.Y, w + 28, y + h + 12);
    }
}
