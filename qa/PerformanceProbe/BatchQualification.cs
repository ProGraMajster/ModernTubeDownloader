using System.Diagnostics;
using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

internal static class BatchQualification
{
    internal static async Task MeasureAsync(string root, int rows, int workers)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!string.Equals(Path.GetDirectoryName(root), Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(root).StartsWith("mtd-automation-smoke-", StringComparison.Ordinal) ||
            Directory.Exists(root))
            throw new InvalidOperationException("The Batch probe requires a new synthetic profile directly under TEMP.");
        if (rows is < 1 or > 10000 || workers is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(rows));

        var paths = AppPaths.Create(root);
        paths.EnsureCreated();
        var logger = new NullAppLogger();
        var settings = new SettingsService(paths, logger);
        settings.Current.QueuePaused = true;
        var queue = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger, settings);
        var store = new BatchSessionStore(Path.Combine(root, "Batch"));
        var calls = 0;
        using var service = new BatchImportService(store, (url, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(new SourceCheckResult(url, new VideoMetadata
            {
                Id = new Uri(url).AbsolutePath.Trim('/'),
                WebpageUrl = url,
                Title = "Synthetic media",
                DurationSeconds = 120,
                Formats = [new() { Id = "18", Extension = "mp4", Height = 360, VideoCodec = "h264", AudioCodec = "aac" }]
            }, null, null));
        }, queue, settings, logger);

        var input = Path.Combine(root, "list.txt");
        await File.WriteAllLinesAsync(input, Enumerable.Range(1, rows).Select(row => $"https://fixture.invalid/{row}"));
        using var process = Process.GetCurrentProcess();
        var privateBefore = process.PrivateMemorySize64;
        var clock = Stopwatch.StartNew();
        var session = await service.ImportAsync(input, workers: workers);
        var importMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        await service.StartAsync(session);
        var analysisAndPersistenceMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var reopened = await store.LoadAsync(session.Id);
        var reopenMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var page = service.Page(reopened, BatchFilter.Ready, "", (rows - 1) / 20);
        var pageMs = clock.Elapsed.TotalMilliseconds;
        if (reopened.ImportedCount != rows || page.Total != rows || page.Entries.Count != 1 + (rows - 1) % 20 ||
            calls != rows || queue.Snapshot().Count != 0)
            throw new InvalidDataException("Batch did not persist every analyzed row or unexpectedly created queue jobs.");
        process.Refresh();
        var outputBytes = Directory.EnumerateFiles(Path.Combine(root, "Batch"), "*", SearchOption.AllDirectories)
            .Sum(file => new FileInfo(file).Length);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            rows, workers, calls, importMs, analysisAndPersistenceMs, reopenMs, pageMs, privateBefore,
            privateAfter = process.PrivateMemorySize64, workingSetPeak = process.PeakWorkingSet64,
            managedAfter = GC.GetTotalMemory(forceFullCollection: false), outputBytes
        }));
        await service.StopAsync();
    }
}
