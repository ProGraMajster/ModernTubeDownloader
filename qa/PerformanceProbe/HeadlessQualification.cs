using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using Path = System.IO.Path;

internal static partial class HeadlessQualification
{
    private static readonly Assembly Product = typeof(MainForm).Assembly;
    private static readonly Type Diagnostics = Product.GetType("ModernTubeDownloader.Infrastructure.PerformanceDiagnostics", true)!;
    private static string GetRevision() =>
        Product.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "SourceCommit").Value!;

    internal static void Measure(string root, int records, string style, int cycles)
    {
        var paths = OpenSyntheticFixture(root);
        var modern = style switch { "Classic" => false, "Modern" => true, _ => throw new ArgumentException(nameof(style)) };
        Environment.SetEnvironmentVariable("MTD_PERFORMANCE_DIAGNOSTICS", "1");
        var start = Diagnostics.GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action<AppPaths>>();
        var stop = Diagnostics.GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action>();
        start(paths);
        var timings = new Dictionary<string, double>();
        var checkpoints = new Dictionary<string, object>();
        var roundTrips = new List<double>(cycles);
        double maxPumpGap = 0;
        try
        {
            using var http = new HttpClient(new Stage3Workload.LocalOnlyHandler());
            var clock = Stopwatch.StartNew();
            using var services = AppServices.Create(paths, httpClient: http, deferWorkStart: true);
            timings["servicesMs"] = clock.Elapsed.TotalMilliseconds;
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
                services.Appearance.Profile.Global.Animations = false;
                clock.Restart();
                using var form = new MainForm(services, backgroundActivation: true);
                timings["constructorMs"] = clock.Elapsed.TotalMilliseconds;
                host.Show(form, 1440, 900);
                Pump(() => Control<TextBox>("DownloadUrlInput") is { Visible: true });
                timings["formReadyMs"] = clock.Elapsed.TotalMilliseconds;
                checkpoints["start"] = ResourceSample();
                clock.Restart();
                form.Navigate(AppPageId.History);
                Pump(() => Matches(records));
                timings["firstHistoryMs"] = clock.Elapsed.TotalMilliseconds;
                var search = Control<TextBox>("HistorySearch")!;
                clock.Restart();
                search.Text = "SYNTHETIC QA 00049";
                Pump(() => Matches(records > 49 ? 1 : 0));
                timings["searchMs"] = clock.Elapsed.TotalMilliseconds;
                search.Text = "";
                Pump(() => Matches(records));
                if (modern)
                {
                    clock.Restart();
                    Control<Button>("HistoryFilterErrors")!.PerformClick();
                    // The mixed benchmark fixture marks every 21st entry as partial.
                    Pump(() => Matches((records + 20) / 21));
                    timings["filterMs"] = clock.Elapsed.TotalMilliseconds;
                    Control<Button>("HistoryFilterAll")!.PerformClick();
                    Pump(() => Matches(records));
                }
                for (var i = 0; i < cycles; i++)
                {
                    clock.Restart();
                    form.Navigate(AppPageId.Downloads);
                    Pump(() => Control<TextBox>("DownloadUrlInput") is { Visible: true } && Control<TextBox>("HistorySearch") is { Visible: false });
                    form.Navigate(AppPageId.History);
                    Pump(() => Matches(records));
                    roundTrips.Add(clock.Elapsed.TotalMilliseconds);
                }
                host.ProcessPendingWork();
                checkpoints["afterNavigation"] = ResourceSample();

                T? Control<T>(string id) where T : Control =>
                    form.Controls.SelectMany(Descendants).OfType<T>().SingleOrDefault(x => x.AccessibleAutomationId == id);
                string? VisibleSummary() => Control<Label>("HistoryPageSummary") is { Visible: true } label
                    ? modern ? label.AccessibleName : label.Text : null;
                bool Matches(int count) => VisibleSummary() is { } text && HasCounts(text, count, records);
                void Pump(Func<bool> ready)
                {
                    var wait = Stopwatch.StartNew();
                    do
                    {
                        var before = Stopwatch.GetTimestamp();
                        host.Clock.Advance(TimeSpan.FromMilliseconds(5));
                        host.ProcessPendingWork();
                        host.Dispatcher.ThrowUnhandledExceptions();
                        maxPumpGap = Math.Max(maxPumpGap, Stopwatch.GetElapsedTime(before).TotalMilliseconds);
                        if (ready()) return;
                        Thread.Sleep(5);
                    } while (wait.Elapsed < TimeSpan.FromSeconds(15));
                    throw new InvalidOperationException($"Headless presentation assertion exceeded 15 s: {VisibleSummary()}");
                }
            }
            services.ShutdownAsync().GetAwaiter().GetResult();
        }
        finally { stop(); }
        Console.WriteLine(JsonSerializer.Serialize(new { revision = GetRevision(), pid = Environment.ProcessId, root, style, records, timings, checkpoints, roundTrips, maxPumpGap, result = "PASS" }));
    }

    private static bool HasCounts(string label, int expected, int records)
    {
        var numbers = System.Text.RegularExpressions.Regex.Matches(label, "[0-9]+");
        return numbers.Count == 4 && int.Parse(numbers[2].Value) == expected && int.Parse(numbers[3].Value) == records;
    }
    private static IEnumerable<Control> Descendants(Control control)
    {
        yield return control;
        foreach (var child in control.Controls)
            foreach (var nested in Descendants(child)) yield return nested;
    }
    private static AppPaths OpenSyntheticFixture(string root)
    {
        root = Path.GetFullPath(root);
        if (!root.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(root).StartsWith("mtd-automation-smoke-", StringComparison.Ordinal) || !Directory.Exists(root))
            throw new InvalidOperationException("An existing synthetic TEMP fixture is required.");
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Reparse points are not supported for synthetic profiles.");
        return AppPaths.Create(root);
    }
    private static object ResourceSample()
    {
        using var p = Process.GetCurrentProcess();
        var g = GC.GetGCMemoryInfo();
        return new { p.WorkingSet64, p.PrivateMemorySize64, p.HandleCount, Threads = p.Threads.Count, CpuMs = p.TotalProcessorTime.TotalMilliseconds,
            Managed = GC.GetTotalMemory(false), HeapAfterGc = g.HeapSizeBytes, Loh = g.GenerationInfo[3].SizeAfterBytes,
            Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2),
            GcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds, Allocated = GC.GetTotalAllocatedBytes() };
    }
}
