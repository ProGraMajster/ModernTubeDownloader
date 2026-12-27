using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Views;

internal sealed class ExpertVideoMetadataForm : Form
{
    private readonly YtDlpExpertService expert;
    private readonly LocalizationService text;
    private readonly Func<Form, Task<string?>> selectFile, selectFolder;
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Button open = new() { AccessibleAutomationId = "ExpertVideoOpen" };
    private readonly Button folder = new() { AccessibleAutomationId = "ExpertVideoFolder" };
    private readonly Button review = new() { AccessibleAutomationId = "ExpertVideoReview" };
    private readonly Button export = new() { AccessibleAutomationId = "ExpertVideoExport" };
    private readonly Button cancel = new();
    private readonly CheckBox webloc = new() { AccessibleAutomationId = "ExpertVideoWebloc", Checked = true };
    private readonly CheckBox desktop = new() { AccessibleAutomationId = "ExpertVideoDesktop", Checked = true };
    private readonly CheckBox url = new() { AccessibleAutomationId = "ExpertVideoWindowsUrl" };
    private readonly TextBox facts = ReadOnlyBox("ExpertVideoFacts"), targets = ReadOnlyBox("ExpertVideoTargets");
    private readonly Label status = AppUi.Muted();
    private readonly HashSet<ExpertShortcutFormat> written = [];
    private CancellationTokenSource? loading, busy;
    private ExpertVideoPreview? video;
    private ExpertShortcutPlan? plan;
    private string? directory;
    private bool closed;

    internal ExpertVideoMetadataForm(YtDlpExpertService expert, LocalizationService text,
        Func<Form, Task<string?>>? selectFile = null, Func<Form, Task<string?>>? selectFolder = null)
    {
        this.expert = expert;
        this.text = text;
        this.selectFile = selectFile ?? PickFileAsync;
        this.selectFolder = selectFolder ?? PickFolderAsync;
        Text = text["ExpertVideo.Title"];
        AccessibilityObject.AutomationId = "ExpertVideoWindow";
        Size = new(850, 620);
        MinimumSize = new(650, 540);
        StartPosition = FormStartPosition.CenterParent;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(body);
        Label(open, "ExpertVideo.Open");
        Label(folder, "ExpertVideo.Folder");
        Label(review, "ExpertVideo.Review");
        Label(export, "ExpertVideo.Export");
        Label(cancel, "Common.Cancel");
        AppUi.Primary(export);
        webloc.Text = ".webloc";
        desktop.Text = ".desktop";
        url.Text = url.AccessibleName = ".url";
        AppUi.BindForeground(url);
        AppUi.BindForeground(webloc);
        AppUi.BindForeground(desktop);
        facts.AccessibleName = text["ExpertVideo.Title"];
        targets.AccessibleName = text["ExpertVideo.Review"];
        foreach (var box in new[] { facts, targets }) AppUi.Input(box);
        status.Multiline = true;
        status.AccessibleAutomationId = "ExpertVideoStatus";
        open.Click += async (_, _) => await OpenAsync();
        Shown += async (_, _) => await OpenAsync();
        folder.Click += async (_, _) => await RunAsync(async token =>
        {
            if (await this.selectFolder(this) is not { } selected || closed || token.IsCancellationRequested) return;
            directory = selected;
            InvalidatePlan();
        });
        review.Click += async (_, _) => await ReviewAsync();
        export.Click += async (_, _) => await ExportAsync();
        webloc.CheckedChanged += (_, _) => InvalidatePlan();
        desktop.CheckedChanged += (_, _) => InvalidatePlan();
        url.CheckedChanged += (_, _) => InvalidatePlan();
        cancel.Click += (_, _) =>
        {
            if ((busy ?? loading) is { } active) active.Cancel();
            else Close();
        };
        Closed += (_, _) =>
        {
            closed = true;
            loading?.Cancel();
            busy?.Cancel();
            video = null;
            plan = null;
        };
        body.Controls.AddRange([open, facts, folder, webloc, desktop, url, review, targets, status, export, cancel]);
        Controls.Add(body);
        body.SizeChanged += (_, _) => Arrange();
        Arrange();
        RefreshActions();
    }

    private async Task OpenAsync()
    {
        if (busy is not null) return;
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        video = null;
        facts.Text = "";
        InvalidatePlan();
        try
        {
            if (await selectFile(this) is not { } path || closed || loading != request) return;
            status.Text = text["ExpertVideo.Reading"];
            var selected = await YtDlpExpertService.OpenVideoMetadataAsync(path, request.Token);
            if (closed || loading != request || request.IsCancellationRequested) return;
            video = selected;
            facts.Text = Describe(selected);
            status.Text = selected.SourceIssue is { } reason ? text[reason] : text["ExpertVideo.Ready"];
        }
        catch (Exception error) when (IsOperationError(error))
        {
            if (!closed && loading == request) status.Text = ErrorText(error);
        }
        finally
        {
            if (loading == request)
            {
                loading = null;
                if (!closed) RefreshActions();
            }
        }
    }

    private string Describe(ExpertVideoPreview preview)
    {
        var fields = preview.Fields;
        return string.Join(Environment.NewLine, new[] {
            text[preview.Schema == ExpertVideoSchema.Mtd ? "ExpertVideo.Mtd" : "ExpertVideo.YtDlp"],
            Line("ExpertVideo.VideoTitle", fields.Title), Line("ExpertVideo.Channel", fields.Channel),
            Line("ExpertVideo.Uploader", fields.Uploader), Line("ExpertVideo.Id", fields.Id),
            Line("ExpertVideo.Date", fields.UploadDate),
            Line("ExpertVideo.Duration", fields.Duration?.ToString("0.###", text.Culture)),
            Line("ExpertVideo.Url", fields.WebpageUrl)
        }.OfType<string>());
    }

