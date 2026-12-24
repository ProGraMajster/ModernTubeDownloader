using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, 100, "en")]
    [InlineData(true, 200, "pl")]
    public async Task DiskMaintenanceFormRequiresReviewAndConsentAndReportsOnlyActuallyRemovedBytes(
        bool modern, int scale, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(modern ? AppThemeMode.Dark : AppThemeMode.Light);
        var files = SeedMaintenance(app);
        var text = app.Localization;
        text.SetLanguage(language);
        using (var host = ModernFormsTestHost.Create())
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Appearance.Initialize();
            AppTypography.SetScale(scale);
            using var form = new DiskMaintenanceForm(app);
            var window = host.Show(form, modern ? 610 : 800, modern ? 550 : 600);
            form.Confirm = prompt => host.ShowDialog(prompt, window, new TestViewport(910, 520)).DialogCompletion!;
            var root = Root(form);
            var budget = Find<NumericUpDown>(root, "MaintenanceBudget");
            var save = Find<Button>(root, "MaintenanceSave");
            var review = Find<Button>(root, "MaintenanceReview");
            var remove = Find<Button>(root, "MaintenanceRemove");
            var sizes = Find<Label>(root, "MaintenanceSizes");
            var eligible = Find<Label>(root, "MaintenanceEligible");
            var summary = Find<Label>(root, "MaintenanceSummary");
            var status = Find<Label>(root, "MaintenanceStatus");
            Assert.Equal(0m, budget.Minimum);
            Assert.Equal(4096m, budget.Maximum);
            Assert.Equal(256m, budget.Value);
            Assert.Empty(sizes.Text);
            Assert.False(save.Enabled);
            Assert.False(remove.Enabled);
            void Inspect()
            {
                Click(host, root, "MaintenanceReview");
                Pump(host, () => remove.Enabled);
                Assert.True(File.Exists(files.Original));
                Assert.Equal(text.Get("Maintenance.Sizes", 2, files.OriginalBytes + files.NotificationBytes,
                    1, files.NotificationBytes, 1, 4), sizes.Text);
                Assert.Equal(text.Get("Maintenance.Eligible", 1, files.OriginalBytes), eligible.Text);
                Assert.Contains(text["Maintenance.Complete"], summary.Text);
            }
            void Consent(bool confirm)
            {
                Click(host, root, "MaintenanceRemove");
                var buttonId = confirm ? "MaintenanceConsentConfirm" : "MaintenanceConsentCancel";
                Button? Answer() => host.Windows.Where(item => !item.IsClosed && item.FormRoot is MessageBoxForm)
                    .SelectMany(item => Descendants(Root(item.FormRoot!))).OfType<Button>()
                    .SingleOrDefault(button => button.AccessibleAutomationId == buttonId);
                Pump(host, () => Answer() is not null);
                Assert.True(File.Exists(files.Original));
                Ui(host, () => Answer()!.PerformClick());
                Pump(host, () => review.Enabled);
                Assert.False(remove.Enabled);
            }

            Inspect();
            Ui(host, () => budget.Value = 0);
            Assert.Equal(256, app.Settings.Current.ThumbnailDiskBudgetMiB);
            Assert.False(remove.Enabled);
            Assert.False(review.Enabled);
            Assert.Empty(sizes.Text);
            Click(host, root, "MaintenanceSave");
            Pump(host, () => review.Enabled);
            Assert.Equal(text["Settings.Saved"], status.Text);
            Assert.Equal(0, app.Settings.Current.ThumbnailDiskBudgetMiB);
            Assert.True(File.Exists(files.Original));
            Assert.False(remove.Enabled);
            Inspect();
            AssertGeometry(root, $"Thumbnail maintenance at {scale}%");
            Assert.DoesNotContain(app.Paths.RootDirectory, string.Join(" ", Descendants(root).Select(control => control.Text)));
            Consent(false);
            Assert.Equal(text["Maintenance.Cancelled"], status.Text);
            Assert.True(File.Exists(files.Original));

            Inspect();
            using (File.Open(files.Original, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Consent(true);
                Assert.Equal(text.Get("ExpertCache.Cleared", 0, 0), status.Text);
                Assert.True(File.Exists(files.Original));
            }
            Inspect();
            Consent(true);
            Assert.Equal(text.Get("ExpertCache.Cleared", 1, files.OriginalBytes), status.Text);
            Assert.Equal(text.Get("Maintenance.Sizes", 1, files.NotificationBytes, 1, files.NotificationBytes, 1, 4), sizes.Text);
            Assert.False(File.Exists(files.Original));
            Assert.True(File.Exists(files.Notification));
            Assert.True(File.Exists(files.Unmanaged));
            Click(host, root, "MaintenanceClose");
            Pump(host, () => window.IsClosed);
        }
        var reopened = new SettingsService(app.Paths, new NullAppLogger());
        await reopened.LoadAsync();
        Assert.False(reopened.LoadFailed);
        Assert.Equal(0, reopened.Current.ThumbnailDiskBudgetMiB);
        await app.ShutdownAsync();
    }

    [Fact]
    public async Task DiskMaintenanceFormFailedSaveRestoresPolicyAndLateConfirmationCannotOverrideCancellation()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Light);
        var files = SeedMaintenance(app);
        using (var host = ModernFormsTestHost.Create())
        {
            app.Appearance.Initialize();
            using var form = new DiskMaintenanceForm(app);
            var window = host.Show(form, 800, 570);
            var root = Root(form);
            var budget = Find<NumericUpDown>(root, "MaintenanceBudget");
            var save = Find<Button>(root, "MaintenanceSave");
            var review = Find<Button>(root, "MaintenanceReview");
            var remove = Find<Button>(root, "MaintenanceRemove");
            var status = Find<Label>(root, "MaintenanceStatus");
            Ui(host, () => budget.Value = 4096);
            using (File.Open(app.Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(host, root, "MaintenanceSave");
                Pump(host, () => save.Enabled);
                Assert.Equal(app.Localization["Maintenance.Failed"], status.Text);
                Assert.Equal(256, app.Settings.Current.ThumbnailDiskBudgetMiB);
                Assert.False(review.Enabled);
                Assert.False(remove.Enabled);
            }
            Click(host, root, "MaintenanceSave");
            Pump(host, () => review.Enabled);
            Assert.Equal(4096, app.Settings.Current.ThumbnailDiskBudgetMiB);
            var answer = new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            form.Confirm = _ => answer.Task;
            Click(host, root, "MaintenanceReview");
            Pump(host, () => remove.Enabled);
            Click(host, root, "MaintenanceRemove");
            Assert.False(review.Enabled);
            Assert.False(remove.Enabled);
            Click(host, root, "MaintenanceCancel");
            answer.SetResult(DialogResult.Yes);
            Pump(host, () => review.Enabled);
            Assert.Equal(app.Localization["Maintenance.Cancelled"], status.Text);
            Assert.False(remove.Enabled);
            Assert.True(File.Exists(files.Original));

            Click(host, root, "MaintenanceReview");
            Pump(host, () => remove.Enabled);
            form.Confirm = _ =>
            {
                app.Settings.Current.ThumbnailDiskBudgetMiB = 1;
                return Task.FromResult(DialogResult.Yes);
            };
            Click(host, root, "MaintenanceRemove");
            Assert.False(remove.Enabled);
            Assert.False(review.Enabled);
            Assert.True(File.Exists(files.Original));
            Click(host, root, "MaintenanceClose");
            Pump(host, () => window.IsClosed);
        }
        await app.ShutdownAsync();
    }

    private static (string Original, string Notification, string Unmanaged, long OriginalBytes, long NotificationBytes)
        SeedMaintenance(AppServices app)
    {
        var bytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var owner = new ThumbnailRetention(app.Paths, new NullAppLogger(), null);
        var key = ThumbnailRetention.Key("https://fixture.invalid/sample");
        owner.Store(key, bytes, default);
        Assert.True(owner.StoreNotification(key, bytes));
        var original = owner.OriginalPath(key);
        var notification = owner.NotificationPath(key);
        File.SetLastWriteTimeUtc(original, DateTime.UtcNow.AddDays(-31));
        var unmanaged = Path.Combine(app.Paths.ThumbnailCacheDirectory, "unrelated.dat");
        File.WriteAllBytes(unmanaged, [1, 2, 3, 4]);
        return (original, notification, unmanaged, new FileInfo(original).Length, new FileInfo(notification).Length);
    }
}
