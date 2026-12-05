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

internal static partial class HeadlessQualification
{
    internal static void MeasureHistorySearch(string root, int records, string style, string cadence, int repetitions)
    {
        if (records < 50 || repetitions is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(records), "Use at least 50 fixture records and one to ten repetitions.");
        var modern = style switch { "Classic" => false, "Modern" => true, _ => throw new ArgumentException(nameof(style)) };
        var legacy = cadence switch { "Legacy" => true, "Elapsed" => false, _ => throw new ArgumentException(nameof(cadence)) };
        var paths = OpenSyntheticFixture(root);
        Environment.SetEnvironmentVariable("MTD_PERFORMANCE_DIAGNOSTICS", "1");
        var start = Diagnostics.GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action<AppPaths>>();
        var stop = Diagnostics.GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Action>();
        var observations = new List<object>();
        object? replacing = null;
        start(paths);
        try
        {
            using var http = new HttpClient(new Stage3Workload.LocalOnlyHandler());
            using var services = AppServices.Create(paths, httpClient: http, deferWorkStart: true);
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
                services.Appearance.Profile.Global.Animations = false;
                using var form = new MainForm(services, backgroundActivation: true);
                var window = host.Show(form, 1440, 900);
                var lastTick = Stopwatch.GetTimestamp();
                var pumpCalls = 0;
                var pumpTime = 0d;
                var pumpWorst = 0d;
                var waitTime = 0d;
                var predicateTime = 0d;
                WaitFor(() => Find<TextBox>(form, "DownloadUrlInput") is { Visible: true });
                form.Navigate(AppPageId.History);
                var search = Find<TextBox>(form, "HistorySearch")!;
                var summary = Find<Label>(form, "HistoryPageSummary")!;
                var list = Find<FlowLayoutPanel>(form, "HistoryList")!;
                var owner = search.Parent?.Parent ?? throw new InvalidOperationException("History search has no view.");
                var requestField = owner.GetType().GetField("filtering", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new InvalidOperationException("History view has no active query token.");
                WaitFor(() => CountIs(records));
                if (!host.Input.Focus(search)) throw new InvalidOperationException("TestHost could not focus the History field.");

                for (var index = 0; index < repetitions; index++)
                {
                    if (index != 0)
                    {
                        search.Text = "";
                        WaitFor(() => CountIs(records));
                    }

                    // Row 49 matches the historical fixture query. Row 37 has a valid fixture thumbnail.
                    var queryIndex = index == repetitions - 1 && repetitions > 1 ? 37 : 49;
                    var prefix = $"SYNTHETIC QA {queryIndex:D5}";
                    pumpCalls = 0;
                    pumpTime = pumpWorst = waitTime = predicateTime = 0;
                    var inputUtc = DateTime.UtcNow;
                    var inputClock = host.Clock.CurrentTime;
                    lastTick = Stopwatch.GetTimestamp();
                    var elapsed = Stopwatch.StartNew();
                    if (legacy) search.Text = prefix;
                    else host.Input.TextInput(prefix, Keys.None);
                    if (search.Text != prefix) throw new InvalidOperationException("History did not receive the test query.");
                    var inputMs = elapsed.Elapsed.TotalMilliseconds;

                    WaitFor(() => CountIs(1) && MatchingCard(prefix) is not null);
                    var visibleMs = elapsed.Elapsed.TotalMilliseconds;
                    var readyUtc = DateTime.UtcNow;
                    var hostTime = (host.Clock.CurrentTime - inputClock).TotalMilliseconds;
                    var poll = new { pumpCalls, pumpTime, pumpWorst, waitTime, predicateTime };
                    var render = Stopwatch.StartNew();
                    using var frame = window.CaptureRenderedSnapshot(2_000_000);
                    render.Stop();
                    if (frame.PixelWidth < 1440 || frame.PixelHeight < 900)
                        throw new InvalidOperationException("Unexpected TestHost witness frame size.");

                    double? thumbnailObservedMs = null;
                    if (queryIndex == 37)
                    {
                        WaitFor(() => MatchingCard(prefix)?.Controls.OfType<PictureBox>()
                            .Any(box => box.Visible && box.GetType().Name == "DownloadsPictureBox" && box.Image is not null) == true);
                        thumbnailObservedMs = elapsed.Elapsed.TotalMilliseconds;
                    }
                    observations.Add(new { queryIndex, inputUtc, readyUtc, inputMs, visibleMs, hostTime,
                        renderCaptureMs = render.Elapsed.TotalMilliseconds, frame.PixelWidth, frame.PixelHeight, thumbnailObservedMs, poll });
                }

                if (!legacy)
                {
                    search.Text = "";
                    WaitFor(() => CountIs(records));
                    var prior = requestField.GetValue(owner) as CancellationTokenSource;
                    host.Input.TextInput("SYNTHETIC QA 00048", Keys.None);
                    WaitFor(() => requestField.GetValue(owner) is CancellationTokenSource next && !ReferenceEquals(next, prior));
                    var obsolete = ((CancellationTokenSource)requestField.GetValue(owner)!).Token;
                    var obsoleteUtc = DateTime.UtcNow;
                    var posting = Stopwatch.GetTimestamp();
                    var dispatchedMs = 0d;
                    var typingMs = new List<double>();
                    var editCompleted = false;
                    var obsoleteAlreadyVisible = false;
                    host.Dispatcher.Post(() =>
                    {
                        dispatchedMs = Stopwatch.GetElapsedTime(posting).TotalMilliseconds;
                        obsoleteAlreadyVisible = MatchingCard("SYNTHETIC QA 00048") is not null;
                        search.SelectAll();
                        foreach (var piece in new[] { "SYNTHETIC QA 000", "4", "9" })
                        {
                            var keyStart = Stopwatch.GetTimestamp();
                            host.Input.TextInput(piece, Keys.None);
                            typingMs.Add(Stopwatch.GetElapsedTime(keyStart).TotalMilliseconds);
                        }
                        editCompleted = true;
                    });
                    var staleVisible = false;
                    WaitFor(() =>
                    {
                        staleVisible |= editCompleted && !obsoleteAlreadyVisible && MatchingCard("SYNTHETIC QA 00048") is not null;
                        return editCompleted && MatchingCard("SYNTHETIC QA 00049") is not null && CountIs(1);
                    });
                    if (!obsolete.IsCancellationRequested || staleVisible || search.Text != "SYNTHETIC QA 00049")
                        throw new InvalidOperationException($"Unexpected replacement: cancelled={obsolete.IsCancellationRequested}, " +
                            $"obsoleteAlreadyVisible={obsoleteAlreadyVisible}, staleVisible={staleVisible}, correctInput={search.Text == "SYNTHETIC QA 00049"}.");
                    replacing = new { obsoleteUtc, obsoleteCancelled = obsolete.IsCancellationRequested, dispatchedMs,
                        typingMs, obsoleteAlreadyVisible, staleVisible, finalTextVerified = true };
                }

                Control? MatchingCard(string prefix) =>
                    list.Controls.FirstOrDefault(control => control.Visible && control.AccessibleName?.StartsWith(prefix, StringComparison.Ordinal) == true);

                bool CountIs(int expected)
                {
                    var current = legacy ? Find<Label>(form, "HistoryPageSummary") : summary;
                    return current is { Visible: true } && (modern ? current.AccessibleName : current.Text) is { } label
                        && HasCounts(label, expected, records);
                }

                void WaitFor(Func<bool> ready)
                {
                    var deadline = Stopwatch.StartNew();
                    do
                    {
                        var before = Stopwatch.GetTimestamp();
                        var tick = Stopwatch.GetElapsedTime(lastTick, before);
                        lastTick = before;
                        host.Clock.Advance(legacy ? TimeSpan.FromMilliseconds(5) : tick);
                        host.ProcessPendingWork();
                        host.Dispatcher.ThrowUnhandledExceptions();
                        var pump = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
                        pumpCalls++;
                        pumpTime += pump;
                        pumpWorst = Math.Max(pumpWorst, pump);
                        var check = Stopwatch.GetTimestamp();
                        var done = ready();
                        predicateTime += Stopwatch.GetElapsedTime(check).TotalMilliseconds;
                        if (done) return;
                        var wait = Stopwatch.GetTimestamp();
                        Thread.Sleep(legacy ? 5 : 1);
                        waitTime += Stopwatch.GetElapsedTime(wait).TotalMilliseconds;
                    } while (deadline.Elapsed < TimeSpan.FromSeconds(15));
                    throw new InvalidOperationException($"History probe timed out for {style}, {cadence}.");
                }
            }
            services.ShutdownAsync().GetAwaiter().GetResult();
        }
        finally { stop(); }

        Console.WriteLine(JsonSerializer.Serialize(new { revision = GetRevision(), pid = Environment.ProcessId, records, style, cadence,
            observations, replacing, result = "PASS" }));
    }

    private static T? Find<T>(Form root, string id) where T : Control => root.Controls.SelectMany(Descendants).OfType<T>()
        .SingleOrDefault(control => control.AccessibleAutomationId == id);
}
