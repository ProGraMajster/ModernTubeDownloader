using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedPresetsAndQueueBatchRenderInBothShells(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Localization.SetLanguage("pl");
        await services.DownloadPresets.SaveAsync(null, "Materiały do montażu",
            new("720", PreferredVideoContainer.Mkv, IncludeThumbnail: false));
        await services.DownloadPresets.SaveAsync(null, "Materiały archiwalne", new("best"));
        for (var index = 0; index < 6; index++)
            services.Queue.Add(new DownloadQueueItem { VideoId = $"synthetic-av-{index}", Title = $"Materiał testowy {index + 1}",
                Priority = (DownloadPriority)(index % 3) });
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            using var owner = new Form();
            using var batch = new BatchImportView(services);
            batch.SetDashboard(modern);
            owner.Controls.Add(batch);
            var shell = host.Show(owner, 1280, 980);
            Assert.True(Find<Button>(batch, "BatchNamedPreset").Enabled);
            using (var presets = new NamedDownloadPresetsForm(services, true))
            {
                var modal = host.ShowDialog(presets, shell, new TestViewport(730, 780));
                var panel = presets.Controls.OfType<Control>().Single();
                var picker = Find<ComboBox>(panel, "NamedPresetList");
                var name = Find<TextBox>(panel, "NamedPresetName");
                Pump(host, () => picker.Items.Count == 2);
                Ui(host, () => picker.SelectedIndex = 1);
                Assert.Equal("Materiały archiwalne", name.Text);
                Ui(host, () => picker.SelectedIndex = 0);
                Assert.Equal("Materiały do montażu", name.Text);
                Assert.Equal("Folder docelowy", Find<TextBox>(panel, "NamedPresetDirectory").AccessibleName);
                Assert.Equal("Użyj zapisanego presetu", Find<Button>(panel, "PresetUse").Text);
                if (Environment.GetEnvironmentVariable("MTD_STAGE6A2_EVIDENCE") is { Length: > 0 } directory)
                {
                    using var snapshot = modal.CaptureRenderedSnapshot();
                    Save(directory, "named-presets", snapshot.EncodePng());
                }
                Ui(host, presets.Close);
                Pump(host, () => modal.IsClosed);
            }
            using (var queue = new QueueBatchForm(services))
            {
                var modal = host.ShowDialog(queue, shell, new TestViewport(800, 720));
                var panel = queue.Controls.OfType<Control>().Single();
                var button = Find<Button>(panel, "QueueBatchSelectPage");
                Assert.True(button.Enabled);
                Assert.Equal("Zaznacz wyniki filtra", Find<Button>(panel, "QueueBatchSelectAll").Text);
                Click(host, panel, "QueueBatchSelectPage");
                Assert.True(Find<Button>(panel, "QueueBatchReview").Enabled);
                if (Environment.GetEnvironmentVariable("MTD_STAGE6A2_EVIDENCE") is { Length: > 0 } directory)
                {
                    using var snapshot = modal.CaptureRenderedSnapshot();
                    Save(directory, "queue-batch", snapshot.EncodePng());
                }
                Ui(host, queue.Close);
                Pump(host, () => modal.IsClosed);
            }
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        await services.ShutdownAsync();

        void Save(string directory, string view, byte[] png)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, $"{view}-{(modern ? "modern" : "classic")}.png"), png);
        }
    }
}
