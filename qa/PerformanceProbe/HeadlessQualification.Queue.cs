using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Shell;
using ModernTubeDownloader.Theming;
using Path = System.IO.Path;

internal static partial class HeadlessQualification
{
    internal static void MeasureActiveQueue(string root)
    {
        const int pending = 10_000, active = 3;
        var paths = OpenSyntheticFixture(root);
        var settings = new SettingsService(paths, new NullAppLogger());
        settings.LoadAsync().GetAwaiter().GetResult();
        var config = settings.Current;
        config.QueuePaused = true;
        config.EnableInterDownloadDelay = false;
        config.MaxSimultaneousDownloads = active;
        config.RetryFailedDownloads = false;
        config.EnableWebRemote = true;
        config.WebRemoteBindAddress = "127.0.0.1";
        config.WebRemoteRequireAuthentication = true;
        var localPort = new TcpListener(IPAddress.Loopback, 0);
        localPort.Start();
        config.WebRemotePort = ((IPEndPoint)localPort.LocalEndpoint).Port;
        localPort.Stop();
        settings.SaveAsync().GetAwaiter().GetResult();

        var jobs = Enumerable.Range(0, pending + active).Select(i => new DownloadQueueItem
        {
            SourceUrl = $"https://example.test/review-transfer?id=stage3b{i}",
            VideoId = $"stage3b{i}", Title = $"SYNTHETIC transfer {i}", EstimatedSizeBytes = 6291456,
            SelectedFormats = new FormatSelection("18", null, "mp4", null, false, false)
        }).ToArray();
        var store = new QueuePersistenceService(paths, new NullAppLogger());
        store.SaveAsync(jobs).GetAwaiter().GetResult();
        var selected = jobs.Take(active).Select(x => x.Id).ToHashSet();
        using var outgoing = new HttpClient(new Stage3Workload.LocalOnlyHandler());
        using var services = AppServices.Create(paths, httpClient: outgoing, deferWorkStart: true);
        services.Tools.Initialization.GetAwaiter().GetResult();
        using var peer = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{config.WebRemotePort}/"),
            Timeout = TimeSpan.FromSeconds(15)
        };

        var observed = new ConcurrentDictionary<(Guid Id, double Percent, double? Eta), byte>();
        services.Queue.Changed += (_, change) =>
        {
            if (change.ItemId is { } id && selected.Contains(id) && services.Queue.Find(id) is { } job && job.ProgressPercent is > 0 and < 100)
                observed.TryAdd((id, job.ProgressPercent, job.Eta?.TotalSeconds), 0);
        };
        var timings = new Dictionary<string, double>();
        var samples = new List<object>();
        var start = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        try
        {
            using var host = ModernFormsTestHost.Create();
            services.Appearance.Initialize();
            services.Appearance.Profile.InterfaceMode = AppInterfaceMode.ModernDashboard;
            services.Appearance.Profile.Global.Animations = false;
            using var form = new MainForm(services, backgroundActivation: true);
            host.Show(form, 1440, 900);
            var admitting = services.StartWorkAsync();
            Wait(() => admitting.IsCompleted && services.WebRemote.IsRunning);
            admitting.GetAwaiter().GetResult();
            var unauthenticated = peer.GetAsync("api/status");
            Wait(() => unauthenticated.IsCompleted);
            using (var response = unauthenticated.GetAwaiter().GetResult())
                if (response.StatusCode != HttpStatusCode.Unauthorized) throw new InvalidDataException("Loopback requires ordinary authentication.");
            peer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);

