using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private Control Diagnostics()
    {
        var page = new MobileFlow(Surface);
        page.Add(Caption(L("Diagnostics", "Diagnostyka"), 22, bold: true), 48);
        diagnosticText = new TextBox
        {
            ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Vertical,
            AccessibleName = L("Platform diagnostics", "Diagnostyka platformy"), AccessibleAutomationId = "PlatformDiagnostics"
        };
        WithFont(diagnosticText, 11);
        StyleEntry(diagnosticText);
        page.Add(diagnosticText, 315);
        var progress = new ProgressBar { Maximum = 8, AccessibleName = L("Dispatcher test progress", "Postęp testu dispatchera"),
            AccessibleAutomationId = "DispatcherProgress" };
        var run = ActionButton(L("Test dispatcher", "Test dispatchera"), "DispatcherTest");
        var export = ActionButton(L("Export report", "Eksportuj raport"), "ExportDiagnostics", primary: true);
        var result = Caption("", 11, muted: true, wrap: true);
        run.Click += async (_, _) => await RunDispatcherTestAsync(run, progress, result);
        export.Click += async (_, _) => await ExportAsync(export, result);
        page.Add(progress, 22);
        page.AddPair(run, export, 51);
        page.Add(result, 50);
        var collection = ActionButton(L("CollectionView benchmark", "Pomiar CollectionView"), "CollectionBenchmark");
        collection.Click += (_, _) =>
        {
            diagnostics = false;
            collectionDiagnostic = true;
            Replace(() => new AlphaHistory(this));
        };
        page.Add(collection, 45);
        return page;
    }

    private void RefreshDiagnostics()
    {
        if (diagnosticText is { Disposing: false } box) box.Text = DiagnosticsReport();
    }

    private string DiagnosticsReport()
    {
        var backend = AndroidWindowKit.Current;
        var snapshot = backend.GetWindowingDiagnostics();
        var window = snapshot.Windows.FirstOrDefault(entry => entry.Main);
        var activity = backend.ActivityTracker.CurrentActivity;
        var display = activity?.Resources?.DisplayMetrics;
        var framework = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(attribute => attribute.Key == "ModernFormsNextNuGetVersion").Value;
        return string.Join(Environment.NewLine,
            $"ModernTubeDownloader {GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}",
            $"ModernFormsNext NuGet {framework}",
            RuntimeInformation.FrameworkDescription,
            $"Android API {((int)global::Android.OS.Build.VERSION.SdkInt)}",
            $"Process ABI {RuntimeInformation.ProcessArchitecture}",
            $"Supported ABI {string.Join(", ", global::Android.OS.Build.SupportedAbis ?? [])}",
            $"Memory page {Environment.SystemPageSize} bytes",
            $"DPI {display?.DensityDpi} · density {display?.Density:F2}",
            $"Font scale {activity?.Resources?.Configuration?.FontScale:F2}",
            $"Surface {window?.LogicalSize.Width} × {window?.LogicalSize.Height} dp",
            $"Safe insets {window?.Insets}",
            $"Lifecycle {snapshot.ActivityState} · host {snapshot.HostGeneration}",
            $"Attached {snapshot.Attached} · visible {window?.Visible}",
            $"Dispatcher main thread {backend.Dispatcher.CheckAccess()} · paints {window?.PaintCount}",
            RuntimeSummary(Runtime.Snapshot),
            "Runtime events · " + string.Join(", ", Runtime.Diagnostics.TakeLast(12).Select(entry => entry.Code)));
    }

    private async Task RunDispatcherTestAsync(Button trigger, ProgressBar progress, Label result)
    {
        trigger.Enabled = false;
        progress.Value = 0;
        var token = lifetime.Token;
        try
        {
            for (var step = 1; step <= progress.Maximum; step++)
            {
                var completed = step;
                await Task.Delay(110, token).ConfigureAwait(false);
                await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (progress.Disposing) return;
                    progress.Value = completed;
                    if (completed != progress.Maximum) return;
                    RefreshDiagnostics();
                    SetLabel(result, L("Eight updates reached the Android UI thread.", "Osiem aktualizacji dotarło do wątku UI Androida."));
                    global::Android.Util.Log.Info("MTDAlpha", "DISPATCHER_PASS updates=8");
                }, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
            {
                if (!trigger.Disposing) trigger.Enabled = true;
            }).ConfigureAwait(false);
        }
    }

    private async Task ExportAsync(Button trigger, Label result)
    {
        trigger.Enabled = false;
        try
        {
            var report = DiagnosticsReport();
            var picker = new SaveFileDialog { Title = L("Export platform diagnostics", "Eksportuj diagnostykę platformy"),
                FileName = "mtd-alpha-diagnostics.txt", DefaultExtension = "txt" };
            picker.AddFilter("Text", "*.txt");
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.SelectedFiles.FirstOrDefault() is not { } target) return;
            using var storageItem = target as IDisposable;
            await using var stream = await target.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(report.AsMemory(), lifetime.Token);
            SetLabel(result, L("Diagnostics exported.", "Wyeksportowano diagnostykę."));
            global::Android.Util.Log.Info("MTDAlpha", "DIAGNOSTICS_EXPORTED");
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SetLabel(result, L("The selected destination could not be written.", "Nie udało się zapisać do wybranego miejsca."));
            global::Android.Util.Log.Warn("MTDAlpha", $"DIAGNOSTICS_EXPORT_FAILED {error.GetType().Name}");
        }
        finally { if (!trigger.Disposing) trigger.Enabled = true; }
    }
}
