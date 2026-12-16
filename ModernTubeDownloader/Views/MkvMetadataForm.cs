using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class MkvMetadataForm : Form
{
    private readonly YtDlpExpertService expert;
    private readonly LocalizationService text;
    private readonly TextBox input = PathBox("MkvInputPath"), json = PathBox("MkvJsonPath"), output = PathBox("MkvOutputPath");
    private readonly Button pickInput = new(), pickJson = new(), clearJson = new(), pickOutput = new();
    private readonly Button review = new() { AccessibleAutomationId = "MkvReview" }, run = new() { AccessibleAutomationId = "MkvRun" }, cancel = new();
    private readonly CheckBox attach = new() { AccessibleAutomationId = "MkvEmbedJson" };
    private readonly Label explanation = AppUi.Muted(), result = AppUi.Muted();
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private CancellationTokenSource? active;
    private ExpertMkvPlan? approved;
    private bool closed;

    internal MkvMetadataForm(YtDlpExpertService expert, LocalizationService text)
    {
        this.expert = expert;
        this.text = text;
        Text = text["Mkv.Title"];
        AccessibilityObject.AutomationId = "MkvMetadataWindow";
        Size = new(870, 510);
        MinimumSize = new(720, 470);
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(body);
        explanation.Multiline = result.Multiline = true;
        explanation.Text = text["Mkv.Scope"];
        attach.Text = text["Mkv.Attach"];
        AppUi.BindForeground(attach);
        foreach (var field in new[] { input, json, output }) AppUi.Input(field);
        input.AccessibleName = input.Placeholder = text["Mkv.Input"];
        json.AccessibleName = json.Placeholder = text["Mkv.JsonInput"];
        output.AccessibleName = output.Placeholder = text["Mkv.Output"];
        Label(pickInput, "Mkv.Input"); Label(pickJson, "Mkv.JsonInput"); Label(pickOutput, "Mkv.Output");
        Label(clearJson, "Mkv.ClearJson"); Label(review, "Mkv.Review"); Label(run, "Expert.Run"); Label(cancel, "Common.Cancel");
        AppUi.Primary(run);
        pickInput.Click += async (_, _) => await PickFileAsync(input, "Mkv.Input", "MKV", "*.mkv");
        pickJson.Click += async (_, _) => await PickFileAsync(json, "Mkv.JsonInput", "JSON", "*.json");
        clearJson.Click += (_, _) => json.Text = "";
        pickOutput.Click += async (_, _) =>
        {
            var picker = new FolderBrowserDialog { Title = text["Mkv.Output"] };
            if (await picker.ShowDialog(this) == DialogResult.OK && !closed) output.Text = picker.SelectedPath ?? "";
        };
        review.Click += async (_, _) => await ExecuteAsync(false);
        run.Click += async (_, _) => await ExecuteAsync(true);
        cancel.Click += (_, _) => { if (active is { } task) task.Cancel(); else Close(); };
        foreach (var field in new[] { input, json, output }) field.TextChanged += (_, _) => InvalidatePlan();
        attach.CheckedChanged += (_, _) => InvalidatePlan();
        body.Controls.AddRange([explanation, input, pickInput, json, pickJson, clearJson, output, pickOutput, attach, review, run, cancel, result]);
        Controls.Add(body);
        body.SizeChanged += (_, _) => Arrange();
        Closed += (_, _) => { closed = true; active?.Cancel(); };
        Arrange();
        RefreshActions();
    }

    private void Label(Button button, string key) { button.Text = text[key]; AppUi.Secondary(button); }
    private static TextBox PathBox(string id) => new AppThemeTextBox { ReadOnly = true, AccessibleAutomationId = id };

    private async Task PickFileAsync(TextBox target, string key, string kind, string extension)
    {
        var picker = new OpenFileDialog { Title = text[key] };
        picker.AddFilter(kind, extension);
        if (await picker.ShowDialog(this) == DialogResult.OK && !closed) target.Text = picker.FileName ?? "";
    }

    private void InvalidatePlan() { approved = null; result.Text = ""; RefreshActions(); }

    private void RefreshActions()
    {
        attach.Enabled = pickInput.Enabled = pickOutput.Enabled = active is null;
        pickJson.Enabled = clearJson.Enabled = active is null && attach.Checked;
        review.Enabled = active is null && input.Text.Length > 0 && output.Text.Length > 0;
        run.Enabled = active is null && approved is not null;
    }

    private async Task ExecuteAsync(bool write)
    {
        if (active is not null || write && approved is null) return;
        using var request = new CancellationTokenSource();
        active = request;
        RefreshActions();
        try
        {
            if (write)
            {
                var name = await expert.RunMkvAsync(approved!, request.Token);
                approved = null;
                if (!closed) result.Text = text.Get("Mkv.Done", name);
            }
            else
            {
                approved = await expert.PrepareMkvAsync(input.Text, output.Text, attach.Checked,
                    json.Text.Length == 0 ? null : json.Text, request.Token);
                if (!closed) result.Text = text.Get(attach.Checked ? "Mkv.EmbedPreview" : "Mkv.CopyPreview",
                    approved.Destination, YtDlpExpertService.MkvAttachmentName, YtDlpExpertService.MkvAttachmentMime);
            }
        }
        catch (OperationCanceledException)
        {
            if (!closed) result.Text = text[request.IsCancellationRequested ? "Expert.Cancelled" : "Expert.Timeout"];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or System.Text.Json.JsonException or Infrastructure.ExternalProcessException)
        {
            approved = null;
            if (!closed) result.Text = text[error.Message.StartsWith("Mkv.", StringComparison.Ordinal) ||
                error.Message == "OutputOptions.OutputCollision" ? error.Message :
                error is InvalidOperationException ? "Mkv.Tools" : "Mkv.ToolFailed"];
        }
        finally { active = null; if (!closed) RefreshActions(); }
    }

    private void Arrange()
    {
        var width = Math.Max(600, body.ClientSize.Width);
        explanation.SetBounds(18, 12, width - 36, 58);
        var y = explanation.Bottom;
        foreach (var (field, button) in new[] { (input, pickInput), (json, pickJson), (output, pickOutput) })
        {
            var right = width - 18;
            if (field == json)
            {
                clearJson.SetBounds(right - 102, y, 102, 36);
                right -= 110;
            }
            button.SetBounds(right - 180, y, 180, 36);
            field.SetBounds(18, y, right - 206, 36);
            y += 43;
        }
        attach.SetBounds(18, y, width - 36, 34);
        y += 42;
        review.SetBounds(18, y, 158, 36); run.SetBounds(184, y, 158, 36); cancel.SetBounds(350, y, 158, 36);
        result.SetBounds(18, y + 44, width - 36, Math.Max(100, body.ClientSize.Height - y - 58));
    }
}