            var activeClock = Stopwatch.StartNew();
            services.Queue.SetPaused(false);
            Wait(() => services.Processor.ActiveItemIds.Count == active);
            form.Navigate(AppPageId.History);
            Wait(() => Visible("HistoryPageSummary"));
            timings["openHistoryDuringTransfersMs"] = activeClock.Elapsed.TotalMilliseconds;
            var remoteRequest = peer.GetStringAsync("api/queue");
            var markers = Array.Empty<string>();
            Wait(() =>
            {
                if (!Directory.Exists(services.Settings.Current.TemporaryDirectory)) return false;
                markers = Directory.GetFiles(services.Settings.Current.TemporaryDirectory, ".review-transfer-ready", SearchOption.AllDirectories);
                return markers.Length == active;
            });
            timings["heldMs"] = activeClock.Elapsed.TotalMilliseconds;
            if (!services.Processor.ActiveItemIds.ToHashSet().SetEquals(selected) || services.Queue.Snapshot().Count(job => job.Status == DownloadStatus.Queued) != pending)
                throw new InvalidDataException("The active/waiting split is not intact.");
            var helperSamples = markers.Select(marker =>
            {
                using var helper = Process.GetProcessById(int.Parse(File.ReadAllText(marker)));
                var path = helper.MainModule?.FileName;
                if (!string.Equals(path, config.CustomYtDlpPath, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unexpected helper executable.");
                return new { helper.Id, CpuMs = helper.TotalProcessorTime.TotalMilliseconds, helper.PrivateMemorySize64, helper.WorkingSet64 };
            }).ToArray();
            Wait(() => remoteRequest.IsCompleted);
            using (var response = JsonDocument.Parse(remoteRequest.GetAwaiter().GetResult()))
                if (response.RootElement.GetArrayLength() != jobs.Length) throw new InvalidDataException("Incomplete Web Remote queue.");
            using (var response = JsonDocument.Parse(peer.GetStringAsync("api/queue").GetAwaiter().GetResult()))
            {
                var activeRows = response.RootElement.EnumerateArray().Where(x => selected.Contains(x.GetProperty("id").GetGuid())).ToArray();
                if (activeRows.Length != active || activeRows.Any(x => x.GetProperty("progress").GetDouble() <= 0 || x.GetProperty("etaSeconds").ValueKind == JsonValueKind.Null))
                    throw new InvalidDataException("Remote progress or ETA was not visible during the held transfers.");
            }
            for (var pass = 0; pass < 10; pass++)
            {
                var interval = Stopwatch.StartNew();
                form.Navigate(AppPageId.Downloads); Wait(() => Visible("DownloadUrlInput"));
                form.Navigate(AppPageId.History); Wait(() => Visible("HistoryPageSummary"));
                samples.Add(new { kind = "roundtrip", elapsedMs = interval.Elapsed.TotalMilliseconds, resources = ResourceSample() });
            }
            services.Queue.SetPaused(true);
            foreach (var marker in markers) File.WriteAllText(Path.Combine(Path.GetDirectoryName(marker)!, ".review-transfer-release"), "local");
            Wait(() => selected.All(id => services.Queue.Find(id)?.Status == DownloadStatus.Completed));
            timings["settledMs"] = activeClock.Elapsed.TotalMilliseconds;
            var checkpoints = services.Queue.SaveAsync();
            Wait(() => checkpoints.IsCompleted);
            checkpoints.GetAwaiter().GetResult();
            var persisted = store.LoadAsync().GetAwaiter().GetResult();
            if (persisted.Count != jobs.Length || !persisted.Select(x => x.Id).ToHashSet().SetEquals(jobs.Select(x => x.Id)) ||
                persisted.Count(x => x.Status == DownloadStatus.Completed && selected.Contains(x.Id) && File.Exists(x.FinalFile)) != active ||
                persisted.Count(x => x.Status == DownloadStatus.Queued) != pending ||
                services.History.Snapshot().Count(x => selected.Contains(x.QueueItemId)) != active ||
                selected.Any(id => observed.Keys.Count(x => x.Id == id && x.Eta.HasValue) < 5))
                throw new InvalidDataException("Transfer progress, history, or durable canonical queue was not preserved.");
            process.Refresh();
            Console.WriteLine(JsonSerializer.Serialize(new { revision = GetRevision(), root, pending, active, result = "PASS",
                timing = timings, progressUpdates = observed.Count, helpers = helperSamples, samples, totalMs = start.Elapsed.TotalMilliseconds,
                resources = ResourceSample() }));

            bool Visible(string id) => form.Controls.SelectMany(Descendants).Any(c => c.AccessibleAutomationId == id && c.Visible);
            void Wait(Func<bool> ready)
            {
                var wait = Stopwatch.StartNew();
                do
                {
                    host.Clock.Advance(TimeSpan.FromMilliseconds(10));
                    host.ProcessPendingWork();
                    host.Dispatcher.ThrowUnhandledExceptions();
                    if (ready()) return;
                    Thread.Sleep(10);
                } while (wait.Elapsed < TimeSpan.FromSeconds(45));
                throw new TimeoutException("Active queue did not meet its state assertion within 45 seconds.");
            }
        }
        finally { services.ShutdownAsync().GetAwaiter().GetResult(); }
    }
}
