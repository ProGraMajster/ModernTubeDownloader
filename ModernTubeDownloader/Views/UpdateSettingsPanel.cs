using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class UpdateSettingsPanel : Panel
{
    private readonly AppServices services;
    private readonly Label heading = AppUi.Heading("", 15), versions = AppUi.Muted(), frequencyLabel = AppUi.Muted(), modeLabel = AppUi.Muted(), status = AppUi.Muted(), policyHelp = AppUi.Muted();
    private readonly DashboardToggle automatic = new(), onExit = new(), atStartup = new();
    private readonly Label startupHelp = AppUi.Muted(), startupResult = AppUi.Muted();
    private readonly ComboBox frequency = new(), mode = new();
    private readonly Button save = new(), check = new(), download = new(), install = new(), notes = new(), later = new(), skip = new();
    private readonly Button actionEvidence = new DashboardButton { AccessibleAutomationId = "ApplicationUpdateActionDiagnostics" },
        installerEvidence = new DashboardButton { AccessibleAutomationId = "ApplicationUpdateInstallerDiagnostics" };
    private readonly Panel evidenceActions = new();
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100 };
    private bool disposed, busy, policyEdited, applyingPolicy, actionFailed;
    public event EventHandler? InstallRequested;

    public UpdateSettingsPanel(AppServices services)
    {
        this.services = services;
        Height = 452;
        AccessibleAutomationId = "ApplicationUpdatesSection";
        AppUi.Card(this);
        automatic.Checked = services.Settings.Current.Updates.AutomaticChecks;
        AppUi.BindForeground(automatic); AppUi.BindForeground(onExit); AppUi.BindForeground(atStartup);
        startupHelp.Multiline = startupResult.Multiline = true;
        atStartup.Checked = services.Settings.Current.Updates.InstallAtStartup;
        AppUi.Input(frequency); AppUi.Input(mode);
        foreach (var button in new[] { save, check, download, install, notes, later, skip, actionEvidence, installerEvidence }) AppUi.Secondary(button);
        AppUi.Primary(install);
        Controls.AddRange([heading, versions, automatic, policyHelp, frequencyLabel, frequency, modeLabel, mode, save, check, status, progress, download, install, notes, later, skip, onExit]);
        evidenceActions.Controls.AddRange([actionEvidence, installerEvidence]);
        Controls.AddRange([atStartup, startupHelp, startupResult, evidenceActions]);
        atStartup.AccessibleAutomationId = "ApplicationUpdateAtStartup";
        startupResult.AccessibleAutomationId = "ApplicationUpdateStartupResult";
        automatic.AccessibleAutomationId = "ApplicationUpdateAutomatic"; onExit.AccessibleAutomationId = "ApplicationUpdateOnExit";
        save.AccessibleAutomationId = "ApplicationUpdateSave"; notes.AccessibleAutomationId = "ApplicationUpdateNotes";
        later.AccessibleAutomationId = "ApplicationUpdateLater"; skip.AccessibleAutomationId = "ApplicationUpdateSkip";
        policyHelp.AccessibleAutomationId = "ApplicationUpdatePolicyHelp"; policyHelp.Multiline = true;
        frequency.AccessibleAutomationId = "ApplicationUpdateFrequency"; mode.AccessibleAutomationId = "ApplicationUpdateMode";
        check.AccessibleAutomationId = "ApplicationUpdateCheck"; status.AccessibleAutomationId = "ApplicationUpdateStatus";
        download.AccessibleAutomationId = "ApplicationUpdateDownload"; install.AccessibleAutomationId = "ApplicationUpdateInstall";
        ApplyLocalization();
        frequency.SelectedIndex = (int)services.Settings.Current.Updates.Frequency;
        mode.SelectedIndex = (int)services.Settings.Current.Updates.Mode;
        automatic.CheckedChanged += (_, _) => { if (!applyingPolicy) policyEdited = true; };
        atStartup.CheckedChanged += (_, _) => { if (!applyingPolicy) policyEdited = true; };
        frequency.SelectedIndexChanged += (_, _) => { if (!applyingPolicy) policyEdited = true; };
        mode.SelectedIndexChanged += (_, _) => { if (!applyingPolicy) policyEdited = true; };
        save.Click += (_, _) => _ = RunAsync(async () =>
        {
            await services.Updates.ApplyPolicyAsync(automatic.Checked, (UpdateCheckFrequency)Math.Max(0, frequency.SelectedIndex),
                (UpdateInstallMode)Math.Max(0, mode.SelectedIndex), installAtStartup: atStartup.Checked);
            policyEdited = false;
        });
        check.Click += (_, _) => _ = CheckAsync();
        download.Click += (_, _) => _ = RunAsync(() => services.Updates.DownloadAsync());
        install.Click += (_, _) => InstallRequested?.Invoke(this, EventArgs.Empty);
        later.Click += (_, _) => _ = RunAsync(() => services.Updates.DeferAsync(false));
        skip.Click += (_, _) => _ = RunAsync(() => services.Updates.DeferAsync(true));
        onExit.CheckedChanged += (_, _) =>
        {
            if (busy || !services.Updates.Ready) return;
            var enabled = onExit.Checked;
            _ = RunAsync(() => services.Updates.SetInstallOnExitAsync(enabled));
        };
        notes.Click += NotesClicked;
        actionEvidence.Click += async (_, _) =>
        {
            if (FindForm() is { } owner)
                await DiagnosticsCenterForm.OpenContextAsync(services, owner, CurrentActionEvidence);
        };
        installerEvidence.Click += async (_, _) =>
        {
            if (FindForm() is { } owner && services.Updates.InstallerNotice is { } notice)
                await DiagnosticsCenterForm.OpenContextAsync(services, owner, services.Updates.State.InstallerFailureEvidence ??
                    new(DiagnosticModule.Updater, DiagnosticStage.Result, null, MessageKey: notice));
        };
        SizeChanged += (_, _) => LayoutForWidth(Width);
        services.Updates.Changed += UpdateChanged;
        services.Settings.Changed += UpdateChanged;
        services.Localization.LanguageChanged += LanguageChanged;
        Refresh();
    }

    internal Task CheckAsync() => RunAsync(() => services.Updates.CheckAsync());
    internal bool CanCheck => !busy && !disposed && check.Enabled;

    private FailureEvidence CurrentActionEvidence => (!actionFailed ? services.Updates.LastActionFailure : null) ??
        new(DiagnosticModule.Updater, DiagnosticStage.None, null, MessageKey: "Updates.Failed");

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || disposed) return;
        busy = true; actionFailed = false; Refresh();
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { services.Logger.Error("The update settings action failed.", error); actionFailed = true; }
        finally { busy = false; if (!disposed) Refresh(); }
    }
    private async void NotesClicked(object? sender, EventArgs e)
    {
        if (services.Updates.State.Available is not { } release || FindForm() is not { } owner) return;
        try
        {
            using var window = new Form { Text = services.Localization["Updates.Notes"], Size = new System.Drawing.Size(820, 620) };
            AppBranding.Apply(window);
            var content = new AppThemeTextBox { Dock = DockStyle.Fill, MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                TextAlign = ContentAlignment.TopLeft, Text = release.Notes };
            AppUi.Input(content); window.Controls.Add(content);
            await window.ShowDialog(owner);
        }
        catch (Exception error) { services.Logger.Error("Release notes could not be opened.", error); }
    }
    private void ApplyLocalization()
    {
        var text = services.Localization;
        heading.Text = text["Updates.Title"]; automatic.Text = text["Updates.Automatic"];
        policyHelp.Text = text["Updates.PolicyHelp"];
        frequencyLabel.Text = text["Updates.Frequency"]; modeLabel.Text = text["Updates.Mode"];
        var frequencyIndex = frequency.SelectedIndex; var modeIndex = mode.SelectedIndex;
        frequency.Items.Clear(); mode.Items.Clear();
        foreach (var key in new[] { "StartupDaily", "Daily", "Weekly", "EveryStartup" }) frequency.Items.Add(text["Updates." + key]);
        foreach (var key in new[] { "NotifyOnly", "AutoDownload", "InstallOnExit" }) mode.Items.Add(text["Updates." + key]);
        frequency.SelectedIndex = Math.Max(0, frequencyIndex); mode.SelectedIndex = Math.Max(0, modeIndex);
        save.Text = text["Updates.Save"]; check.Text = text["Updates.Check"]; download.Text = text["Updates.Download"];
        install.Text = text["Updates.Install"]; notes.Text = text["Updates.Notes"]; later.Text = text["Updates.Later"]; skip.Text = text["Updates.Skip"];
        onExit.Text = text["Updates.OnExit"];
        atStartup.Text = text["Updates.StartupInstall"]; startupHelp.Text = text["Updates.StartupHelp"];
        actionEvidence.Text = text["Updates.Title"] + " · " + text["Diagnostics.Center.Title"];
        installerEvidence.Text = text["Updates.Install"] + " · " + text["Diagnostics.Center.Title"];
    }
    private void Refresh()
    {
        if (disposed) return;
        if (!busy && !policyEdited)
        {
            applyingPolicy = true;
            try
            {
                automatic.Checked = services.Settings.Current.Updates.AutomaticChecks;
                atStartup.Checked = services.Settings.Current.Updates.InstallAtStartup;
                frequency.SelectedIndex = (int)services.Settings.Current.Updates.Frequency;
                mode.SelectedIndex = (int)services.Settings.Current.Updates.Mode;
            }
            finally { applyingPolicy = false; }
        }
        var state = services.Updates.State; var ready = services.Updates.Ready;
        var showAction = actionFailed || services.Updates.LastActionFailure is not null;
        var showInstaller = services.Updates.InstallerNotice is not null;
        actionEvidence.Visible = showAction;
        installerEvidence.Visible = showInstaller;
        evidenceActions.Visible = showAction || showInstaller;
        actionEvidence.Enabled = installerEvidence.Enabled = !busy;
        startupResult.Text = services.Localization.Get("Updates.StartupLastResult",
            services.Localization[state.LastStartupResultKey ?? "Updates.StartupNotAttempted"]);
        versions.Text = services.Localization.Get("Updates.Versions", services.Updates.CurrentVersion, state.Available?.Version ?? "—");
        status.Text = services.Localization[actionFailed ? "Updates.Failed" : services.Updates.StatusKey];
        AppUi.BindForeground(status, actionFailed || state.InstallationFailed || state.InstallerRestartUnconfirmed || services.Updates.StatusKey == "Updates.Failed" ? AppThemeTokens.Error : ready ? AppThemeTokens.Success : AppThemeTokens.TextSecondary);
        progress.Value = (int)Math.Clamp(services.Updates.Progress, 0, 100);
        download.Enabled = !busy && state.Available is not null && !ready;
        install.Enabled = !busy && ready && !services.Updates.InstallationPending;
        check.Enabled = save.Enabled = !busy;
        notes.Enabled = later.Enabled = skip.Enabled = !busy && state.Available is not null;
        onExit.Enabled = !busy && ready && !services.Updates.InstallationPending;
        if (onExit.Checked != state.InstallOnExit)
        { var previous = busy; busy = true; onExit.Checked = state.InstallOnExit; busy = previous; }
        LayoutForWidth(Width);
    }
    public void LayoutForWidth(int width)
    {
        if (AppTypography.IsDashboard(this))
        {
            if (width <= 48) return;
            var innerWidth = width - 32; var line = AppTypography.TextHeight(36); var label = AppTypography.TextHeight(24);
            heading.SetBounds(16,16,innerWidth,AppTypography.TextHeight(32)); versions.Multiline = true;
            versions.SetBounds(16,heading.Bottom+8,innerWidth,DashboardVisual.LabelHeight(versions,innerWidth,3));
            policyHelp.SetBounds(16,versions.Bottom+10,innerWidth,DashboardVisual.LabelHeight(policyHelp,innerWidth,5));
            automatic.SetBounds(16,policyHelp.Bottom+12,innerWidth,AppTypography.TextHeight(54));
            frequencyLabel.SetBounds(16,automatic.Bottom+10,innerWidth,label); frequency.SetBounds(16,frequencyLabel.Bottom+4,innerWidth,line);
            modeLabel.SetBounds(16,frequency.Bottom+10,innerWidth,label); mode.SetBounds(16,modeLabel.Bottom+4,innerWidth,line);
            status.Multiline = true; status.SetBounds(16,mode.Bottom+12,innerWidth,DashboardVisual.LabelHeight(status,innerWidth,4)); progress.SetBounds(16,status.Bottom+6,innerWidth,5);
            var buttons = new[] { save,check,download,install,notes,later,skip }; var y = progress.Bottom+12; var x = 16;
            foreach (var button in buttons)
            {
                DashboardVisual.Button(button, button == install || button == save);
                var buttonWidth = Math.Min(innerWidth, DashboardVisual.ActionWidth(button));
                if (x > 16 && x + buttonWidth > 16 + innerWidth) { x = 16; y += line + 8; }
                button.SetBounds(x,y,buttonWidth,line); x += buttonWidth + 8;
            }
            onExit.SetBounds(16,buttons[^1].Bottom+10,innerWidth,AppTypography.TextHeight(44));
            atStartup.SetBounds(16,onExit.Bottom+10,innerWidth,AppTypography.TextHeight(68));
            startupHelp.SetBounds(16,atStartup.Bottom+8,innerWidth,DashboardVisual.LabelHeight(startupHelp,innerWidth,10));
            startupResult.SetBounds(16,startupHelp.Bottom+8,innerWidth,DashboardVisual.LabelHeight(startupResult,innerWidth,5));
            Height=LayoutEvidence(16, innerWidth, line)+16; return;
        }

        var inner = Math.Max(480, width - 48);
        // Commit the panel height only after all rows have been measured. SizeChanged
        // invokes this layout too; alternating an intermediate and final height
        // recursively re-entered native startup until the UI stack overflowed.
        policyHelp.SetBounds(24, 440, inner, 70);
        heading.SetBounds(24, 20, inner, 30); versions.SetBounds(24, 56, inner, 28);
        automatic.SetBounds(24, 94, inner, 30);
        frequencyLabel.SetBounds(24, 138, 190, 30); frequency.SetBounds(220, 136, inner - 196, 36);
        modeLabel.SetBounds(24, 182, 190, 30); mode.SetBounds(220, 180, inner - 196, 36);
        save.SetBounds(24, 230, 208, 38); check.SetBounds(244, 230, 208, 38);
        status.SetBounds(24, 282, inner, 30); progress.SetBounds(24, 316, inner, 8);
        download.SetBounds(24, 340, 136, 38); install.SetBounds(170, 340, 148, 38); notes.SetBounds(328, 340, 160, 38);
        later.SetBounds(24, 390, 136, 38); skip.SetBounds(170, 390, 148, 38); onExit.SetBounds(328, 390, Math.Max(150, inner - 304), 38);
        atStartup.SetBounds(24, policyHelp.Bottom + 12, inner, AppTypography.TextHeight(60));
        startupHelp.SetBounds(24, atStartup.Bottom + 8, inner, DashboardVisual.LabelHeight(startupHelp, inner, 10));
        startupResult.SetBounds(24, startupHelp.Bottom + 8, inner, DashboardVisual.LabelHeight(startupResult, inner, 5));
        Height = LayoutEvidence(24, inner, AppTypography.TextHeight(36)) + 20;
    }

    private int LayoutEvidence(int left, int width, int height)
    {
        var top = startupResult.Bottom;
        if (!evidenceActions.Visible) return top;
        var bottom = 0;
        foreach (var button in new[] { actionEvidence, installerEvidence })
        {
            if (!button.Visible) continue;
            button.SetBounds(0, bottom + 8, Math.Min(width, DashboardVisual.ActionWidth(button)), height);
            bottom = button.Bottom;
        }
        evidenceActions.SetBounds(left, top, width, bottom);
        return evidenceActions.Bottom;
    }
    private void UpdateChanged(object? sender, EventArgs e) => Application.RunOnUIThread(Refresh);
    private void LanguageChanged(object? sender, EventArgs e) => Application.RunOnUIThread(() => { if (!disposed) { var edited = policyEdited; ApplyLocalization(); policyEdited = edited; Refresh(); } });
    protected override void Dispose(bool disposing)
    {
        if (disposing) { disposed = true; services.Updates.Changed -= UpdateChanged; services.Localization.LanguageChanged -= LanguageChanged; }
        if (disposing) services.Settings.Changed -= UpdateChanged;
        base.Dispose(disposing);
    }
}
