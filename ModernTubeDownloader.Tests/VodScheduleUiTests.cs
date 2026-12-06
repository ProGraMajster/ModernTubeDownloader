using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VodScheduleEditorCommitsAndRemovesInBothShells(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var job = new DownloadQueueItem { VideoId = "scheduled", Title = "Synthetic media" };
        services.Queue.Add(job);
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            using var owner = new Form();
            var parent = host.Show(owner, 1280, 900);
            using (var editor = new VodScheduleForm(services, job))
            {
                var modal = host.ShowDialog(editor, parent, new TestViewport(700, 420));
                var surface = editor.Controls.OfType<Panel>().Single();
                Ui(host, () => Find<TextBox>(surface, "VodScheduleDate").Text = "invalid");
                Assert.False(Find<Button>(surface, "VodScheduleSave").Enabled);
                Ui(host, () => Find<TextBox>(surface, "VodScheduleDate").Text = "2030-07-12 10:30");
                Assert.True(Find<Button>(surface, "VodScheduleSave").Enabled);
                ClickAndWaitForClose(host, modal, surface, "VodScheduleSave");
            }
            var scheduled = services.Queue.Find(job.Id)!;
            var setting = Assert.IsType<VodSchedule>(scheduled.ScheduledStart);
            Assert.Equal(new DateTime(2030, 7, 12, 10, 30, 0), setting.OriginalTime.DateTime);
            using (var editor = new VodScheduleForm(services, scheduled))
            {
                var modal = host.ShowDialog(editor, parent, new TestViewport(700, 420));
                ClickAndWaitForClose(host, modal, editor.Controls.OfType<Panel>().Single(), "VodScheduleRemove");
            }
            Assert.Null(services.Queue.Find(job.Id)!.ScheduledStart);
            Assert.True(services.Queue.IsPaused);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        await services.ShutdownAsync();
    }

    private static void ClickAndWaitForClose(ModernFormsTestHost host, TestWindowHost modal, Control panel, string id)
    {
        host.Dispatcher.Post(() => Find<Button>(panel, id).PerformClick());
        var deadline = DateTime.UtcNow.AddSeconds(5);
        // The asynchronous commit can close the modal while host-wide layout is iterating its windows.
        while (!modal.IsClosed && DateTime.UtcNow < deadline)
        {
            host.Dispatcher.Drain();
            Thread.Sleep(5);
        }
        Assert.True(modal.IsClosed);
        host.Dispatcher.ThrowUnhandledExceptions();
    }
}
