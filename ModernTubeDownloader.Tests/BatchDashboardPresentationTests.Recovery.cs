using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class BatchDashboardPresentationTests
{
    [Theory]
    [InlineData(false, AppThemeMode.Light)]
    [InlineData(false, AppThemeMode.Dark)]
    [InlineData(true, AppThemeMode.Light)]
    [InlineData(true, AppThemeMode.Dark)]
    public async Task BatchRecoveryOpensFromBothViewsAndOnlyOffersValidatedActions(bool modern, AppThemeMode theme)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mtd-batch-recovery-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var services = await CreateServicesAsync(directory);
            var healthy = await services.Batch.ImportTextAsync("https://example.test/healthy");
            var incomplete = await services.Batch.ImportTextAsync("https://example.test/incomplete");
            var brokenManifest = Path.Combine(directory, "Batch", incomplete.Id.ToString("N"), "session.json");
            Assert.True(File.Exists(brokenManifest));
            File.Delete(brokenManifest);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Settings.Current.ThemeMode = theme;
                services.Appearance.Profile.Global.Theme = (AppearanceTheme)(int)theme;
                services.Appearance.Initialize();
                services.Localization.SetLanguage("pl");
                using var owner = modern ? new Form() : new BatchImportForm(services);
                var view = modern ? new BatchImportView(services) : owner.Controls.OfType<BatchImportView>().Single();
                if (modern)
                {
                    AppTypography.SetDashboardPresentation(view, true);
                    view.SetDashboard(true);
                    owner.Controls.Add(view);
                }
                BatchRecoveryForm? dialog = null;
                view.RegisterDialog = form => { dialog = Assert.IsType<BatchRecoveryForm>(form); return null; };
                var ownerWindow = host.Show(owner, 1320, 940);
                var open = Find<Button>(view, "BatchRecovery");
                Assert.True(open.Enabled && open.Visible && open.Width > 0);
                host.Dispatcher.Post(() => open.PerformClick());
                WaitFor(() => dialog?.Controls.OfType<Panel>().Any(panel =>
                    Find<DataGridView>(panel, "BatchRecoverySessions").Rows.Count == 2) == true);
                var pane = dialog!.Controls.OfType<Panel>().Single();
                var sessions = Find<DataGridView>(pane, "BatchRecoverySessions");
                var details = Find<TextBox>(pane, "BatchRecoveryDetails");
                Assert.Contains("Częściowo odzyskiwalna", sessions.Rows[0].Cells[1].Value);
                Assert.False(details.Visible);
                host.Dispatcher.Post(() => Find<Button>(pane, "BatchRecoveryTechnical").PerformClick());
                host.ProcessPendingWork();
                Assert.True(details.Visible);
                Assert.Contains(incomplete.Id.ToString("N"), details.Text);
                Assert.False(Find<Button>(pane, "BatchRecoveryRepair").Visible);
                Assert.False(Find<Button>(pane, "BatchRecoveryContinue").Visible);
                Assert.True(Find<Button>(pane, "BatchRecoveryExport").Enabled);
                host.Dispatcher.Post(() =>
                {
                    Find<Button>(pane, "BatchRecoveryRefresh").PerformClick();
                    Find<Button>(pane, "BatchRecoveryClose").PerformClick();
                });
                WaitFor(() => Find<Label>(pane, "BatchRecoveryStatus").Text == services.Localization["Batch.Recovery.Cancelled"]);
                host.Dispatcher.Post(() => sessions.SelectedRowIndex = 1);
                host.ProcessPendingWork();
                Assert.False(Find<Button>(pane, "BatchRecoveryExport").Visible);
                var resume = Find<Button>(pane, "BatchRecoveryContinue");
                Assert.True(resume.Enabled && resume.Visible);
                host.Dispatcher.Post(() => resume.PerformClick());
                WaitFor(() => view.CurrentSession?.Id == healthy.Id);

                var artifactRoot = Environment.GetEnvironmentVariable("MTD_STAGE4_EVIDENCE");
                if (!string.IsNullOrWhiteSpace(artifactRoot))
                {
                    Directory.CreateDirectory(artifactRoot);
                    using var preview = new BatchRecoveryForm(services);
                    var previewWindow = host.ShowDialog(preview, ownerWindow, new TestViewport(840, 518));
                    var previewPanel = preview.Controls.OfType<Panel>().Single();
                    WaitFor(() => Find<DataGridView>(previewPanel, "BatchRecoverySessions").Rows.Count == 2);
                    using var image = previewWindow.CaptureRenderedSnapshot();
                    File.WriteAllBytes(Path.Combine(artifactRoot, $"recovery-{(modern ? "modern" : "classic")}-{theme}.png"), image.EncodePng());
                    preview.Close();
                    host.ProcessPendingWork();
                }

                void WaitFor(Func<bool> done)
                {
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (!done() && DateTime.UtcNow < deadline)
                    {
                        host.ProcessPendingWork();
                        Thread.Sleep(5);
                    }
                    Assert.True(done());
                }
            }
            await services.ShutdownAsync();
        }
        finally { AppearancePresentation.Current = new(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