    private string? Line(string label, string? value) => value is null ? null : $"{text[label]}  {value}";

    private async Task ReviewAsync()
    {
        if (video is not { SourceIssue: null } selected || directory is not { } destination) return;
        var formats = new List<ExpertShortcutFormat>(3);
        if (webloc.Checked) formats.Add(ExpertShortcutFormat.Webloc);
        if (desktop.Checked) formats.Add(ExpertShortcutFormat.Desktop);
        if (url.Checked) formats.Add(ExpertShortcutFormat.Url);
        await RunAsync(async token =>
        {
            var approved = await expert.ReviewShortcutsAsync(selected, destination, formats, token);
            if (closed || token.IsCancellationRequested) return;
            plan = approved;
            targets.Text = string.Join(Environment.NewLine, approved.Targets.Select(file =>
                $"{file.Path}  ·  {selected.Fields.WebpageUrl}" + (file.Occupied ? $"  ·  {text["OutputOptions.OutputCollision"]}" : "")));
            status.Text = text["ExpertVideo.Confirm"];
        });
    }

    private async Task ExportAsync()
    {
        if (plan is not { } approved) return;
        var pending = approved.Targets.Select(target => target.Format).Where(format => !written.Contains(format)).ToHashSet();
        await RunAsync(async token =>
        {
            var results = await expert.ExportShortcutsAsync(approved, pending, token);
            if (closed) return;
            foreach (var result in results.Where(result => result.ErrorKey is null)) written.Add(result.Target.Format);
            status.Text = string.Join(Environment.NewLine, approved.Targets.Select(target =>
            {
                var reason = results.SingleOrDefault(result => result.Target.Format == target.Format)?.ErrorKey;
                return $"{Path.GetFileName(target.Path)}  ·  {text[reason ?? "ExpertVideo.Saved"]}";
            }));
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (busy is not null || loading is not null) return;
        using var request = new CancellationTokenSource();
        busy = request;
        RefreshActions();
        try { await action(request.Token); }
        catch (Exception error) when (IsOperationError(error))
        { if (!closed) status.Text = ErrorText(error); }
        finally
        {
            busy = null;
            if (!closed) RefreshActions();
        }
    }

    private void InvalidatePlan()
    {
        plan = null;
        written.Clear();
        targets.Text = directory ?? "";
        status.Text = video?.SourceIssue is { } reason ? text[reason] : "";
        RefreshActions();
    }

    private void RefreshActions()
    {
        open.Enabled = busy is null;
        var available = busy is null && loading is null && video is { SourceIssue: null };
        folder.Enabled = webloc.Enabled = desktop.Enabled = url.Enabled = available;
        review.Enabled = available && directory is not null && (webloc.Checked || desktop.Checked || url.Checked) && plan is null;
        export.Enabled = available && plan is { } approved && approved.Targets.Length > written.Count;
        export.Text = text[written.Count > 0 ? "ExpertVideo.Retry" : "ExpertVideo.Export"];
    }

    private static bool IsOperationError(Exception error) => error is IOException or InvalidDataException or TimeoutException or
        OperationCanceledException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;

    private string ErrorText(Exception error) => error is OperationCanceledException ? text["Expert.Cancelled"] :
        text[error.Message.StartsWith("ExpertVideo.", StringComparison.Ordinal) ||
            error.Message is "Expert.Timeout" or "Expert.ManagedFolder" or "OutputOptions.UnsafePath" ? error.Message : "ExpertVideo.ReadFailed"];

    private async Task<string?> PickFileAsync(Form owner)
    {
        var picker = new OpenFileDialog { Title = text["ExpertVideo.Open"] };
        picker.AddFilter("JSON", "*.json");
        return await picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }

    private async Task<string?> PickFolderAsync(Form owner)
    {
        var picker = new FolderBrowserDialog { Title = text["ExpertVideo.Folder"], InitialDirectory = directory };
        return await picker.ShowDialog(owner) == DialogResult.OK ? picker.SelectedPath : null;
    }

    private static TextBox ReadOnlyBox(string id) => new AppThemeTextBox
        { ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Both, AccessibleAutomationId = id };

    private void Label(Button button, string key) { button.Text = text[key]; AppUi.Secondary(button); }

    private void Arrange()
    {
        var width = Math.Max(620, body.ClientSize.Width);
        var height = Math.Max(490, body.ClientSize.Height);
        open.SetBounds(18, 12, 234, 36);
        var split = width < 810;
        facts.SetBounds(18, 56, width - 36, height - (split ? 387 : 343));
        var top = facts.Bottom + 8;
        folder.SetBounds(18, top, 175, 36);
        review.SetBounds(width - 218, top, 200, 36);
        if (split) top += 44;
        var left = split ? 18 : 201;
        var cell = (width - left - (split ? 18 : 218)) / 3;
        webloc.SetBounds(left, top, cell, 36);
        desktop.SetBounds(left + cell, top, cell, 36);
        url.SetBounds(left + 2 * cell, top, cell, 36);
        targets.SetBounds(18, top + 44, width - 36, 83);
        status.SetBounds(18, top + 135, width - 36, 78);
        export.SetBounds(18, height - 51, 238, 36);
        cancel.SetBounds(width - 158, height - 51, 140, 36);
    }
}
