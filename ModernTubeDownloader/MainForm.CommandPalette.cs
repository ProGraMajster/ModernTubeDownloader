using ModernFormsNext;
using ModernFormsNext.WindowKit.Input;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using System.Globalization;

namespace ModernTubeDownloader;

public sealed partial class MainForm
{
    private readonly Button captionPalette = new DashboardButton { AccessibleAutomationId = "CaptionCommandPalette" };
    private bool paletteOpen;
    private bool expertOpen;
    internal Func<CommandPaletteForm, Task<DialogResult>>? PresentCommandPalette { get; set; }
    internal Func<Task>? PresentExpert { get; set; }

    private void InitializeCommandPalette()
    {
        AppUi.Secondary(captionPalette);
        captionPalette.Click += (_, _) => _ = ShowCommandPaletteAsync();
        TitleBar.Controls.Add(captionPalette);
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => _ = ShowCommandPaletteAsync(),
            () => CanShowPalette() && services.Settings.Current.PaletteShortcut == CommandPaletteShortcut.ControlK),
            new KeyGesture(Keys.K, KeyModifiers.Control)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => _ = ShowCommandPaletteAsync(),
            () => CanShowPalette() && services.Settings.Current.PaletteShortcut == CommandPaletteShortcut.ControlShiftK),
            new KeyGesture(Keys.K, KeyModifiers.Control | KeyModifiers.Shift)));
    }

    private bool CanShowPalette() => !paletteOpen && !shutdownStarted && !startupInstallRequested && !startupInstallerLaunched;

    private async Task ShowCommandPaletteAsync()
    {
        if (!CanShowPalette()) return;
        var previousFocus = SettingsSearchIndex.Descendants(currentView ?? content).FirstOrDefault(control => control.Focused);
        PaletteItem? chosen = null;
        paletteOpen = true;
        try
        {
            var items = BuildCommands();
            using var form = new CommandPaletteForm(services, text["CommandPalette.Title"], query => FilterCommands(items, query));
            form.CenterOn(this);
            await (PresentCommandPalette?.Invoke(form) ?? form.ShowDialog(this));
            chosen = form.Chosen;
        }
        catch (Exception error) { services.Logger.Error("Could not display the command palette.", error); }
        finally { paletteOpen = false; }

        if (shutdownStarted) return;
        if (previousFocus is { Visible: true, CanSelect: true } &&
            SettingsSearchIndex.IsWithin(previousFocus, currentView ?? content)) previousFocus.Select();
        if (chosen?.IsAvailable == true) chosen.Execute();
    }

    private IReadOnlyList<PaletteItem> BuildCommands()
    {
        PaletteItem NavigateTo(string label, AppPageId page, string alias, AppIconKind icon) => new(text[label], text[alias], () => Navigate(page), Icon: icon);
        SettingsView OpenSettings(string category)
        {
            Navigate(AppPageId.Settings);
            var settings = settingsPage.Value;
            settings.ShowCategory(category);
            return settings;
        }
        return
        [
            NavigateTo("Nav.Downloads", AppPageId.Downloads, "Downloads.UrlPlaceholder", AppIconKind.Download),
            NavigateTo("Nav.Live", AppPageId.Live, "Live.Scheduled", AppIconKind.Live),
            NavigateTo("Nav.History", AppPageId.History, "History.Title", AppIconKind.History),
            new(text["Other.Batch.Title"], text["Batch.Path"], () => _ = OpenBatchAsync(), Icon: AppIconKind.Queue),
            new(text["Organizer.Title"], text["Organizer.Source"], () => _ = OpenOrganizerAsync(), () => !organizerOpen, AppIconKind.Folder),
            new("yt-dlp Expert CLI", text["Expert.Catalog"], () => _ = OpenExpertAsync(), () => !expertOpen),
            new(text["Access.Title"], "HTTPS mTLS PeerTube --netrc --netrc-location --username --password --video-password --client-certificate --client-certificate-key --client-certificate-password",
                () => _ = OpenSourceAccessAsync(), () => !expertOpen),
            NavigateTo("Nav.Settings", AppPageId.Settings, "Dashboard.InterfaceStyle", AppIconKind.Settings),
            new(text["Dashboard.SettingsSearch"], text["Nav.Settings"], () =>
            {
                Navigate(AppPageId.Settings);
                _ = settingsPage.Value.ShowSettingsSearchPaletteAsync(PresentCommandPalette);
            }),
            NavigateTo("Nav.Help", AppPageId.Help, "Sources.Title", AppIconKind.Help),
            NavigateTo("Nav.About", AppPageId.About, "Dashboard.Repository", AppIconKind.Info),
            new(text["Support.Action"], "Ko-fi", () => _ = OpenSupportAsync(), Icon: AppIconKind.Link),
            new(text["Sources.Title"], text["Sources.GenericHint"], () => OpenSupportedSources(this, EventArgs.Empty)),
            new(text["Diagnostics.Center.Title"], text["Settings.Category.Diagnostics"], () => _ = OpenSettings("Diagnostics").OpenDiagnosticsCenterAsync()),
            new(text["Maintenance.Title"], text["Maintenance.Budget"] + " · " + text["ExpertCache.Review"],
                () => _ = OpenMaintenanceAsync(), () => !maintenanceOpen, AppIconKind.Folder),
            new(text["Settings.OpenLogs"], text["Settings.Category.Diagnostics"], () => _ = OpenSettings("Diagnostics").OpenDiagnosticLogsAsync(),
                () => !settingsPage.IsValueCreated || settingsPage.Value.CanOpenDiagnosticLogs),
            new(text["Updates.Check"], text["Updates.Title"], () => _ = OpenSettings("Updates").CheckApplicationUpdatesAsync(),
                () => !settingsPage.IsValueCreated || settingsPage.Value.CanCheckApplicationUpdates),
            new(text["CommandPalette.FindHistory"], text["History.SearchPlaceholder"], () =>
            {
                Navigate(AppPageId.History);
                historyPage.Value.FocusSearch();
            }, () => currentView == (historyPage.IsValueCreated ? historyPage.Value : null))
        ];
    }

    private bool maintenanceOpen;
    internal Func<DiskMaintenanceForm, Task>? PresentMaintenance { get; set; }
    private async Task OpenMaintenanceAsync()
    {
        if (maintenanceOpen || shutdownStarted) return;
        maintenanceOpen = true;
        try
        {
            using var dialog = new DiskMaintenanceForm(services)
            {
#if DEBUG
                RegisterDialog = automation is null ? null : automation.RegisterWindow
#endif
            };
#if DEBUG
            using var registration = automation?.RegisterWindow(dialog);
#endif
            if (PresentMaintenance is not null) await PresentMaintenance(dialog);
            else await dialog.ShowDialog(this);
        }
        catch (Exception ex) { services.Logger.Error("Could not open thumbnail maintenance.", ex); }
        finally { maintenanceOpen = false; }
    }

    internal Func<SourceAccessForm, Task>? PresentAccess { get; set; }
    private async Task OpenSourceAccessAsync()
    {
        if (expertOpen || shutdownStarted) return;
        expertOpen = true;
        try
        {
            using var dialog = new SourceAccessForm(services);
            if (PresentAccess is not null) await PresentAccess(dialog);
            else await dialog.ShowDialog(this);
        }
        finally { expertOpen = false; }
    }

    private async Task OpenExpertAsync()
    {
        if (expertOpen || shutdownStarted) return;
        expertOpen = true;
        try
        {
            if (PresentExpert is not null) { await PresentExpert(); return; }
            using var dialog = new YtDlpExpertForm(services);
            await dialog.ShowDialog(this);
        }
        finally { expertOpen = false; }
    }

    private IReadOnlyList<PaletteItem> FilterCommands(IReadOnlyList<PaletteItem> items, string query)
    {
        if (query.Length == 0) return items;
        var compare = text.Culture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return items.Where(item => compare.IndexOf(item.Name, query, options) >= 0 ||
            compare.IndexOf(item.Aliases, query, options) >= 0).ToArray();
    }
}
