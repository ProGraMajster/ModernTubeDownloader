using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DiagnosticsCenterForm
{
    private Label? supportState;

    private void BuildSupport()
    {
        supportState = AppUi.Heading("", 12);
        supportState.AccessibleAutomationId = "DiagnosticsSupportState";
        Add(supportState, 32);
        var modules = new[] { (DiagnosticModule?)null, DiagnosticModule.Updater, DiagnosticModule.Batch, DiagnosticModule.Organizer,
            DiagnosticModule.Downloads, DiagnosticModule.Application, DiagnosticModule.Performance, DiagnosticModule.Tools };
        var module = new ComboBox { AccessibleName = T("Module"), AccessibleAutomationId = "DiagnosticsSupportModule" };
        foreach (var value in modules)
            module.Items.Add(T(value switch
            {
                null => "All", DiagnosticModule.Application => "SupportUi", DiagnosticModule.Updater => "Updates",
                DiagnosticModule.Performance => "Performance", _ => "Support." + value
            }));
        module.SelectedIndex = 0;
        AppUi.Input(module);
        Add(module, 36, true);

        TimeSpan?[] durations = [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60), null];
        var duration = new ComboBox { AccessibleName = T("Duration"), AccessibleAutomationId = "DiagnosticsSupportDuration" };
        foreach (var option in durations) duration.Items.Add(option is { } value ? F("SupportMinutes", value.TotalMinutes) : T("SupportUntilStopped"));
        duration.SelectedIndex = 1;
        AppUi.Input(duration);
        Add(duration, 36, true);

        Add(Button("SupportStart", T("SupportStart"), () =>
        {
            diagnostics.StartSupport(modules[Math.Max(0, module.SelectedIndex)], durations[Math.Max(0, duration.SelectedIndex)]);
            UpdateVisible();
        }), 36, true);
        Add(Button("SupportStop", T("SupportStop"), () => { diagnostics.StopSupport(); UpdateVisible(); }), 36, true);
        foreach (var marker in Enum.GetValues<DiagnosticCheckpoint>())
            Add(Button("Support" + marker, T("Support." + marker),
                () => _ = WorkAsync(async token =>
                {
                    await diagnostics.MarkSupportAsync(marker, token);
                    token.ThrowIfCancellationRequested();
                    status.Text = T("SupportMarkerSaved");
                })), 36, true);

        var report = new AppThemeTextBox
        {
            AccessibleName = T("BundleReport"), AccessibleAutomationId = "DiagnosticsSupportBundleReport",
            ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Vertical
        };
        AppUi.Input(report);
        Add(Button("BundleReview", T("BundleReview"), () => _ = WorkAsync(async token =>
        {
            var dialog = new OpenFileDialog();
            dialog.AddFilter("ZIP", "*.zip");
            if (await dialog.ShowDialog(this) != DialogResult.OK || dialog.FileName is not { } file) { status.Text = ""; return; }
            report.Text = "";
            var value = await diagnostics.ReviewBundleAsync(file, token);
            token.ThrowIfCancellationRequested();
            report.Text = value;
            status.Text = "";
        })), 36, true);
        Add(Button("SupportCancel", services.Localization["Common.Cancel"], () => query?.Cancel()), 36, true);
        Add(report, 290);
    }
}
