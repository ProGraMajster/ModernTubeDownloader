using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private TextBox selectionItems = null!, minimumBytes = null!, maximumBytes = null!, selectionDate = null!,
        selectionAfter = null!, selectionBefore = null!, selectionMatch = null!, selectionBreak = null!,
        selectionAge = null!, selectionLimit = null!, selectionErrors = null!;
    private CheckBox selectionRandom = null!;
    private ComboBox selectionLazy = null!, selectionFailFast = null!;
    private TextBox archiveName = null!;
    private ComboBox archiveMode = null!;
    private CheckBox archiveBreak = null!;
    private DateOnly? selectionReference;
    private int WorkflowControlsBottom { get; set; }

    private void InitializeWorkflowControls(YtDlpWorkflowIntent? workflow)
    {
        var defaults = workflow?.Selection ?? new();
        selectionReference = defaults.ReferenceDate;
        var top = 2940;
        var title = AppUi.Heading(text["Selection.Title"], 17);
        title.SetBounds(20, top, 590, 30);
        content.Controls.Add(title);
        top += 36;
        selectionItems = Field("Selection.Items", defaults.Items);
        minimumBytes = Field("Selection.MinimumBytes", defaults.MinBytes?.ToString(CultureInfo.InvariantCulture));
        maximumBytes = Field("Selection.MaximumBytes", defaults.MaxBytes?.ToString(CultureInfo.InvariantCulture));
        selectionDate = Field("Selection.Date", defaults.Date);
        selectionAfter = Field("Selection.DateAfter", defaults.DateAfter);
        selectionBefore = Field("Selection.DateBefore", defaults.DateBefore);
        selectionMatch = Field("Selection.Match", defaults.Match);
        selectionBreak = Field("Selection.BreakRule", defaults.BreakMatch);
        selectionAge = Field("Selection.Age", defaults.AgeLimit?.ToString(CultureInfo.InvariantCulture));
        selectionLimit = Field("Selection.Limit", defaults.MaxAccepted?.ToString(CultureInfo.InvariantCulture));
        selectionErrors = Field("Selection.Errors", defaults.StopAfterErrors?.ToString(CultureInfo.InvariantCulture));
        selectionLazy = Choice("Selection.Lazy", defaults.Lazy);
        selectionFailFast = Choice("Selection.FailFast", defaults.AbortOnError);
        selectionRandom = Check(text["Selection.Random"], top, "SelectionRandom");
        selectionRandom.Checked = defaults.Randomize;
        content.Controls.Add(selectionRandom);
        top += 42;
        var archiveHeading = AppUi.Heading(text["Archive.Title"], 17);
        archiveHeading.SetBounds(20, top, 590, 30);
        content.Controls.Add(archiveHeading);
        top += 36;
        archiveName = Field("Archive.Name", workflow?.Archive?.Name ?? "default");
        archiveMode = MediaPicker<DownloadArchiveMode>("Archive.Mode", top, workflow?.Archive?.Mode ?? DownloadArchiveMode.Disabled,
            Enum.GetValues<DownloadArchiveMode>(), choice => text["Archive." + choice], optional: false);
        top += 62;
        archiveBreak = Check(text["Archive.Stop"], top, "ArchiveStop");
        archiveBreak.Checked = workflow?.Archive?.StopOnExisting == true;
        content.Controls.Add(archiveBreak);
        top += 36;
        if (archiveService is not null)
        {
            var manage = new Button { Text = text["Archive.Manage"] };
            manage.SetBounds(20, top, 260, 34);
            AppUi.Secondary(manage);
            manage.Click += async (_, _) =>
            {
                if (!YtDlpArchivePolicy.IsName(archiveName.Text)) { feedback.Text = text["Archive.Invalid"]; return; }
                using var form = new DownloadArchiveForm(archiveService, text, archiveName.Text);
                await form.ShowDialog(this);
            };
            content.Controls.Add(manage);
            top += 42;
        }
        WorkflowControlsBottom = top + 12;

        TextBox Field(string key, string? value)
        {
            var control = MediaInput(key, top, value);
            top += 62;
            return control;
        }

        ComboBox Choice(string key, bool? value)
        {
            var control = MediaPicker<bool>(key, top, value, [true, false], choice => text[choice ? "Preset.Enabled" : "Preset.Disabled"]);
            top += 62;
            return control;
        }
    }

    private YtDlpWorkflowIntent? ReadWorkflow()
    {
        var scope = new YtDlpSelectionIntent(Optional(selectionItems), Long(minimumBytes), Long(maximumBytes),
            Optional(selectionDate), Optional(selectionAfter), Optional(selectionBefore), Optional(selectionMatch), Optional(selectionBreak),
            Int(selectionAge), Int(selectionLimit), Int(selectionErrors), selectionRandom.Checked, MediaValue<bool>(selectionLazy),
            MediaValue<bool>(selectionFailFast), selectionReference);
        var mode = MediaValue<DownloadArchiveMode>(archiveMode) ?? DownloadArchiveMode.Disabled;
        var archive = mode == DownloadArchiveMode.Disabled && Optional(archiveName) is null or "default" && !archiveBreak.Checked
            ? null : new DownloadArchiveIntent(Optional(archiveName) ?? "default", mode, archiveBreak.Checked);
        return YtDlpWorkflowIntent.Freeze(new(YtDlpSelectionPolicy.Freeze(scope, DateOnly.FromDateTime(DateTime.UtcNow)), archive));
    }

    private static string? Optional(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null : field.Text.Trim();
    private static long? Long(TextBox field) => Optional(field) is not { } value ? null :
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw new ArgumentException("Selection.Invalid");
    private static int? Int(TextBox field) => Long(field) is not { } number ? null :
        number <= int.MaxValue ? (int)number : throw new ArgumentException("Selection.Invalid");
}
