using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(true, "pl")]
    [InlineData(false, "en")]
    public async Task MaintenancePaletteOpensWithoutScanningOrChangingBudget(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(language);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1250, 900);
            TestWindowHost palette = null!, modal = null!;
            DiskMaintenanceForm dialog = null!;
            owner.PresentCommandPalette = form => (palette = host.ShowDialog(form, shell)).DialogCompletion!;
            owner.PresentMaintenance = form =>
            {
                dialog = form;
                modal = host.ShowDialog(form, shell);
                return modal.DialogCompletion!;
            };
            var originalBudget = app.Settings.Current.ThumbnailDiskBudgetMiB;
            var existed = Directory.Exists(app.Paths.ThumbnailCacheDirectory);
            Assert.True(shell.Input.Focus(Find<TextBox>(owner.Controls.Owner, "DownloadUrlInput")));
            shell.Input.PressKey(Keys.Control | Keys.K);
            Pump(host, () => palette is not null);
            var title = app.Localization["Maintenance.Title"];
            Ui(host, () => Find<TextBox>(Root(palette.FormRoot!), "CommandPaletteSearch").Text = title);
            palette.Input.PressKey(Keys.Enter);
            Pump(host, () => modal is not null);
            Assert.Equal(title, dialog.Text);
            var root = Root(dialog);
            Assert.True(Find<Button>(root, "MaintenanceReview").Enabled);
            Assert.False(Find<Button>(root, "MaintenanceRemove").Enabled);
            Assert.Equal(originalBudget, (int)Find<NumericUpDown>(root, "MaintenanceBudget").Value);
            Click(host, root, "MaintenanceClose");
            Pump(host, () => modal.IsClosed);
            Assert.Equal(originalBudget, app.Settings.Current.ThumbnailDiskBudgetMiB);
            Assert.Equal(existed, Directory.Exists(app.Paths.ThumbnailCacheDirectory));
            Assert.Empty(app.Queue.Snapshot());
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }
}
