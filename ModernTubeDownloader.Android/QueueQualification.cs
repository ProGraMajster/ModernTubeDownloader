#if QUEUE_QUALIFICATION
using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Android.Runtime;

namespace ModernTubeDownloader.Android;

internal static class QueueQualification
{
    private static int armed;

    internal static void Arm(QueueCheckpoint point) => Volatile.Write(ref armed, (int)point + 1);

    internal static void Checkpoint(QueueCheckpoint point, ModernTubeDownloader.Models.DownloadAttempt owner)
    {
        if (Interlocked.CompareExchange(ref armed, 0, (int)point + 1) != (int)point + 1) return;
        global::Android.Util.Log.Info("MTDQueueQualification", $"CHECKPOINT {point} job={owner.JobId:N} attempt={owner.AttemptId:N}");
        Thread.Sleep(TimeSpan.FromSeconds(24));
    }
}

internal sealed partial class AlphaForm
{
    internal void RunQualificationCommand(string? command)
    {
        if (command is null) return;
        var fixture = command switch
        {
            "fixture-media" or "fixture-verified" or "fixture-published" or "fixture-claimed" => "media",
            "fixture-slow" or "fixture-transfer" => "media-slow",
            "fixture-combined" => "combined",
            _ => null
        };
        if (fixture is not null)
        {
            var point = command switch
            {
                "fixture-verified" => QueueCheckpoint.Verified,
                "fixture-published" => QueueCheckpoint.Published,
                "fixture-claimed" => QueueCheckpoint.Claimed,
                "fixture-transfer" => QueueCheckpoint.Transfer,
                _ => (QueueCheckpoint?)null
            };
            if (point is { } stage) QueueQualification.Arm(stage);
            setupFixture = fixture;
            setupAddress = $"fixture:{fixture}";
            selectedFormat = "";
            embedCaptions = false;
            Navigate(AlphaTab.Home);
            ShowSetup();
            return;
        }

        if (command is "store" or "watchdog") _ = RunDiagnosticsAsync(command);
        else if (command is "bench-100" or "bench-1000" or "bench-10000")
            _ = ShowSyntheticQueueAsync(int.Parse(command.AsSpan(6), System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task RunDiagnosticsAsync(string scenario)
    {
        try
        {
            if (scenario == "store")
                await Task.Run(() => QueueStoreQualification.Run(QualificationDirectory())).ConfigureAwait(false);
            else
                await Runtime.QualifyWatchdogAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Error("MTDQueueQualification", $"{scenario} {error}");
        }
    }

    private async Task ShowSyntheticQueueAsync(int count)
    {
        var items = await Task.Run(() => QueueStoreQualification.Synthetic(QualificationDirectory(), count)).ConfigureAwait(false);
        await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
        {
            tab = AlphaTab.Downloads;
            details = diagnostics = formatPicker = false;
            QueueView? view = null;
            Replace(() => view = new QueueView(this, new(true, false, null, 1, items, null)));
            ArrangeShell();
            AndroidWindowKit.Current.Dispatcher.Post(() => view?.LogLayout());
        }, lifetime.Token);
    }

    private string QualificationDirectory() => System.IO.Path.Combine(application.FilesDir!.AbsolutePath, "queue-qualification-tests");
}
#endif
