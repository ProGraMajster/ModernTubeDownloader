using ModernFormsNext;
using System.Diagnostics;
using System.Text.Json;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "pl", 1.0, 100)]
    [InlineData(false, "en", 1.5, 200)]
    [InlineData(false, "pl", 2.25, 200)]
    [InlineData(true, "en", 1.0, 100)]
    [InlineData(true, "pl", 1.5, 200)]
    [InlineData(true, "en", 2.25, 200)]
    [InlineData(true, "de-DE", 2.25, 200)]
    public async Task ProfileData04SettingsExposeKeyboardActions(bool modern, string language, double dpi, int scale)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Light);
        app.Localization.SetLanguage(language);
        using (var host = ModernFormsTestHost.Create())
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Appearance.Initialize();
            AppTypography.SetScale(scale);
            using var owner = new Form();
            var view = new SettingsView(app) { Dock = DockStyle.Fill };
            AppTypography.SetDashboardPresentation(view, modern);
            view.SetDashboard(modern);
            owner.Controls.Add(view);
            var parent = host.Show(owner, new TestViewport(980, 740, dpi));
            Click(host, view, "SettingsCategoryData");
            foreach (var id in new[] { "Disk", "Lists", "Backup" })
            {
                var action = Find<Button>(view, "SettingsData" + id);
                Assert.True(action.Visible && action.Width > 0 && action.Height > 0);
                Assert.DoesNotContain("[", action.Text);
                string? shown = null;
                view.PresentData = form =>
                {
                    shown = form.AccessibilityObject.AutomationId;
                    return Task.CompletedTask;
                };
                Assert.True(parent.Input.Focus(action));
                parent.Input.PressKey(Keys.Enter);
                Pump(host, () => shown is not null);
                Assert.Equal(id switch { "Disk" => "DiskMaintenanceWindow", "Lists" => "SavedListsWindow", _ => "ProfileBackupWindow" }, shown);
            }
            foreach (var form in new Form[] { new DiskMaintenanceForm(app), new SavedListsForm(app), new ProfileBackupForm(app) })
            {
                using (form)
                {
                    TestWindowHost window = null!;
                    Ui(host, () => window = host.Show(form, new TestViewport(610, 520, dpi)));
                    var root = Root(form);
                    if (form is SavedListsForm) Pump(host, () => Find<Button>(root, "ListSave").Enabled);
                    AssertGeometry(root, $"{form.Text} {language} {scale} {dpi}");
                    if (Environment.GetEnvironmentVariable("MTD_DATA04_METRICS") == "1")
                    {
                        if (form is ProfileBackupForm)
                            Ui(host, () => Find<TextBox>(root, "ProfileDirectory").Text = @"C:\Sample\Backups");
                        using var snapshot = window.CaptureRenderedSnapshot();
                        var file = $"view-{form.AccessibilityObject.AutomationId}-{language}-{modern}-{(int)(100*dpi)}.png";
                        File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(), file), snapshot.EncodePng());
                    }
                    foreach (var button in Descendants(root).OfType<Button>().Where(b => b.Visible))
                    {
                        Assert.False(string.IsNullOrWhiteSpace(button.AccessibleAutomationId));
                        Assert.DoesNotContain("[Data.", button.Text);
                    }
                    Ui(host, form.Close);
                }
            }
        }
        await app.ShutdownAsync();
    }

    [Fact]
    public async Task ProfileData04DiskSelectionIsExplicitAndCanBeWithdrawn()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Light);
        var files = SeedMaintenance(app);
        using (var host = ModernFormsTestHost.Create())
        {
            app.Appearance.Initialize();
            using var disk = new DiskMaintenanceForm(app);
            Ui(host, () => host.Show(disk, new TestViewport(720, 600, 1.5)));
            var root = Root(disk);
            Click(host, root, "MaintenanceReview");
            var remove = Find<Button>(root, "MaintenanceRemove");
            Pump(host, () => remove.Enabled);
            foreach (var category in Enum.GetValues<DiskCategory>())
            {
                var box = Find<CheckBox>(root, "Disk" + category);
                Assert.True(box.Visible);
                Assert.Equal(category == DiskCategory.Thumbnails, box.Checked);
                Assert.False(string.IsNullOrWhiteSpace(Find<Label>(root, "DiskDetails" + category).Text));
            }
            Ui(host, () => Find<CheckBox>(root, "DiskThumbnails").Checked = false);
            Assert.False(remove.Enabled);
            Assert.True(File.Exists(files.Original));
            Ui(host, disk.Close);
        }
        await app.ShutdownAsync();
    }

    [Theory]
    [InlineData(true, "pl")]
    [InlineData(false, "en")]
    public async Task ProfileData04ListsReviewConsentAndBackupSurviveRestart(bool modern, string language)
    {
        using var fixture = new Fixture();
        int reads = 0;
        var app = await fixture.Services(AppThemeMode.Light, savedListReader: (_, _, _, _) =>
        {
            var n = ++reads == 1 ? 12 : 13;
            return Task.FromResult(new SavedListPage("Source",
                Enumerable.Range(1, n).Select(i => new SavedListItem($"A{i:D10}", new string('W', 42) + i, PublicVod: true)).ToArray(), n, false));
        });
        using (app)
        {
            app.Localization.SetLanguage(language);
            Directory.CreateDirectory(app.Settings.Current.FinalOutputDirectory);
            using (var host = ModernFormsTestHost.Create())
            {
                app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
                app.Appearance.Initialize();
                AppTypography.SetScale(modern ? 200 : 100);
                bool accept = false;
                int questions = 0;
                Task<DialogResult> Consent(MessageBoxForm prompt)
                {
                    questions++;
                    return Task.FromResult(accept ? DialogResult.Yes : DialogResult.Cancel);
                }

                void Run(Control panel, string name, string prefix)
                {
                    Assert.True(Find<Button>(panel, name).Enabled, name);
                    var previous = StoreWriteTrace.Observer;
                    long bytes = 0, writes = 0;
                    var start = Stopwatch.GetTimestamp();
                    var allocated = GC.GetTotalAllocatedBytes(true);
                    double firstTurn = 0;
                    try
                    {
                        Ui(host, () =>
                        {
                            StoreWriteTrace.Observer = (_, length) =>
                            {
                                Interlocked.Add(ref bytes, length);
                                Interlocked.Increment(ref writes);
                            };
                            try { Find<Button>(panel, name).PerformClick(); }
                            finally { StoreWriteTrace.Observer = previous; }
                        });
                        firstTurn = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        Pump(host, () => !Find<Button>(panel, prefix + "Cancel").Enabled);
                    }
                    finally { StoreWriteTrace.Observer = previous; }
                    if (Environment.GetEnvironmentVariable("MTD_DATA04_METRICS") == "1")
                    {
                        var result = new { modern, name, firstTurn, elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                            allocated = GC.GetTotalAllocatedBytes(true) - allocated, writes, bytes };
                        File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "data04.jsonl"),
                            JsonSerializer.Serialize(result) + Environment.NewLine);
                    }
                    Assert.NotEqual(app.Localization["Data.Failure"], Find<Label>(panel, prefix + "Status").Text);
                }

                using var lists = new SavedListsForm(app) { Confirm = Consent };
                Ui(host, () => host.Show(lists, new TestViewport(650, 540, 1.5)));
                var root = Root(lists);
                Pump(host, () => Find<Button>(root, "ListSave").Enabled);
                Ui(host, () => Find<TextBox>(root, "ListUrl").Text = "https://www.youtube.com/playlist?list=PLabcdefghij");
                void ListAction(string name) => Run(root, "List" + name, "SavedLists");
                ListAction("Save");
                Assert.Equal(0, reads);
                Assert.False(Find<CheckBox>(root, "ListWatch").Enabled);
                ListAction("Refresh");
                Assert.Equal(1, reads);
                Assert.Empty(app.Queue.Snapshot());
                Assert.Contains(app.Localization["Data.Baseline"], Find<Label>(root, "ListInfo").Text);
                var watch = Find<CheckBox>(root, "ListWatch");
                Assert.False(watch.Checked);
                Ui(host, () => watch.Checked = true);
                ListAction("Save");
                ListAction("Refresh");
                Assert.Equal(2, reads);
                Assert.True(Find<Button>(root, "ListNext").Enabled);
                ListAction("Next");
                var item = Find<CheckBox>(root, "ListRow0");
                Assert.Contains(app.Localization["Data.Added"], item.Text);
                Ui(host, () => item.Checked = true);
                AssertGeometry(root, "review");
                ListAction("Prepare");
                Assert.Equal(1, questions);
                Assert.Empty(app.Queue.Snapshot());
                accept = true;
                ListAction("Prepare");
                Assert.Equal(2, questions);
                Assert.Contains(app.Localization["Batch.Paused"], Find<Label>(root, "SavedListsStatus").Text);
                Assert.Empty(app.Queue.Snapshot());
                accept = false;
                ListAction("Remove");
                Assert.Equal(3, questions);
                Ui(host, () => Find<CheckBox>(root, "ListAuto").Checked = true);
                ListAction("Save");
                Assert.Equal(4, questions);
                accept = true;
                ListAction("Save");
                Assert.Equal(5, questions);
                Assert.True(Find<CheckBox>(root, "ListAuto").Checked);
                Ui(host, () => Find<CheckBox>(root, "ListPause").Checked = true);
                ListAction("Save");
                Assert.Equal(5, questions);
                Ui(host, () =>
                {
                    Find<CheckBox>(root, "ListAuto").Checked = false;
                    Find<CheckBox>(root, "ListPause").Checked = false;
                });
                ListAction("Save");
                accept = false;
                Ui(host, lists.Close);

                using var backup = new ProfileBackupForm(app) { Confirm = Consent };
                Ui(host, () => host.Show(backup, new TestViewport(650, 540, 2.25)));
                var panel = Root(backup);
                void ProfileAction(string name) => Run(panel, "Profile" + name, "ProfileBackup");
                Ui(host, () =>
                {
                    foreach (var id in new[] { "Settings", "Presets", "History", "Batch", "Queue", "Live" })
                        Find<CheckBox>(panel, "Profile" + id).Checked = false;
                    Find<NumericUpDown>(panel, "ProfileKeep").Value = 3;
                });
                ProfileAction("Save");
                ProfileAction("Create");
                var file = Find<TextBox>(panel, "ProfileArchive").Text;
                Assert.True(File.Exists(file));
                ProfileAction("Preview");
                var restore = Find<Button>(panel, "ProfileRestore");
                Assert.True(restore.Enabled);
                AssertGeometry(panel, "restore preview");
                ProfileAction("Restore");
                Assert.Equal(6, questions);
                Assert.Equal(ProfileRestoreStatus.None, app.Backups.Restore.Status);
                Assert.False(restore.Enabled);
                ProfileAction("Preview");
                Ui(host, () => Find<CheckBox>(panel, "ProfileWatches").Checked = false);
                Assert.False(restore.Enabled);
                ProfileAction("Preview");
                var summary = Find<Label>(panel, "ProfileSummary");
                Assert.Contains(app.Localization["Data.ResetWatches"], summary.Text);
                AssertGeometry(panel, "list-only restore preview");
                Ui(host, () => Find<CheckBox>(panel, "ProfileWatches").Checked = true);
                ProfileAction("Preview");
                Assert.DoesNotContain(app.Localization["Data.ResetWatches"], summary.Text);
                accept = true;
                ProfileAction("Restore");
                Assert.Equal(7, questions);
                Assert.Equal(ProfileRestoreStatus.Prepared, app.Backups.Restore.Status);
                Ui(host, backup.Close);
            }
            Assert.True(Assert.Single(await app.SavedLists.ReadAsync()).IsWatching);
            await app.ShutdownAsync();
        }
        using var reopened = AppServices.CreateCore(AppPaths.Create(fixture.Root), new HttpClient(new UnavailableGitHub()),
            null, null, null, true, NotesVersion);
        Assert.Equal(ProfileRestoreStatus.Restored, reopened.Backups.Restore.Status);
        Assert.Equal(3, reopened.Backups.Options.Keep);
        var source = Assert.Single(await reopened.SavedLists.ReadAsync());
        Assert.False(source.IsWatching);
        Assert.Equal(13, source.Current!.Length);
        Assert.Empty(reopened.Queue.Snapshot());
        Assert.True(await reopened.Batch.HasUnfinishedSessionsAsync());
        await reopened.ShutdownAsync();
    }
}
