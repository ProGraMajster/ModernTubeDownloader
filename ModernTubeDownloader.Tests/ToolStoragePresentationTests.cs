using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Views;
using ModernTubeDownloader.Theming;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(true, AppThemeMode.Dark)]
    [InlineData(false, AppThemeMode.Light)]
    public async Task ToolStorageShowsHistoricalPackagesAcrossBothShells(bool modern, AppThemeMode theme)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(theme);
        foreach (var name in new[] { "historical-1", "historical-2", "historical-3" })
        {
            var bin = Directory.CreateDirectory(Path.Combine(services.Paths.ToolsDirectory, "ffmpeg", "versions", name, "bin"));
            await File.WriteAllBytesAsync(Path.Combine(bin.FullName, "ffmpeg.exe"), new byte[16 * 1024]);
            await File.WriteAllBytesAsync(Path.Combine(bin.FullName, "ffprobe.exe"), new byte[12 * 1024]);
        }

        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            using var form = new ToolStorageForm(services);
            var modal = host.Show(form, 940, 720);
            var pane = Assert.Single(form.Controls);
            Pump(host, () => Find<DataGridView>(pane, "ToolStorageVersions").Rows.Count >= 3);
            Assert.False(Find<Button>(pane, "ToolStorageCleanup").Enabled);
            var grid = Find<DataGridView>(pane, "ToolStorageVersions");
            var legacy = Enumerable.Range(0, grid.Rows.Count).First(index => grid.Rows[index].Cells[1].Value == "historical-1");
            Ui(host, () => grid.SelectedRowIndex = legacy);
            Assert.True(Find<Button>(pane, "ToolStorageLocation").Enabled);
            Assert.Contains(grid.Rows, row => row.Cells[1].Value == "historical-3");
            if (Environment.GetEnvironmentVariable("MTD_STAGE6B_EVIDENCE") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                using var frame = modal.CaptureRenderedSnapshot();
                File.WriteAllBytes(Path.Combine(directory, modern ? "tools-modern.png" : "tools-classic.png"), frame.EncodePng());
            }
        }
        await services.ShutdownAsync();
    }
}
