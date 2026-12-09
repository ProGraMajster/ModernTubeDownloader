using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class BatchDashboardPresentationTests
{
    [Fact]
    public async Task OrganizerRecoveryButtonReviewsBeforeResumingEveryApprovedMove()
    {
        var root = Directory.CreateTempSubdirectory("mtd-organizer-recovery-ui-").FullName;
        try
        {
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"));
            services.Localization.SetLanguage("pl");
            var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            var target = Path.Combine(root, "archive");
            for (var index = 1; index <= 2; index++)
            {
                var media = Path.Combine(source, $"fixture-{index}.mp4");
                await File.WriteAllBytesAsync(media, BitConverter.GetBytes(index));
                await File.WriteAllTextAsync(Path.ChangeExtension(media, ".json"), OrganizerTests.Fixture.Metadata(index));
                var plan = await services.Organizer.BuildPlanAsync(
                    [new("recovery fixture", target, Entries: [new BatchImportEntry { Url = OrganizerTests.Fixture.Url(index) }])],
                    source, recursive: true);
                var match = Assert.Single(plan.Matches);
                Assert.Equal(OrganizerMatchStatus.Found, match.Status);
                var interrupted = new OrganizerJournal { ScanRoot = source, Matches = [match], State = OrganizerJournalState.RecoveryRequired };
                await AtomicJsonFile.WriteAsync(Path.Combine(services.Organizer.JournalDirectory, $"{interrupted.Id:N}.json"), interrupted);
            }
            using (var host = ModernFormsTestHost.Create())
            using (var form = new OrganizerForm(services))
            {
                Form? modal = null;
                form.RegisterDialog = dialog => { modal = dialog; return null; };
                host.Show(form, 1460, 1000);
                var surface = Assert.Single(form.Controls);
                var review = Find<Button>(surface, "OrganizerRecoverBatch");
                WaitFor(() => review.Enabled);
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    modal = null;
                    host.Dispatcher.Post(() => review.PerformClick());
                    WaitFor(() => modal?.AccessibilityObject.AutomationId == "OrganizerConfirmBatchRecoveryWindow");
                    Assert.False(Directory.Exists(target));
                    var action = attempt == 0 ? "OrganizerConfirmBatchRecoveryCancel" : "OrganizerConfirmBatchRecoveryConfirm";
                    var button = Find<Button>(modal!.Controls.Owner, action);
                    host.Dispatcher.Post(() => button.PerformClick());
                    host.ProcessPendingWork();
                }
                WaitFor(() => Directory.Exists(target) && Directory.GetFiles(target).Length == 4 &&
                    Find<Label>(surface, "OrganizerStatus").Text.Contains("Wznowiono: 2", StringComparison.Ordinal));
                Assert.Empty(Directory.GetFiles(source));
                host.Dispatcher.ThrowUnhandledExceptions();

                void WaitFor(Func<bool> condition)
                {
                    var end = DateTime.UtcNow.AddSeconds(12);
                    while (!condition() && DateTime.UtcNow < end) { host.ProcessPendingWork(); Thread.Sleep(5); }
                    host.ProcessPendingWork();
                    Assert.True(condition());
                }
            }
            await services.ShutdownAsync();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
