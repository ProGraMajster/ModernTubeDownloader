using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

internal static class Stage3F4QueueFixture
{
    internal static async Task<int> RunAsync(string command, string directory, string value)
    {
        try
        {
            var profile = AppPaths.Create(directory);
            if (command == "generate" && value is "small" or "large" or "mixed")
            {
                if (Directory.Exists(directory)) throw new IOException("Fixture generation requires a new directory.");
                await GenerateAsync(profile, value);
                return 0;
            }
            if (!File.Exists(Path.Combine(directory, "synthetic-queue.json"))) return 2;
            if (command is "startup" or "writes" or "checkpoint" or "first-payload")
            {
                var samples = new ConcurrentQueue<QueueStoreTrace.Sample>();
                var writes = new ConcurrentQueue<(string Name, long Bytes)>();
                QueueStoreTrace.Observer = samples.Enqueue;
                StoreWriteTrace.Observer = (name, bytes) => writes.Enqueue((name, bytes));
                var before = GC.GetTotalAllocatedBytes(true);
                var clock = Stopwatch.StartNew();
                if (command == "startup")
                {
                    using var http = new HttpClient(new NoNetwork());
                    using var services = AppServices.Create(profile, http, deferWorkStart: true);
                    clock.Stop();
                    using var process = Process.GetCurrentProcess();
                    var startupPeak = process.PeakWorkingSet64;
                    var startupAllocated = GC.GetTotalAllocatedBytes(true) - before;
                    var access = Stopwatch.StartNew();
                    var accessAllocated = GC.GetTotalAllocatedBytes(true);
                    var metadata = await services.Queue.ReadRawMetadataAsync(services.Queue.Snapshot()[0]);
                    access.Stop();
                    process.Refresh();
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        command, value, pid = Environment.ProcessId, count = services.Queue.Count, history = services.History.Count,
                        elapsedMs = clock.Elapsed.TotalMilliseconds, allocated = startupAllocated, peakWorkingSet = startupPeak,
                        firstAccessMs = access.Elapsed.TotalMilliseconds, firstAccessAllocated = GC.GetTotalAllocatedBytes(true) - accessAllocated,
                        peakAfterAccess = process.PeakWorkingSet64, metadataChars = metadata.Length, samples = samples.ToArray(),
                        storeBytes = StoreSize(profile)
                    }));
                    await services.Tools.StopAsync();
                }
                else if (command == "writes") await WritesAsync(profile, value, samples, writes);
                else
                {
                    var queue = new QueuePersistenceService(profile, new NullAppLogger());
                    var items = await queue.LoadAsync();
                    if (command == "first-payload")
                    {
                        if (items[0].MetadataContent?.Current.Reference is null)
                            throw new InvalidDataException("This measurement requires an already migrated fixture.");
                        items[0].RawMetadataJson = await queue.ReadRawMetadataAsync(items[0]) + "\n";
                        samples.Clear();
                        clock.Restart();
                    }
                    await queue.SaveAsync(items);
                    clock.Stop();
                    Console.WriteLine(JsonSerializer.Serialize(new { command, value, elapsedMs = clock.Elapsed.TotalMilliseconds,
                        bytesWrittenAll = writes.Sum(write => write.Bytes), writes = writes.Select(write => new { write.Name, write.Bytes }),
                        storeBytes = StoreSize(profile), samples = samples.ToArray() }));
                }
                return 0;
            }
            return 2;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { QueueStoreTrace.Observer = null; StoreWriteTrace.Observer = null; }
    }

    private static long StoreSize(AppPaths profile)
    {
        var metadata = Path.Combine(profile.RootDirectory, "QueueMetadata");
        return new FileInfo(profile.QueueFile).Length +
            (File.Exists(profile.QueueFile + ".legacy") ? new FileInfo(profile.QueueFile + ".legacy").Length : 0) +
            (Directory.Exists(metadata) ? new DirectoryInfo(metadata).EnumerateFiles().Sum(file => file.Length) : 0);
    }

    private static async Task GenerateAsync(AppPaths profile, string size)
    {
        profile.EnsureCreated();
        var logger = new NullAppLogger();
        var large = size != "small";
        var items = Enumerable.Range(0, large ? 350 : 8).Select(index => Item(index, size == "large" || size == "mixed" && index % 3 == 0)).ToArray();
        if (size == "mixed") for (var index = 2; index < items.Length; index += 3) items[index].RawMetadataJson = "";
        await AtomicJsonFile.WriteAsync(profile.QueueFile, items);
        var parts = items.Select(item => JsonEncodedText.Encode(item.RawMetadataJson).EncodedUtf8Bytes.Length).Order().ToArray();
        var history = Enumerable.Range(0, large ? 3723 : 12).Select(index => new DownloadHistoryEntry(Guid.NewGuid(),
            $"Synthetic history {index:D4} {new string('a', 172)}", $"https://example.invalid/history/{index}",
            $"history-{index}", $"Synthetic channel {index % 9}", "Best", $"D:/Synthetic/media-{index}.mp4",
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(index), "Completed")).ToArray();
        await AtomicJsonFile.WriteAsync(profile.HistoryFile, history);
        var stats = new
        {
            items = items.Length, queueBytes = new FileInfo(profile.QueueFile).Length,
            history = history.Length, historyBytes = new FileInfo(profile.HistoryFile).Length,
            metadataEncodedBytes = parts.Sum(length => (long)length), min = parts[0], median = parts[parts.Length / 2], max = parts[^1]
        };
        var manifest = JsonSerializer.Serialize(stats);
        await File.WriteAllTextAsync(Path.Combine(profile.RootDirectory, "synthetic-queue.json"), manifest);
        Console.WriteLine(manifest);
    }

    private static DownloadQueueItem Item(int index, bool large)
    {
        var videoId = $"synthetic-{index}";
        var formats = Enumerable.Range(0, 2 + index % 17)
            .Select(format => new { format_id = format.ToString(), width = 128 + format * 32,
                height = 72 + format * 18, vcodec = format % 3 == 0 ? "av01" : "h264", url = $"https://example.invalid/{videoId}/{format}" });
        var random = new Random(index);
        var descriptionLength = large ? 415_000 + index % 7 * 108_000 : 48 + index * 7;
        var description = string.Create(descriptionLength, random, (buffer, seed) =>
        {
            const string sample = "abcdefghijklmnopqrstuvwxyz ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789 ";
            for (var position = 0; position < buffer.Length; position++) buffer[position] = sample[seed.Next(sample.Length)];
        });
        var item = new DownloadQueueItem
        {
            VideoId = videoId, Title = $"Synthetic video {index}", SourceUrl = $"https://example.invalid/{videoId}",
            Status = DownloadStatus.Completed, FinalFile = $"D:/Synthetic/{videoId}.mp4",
            RawMetadataJson = JsonSerializer.Serialize(new { id = videoId, description, formats })
        };
        if (index == 0)
        {
            item.MediaIntent = new(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a) { KeepVideo = true };
            item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, new("", Guid.Empty));
            item.AdditionalData = new() { ["futureQueueField"] = JsonSerializer.SerializeToElement(new { retained = 1 }) };
        }
        return item;
    }

    private static async Task WritesAsync(AppPaths profile, string value, ConcurrentQueue<QueueStoreTrace.Sample> samples,
        ConcurrentQueue<(string Name, long Bytes)> writes)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var logger = new NullAppLogger();
        var settings = new SettingsService(profile, logger);
        await settings.LoadAsync(limit.Token);
        settings.Current.MaxSimultaneousDownloads = 1;
        settings.Current.RetryFailedDownloads = false;
        settings.Current.EnableInterDownloadDelay = false;
        var queue = new DownloadQueueService(new QueuePersistenceService(profile, logger), logger, settings);
        var history = new HistoryService(profile, logger);
        await queue.LoadAsync(limit.Token);
        await history.LoadAsync(limit.Token);
        samples.Clear();
        var jobs = Enumerable.Range(1001, 7).Select(index => Item(index, false)).ToArray();
        foreach (var job in jobs) { job.Status = DownloadStatus.Queued; job.FinalFile = null; }
        var executor = new FixtureExecutor(queue, history, jobs[0].Id);
        using var processor = new QueueProcessor(queue, executor, settings, logger);
        var clock = Stopwatch.StartNew();
        var admission = queue.AddRangeSkippingDuplicates(jobs);
        await WaitForWriteAsync(queue, limit.Token);
        processor.Start();
        var second = await executor.Second.Task.WaitAsync(limit.Token);
        var saved = await new QueuePersistenceService(profile, logger).LoadAsync(limit.Token);
        if (admission.Added != 7 || queue.Count != saved.Count || second != jobs[1].Id ||
            saved.Single(item => item.Id == jobs[0].Id).Status != DownloadStatus.Completed ||
            saved.Single(item => item.Id == second).AttemptCount != 1)
            throw new InvalidDataException("Fixture did not reach the durable second start.");
        var observed = samples.Where(sample => sample.Revision is not null).ToArray();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            command = "writes", value, elapsedMs = clock.Elapsed.TotalMilliseconds, count = saved.Count,
            history = history.Count, bytesWritten = observed.Sum(sample => sample.Bytes),
            bytesWrittenAll = writes.Sum(write => write.Bytes), writes = writes.Select(write => new { write.Name, write.Bytes }),
            storeBytes = StoreSize(profile), peakWorkingSet = process.PeakWorkingSet64, samples = observed
        }));
        await processor.StopAsync();
    }

    private static async Task WaitForWriteAsync(DownloadQueueService queue, CancellationToken token)
    {
        while (queue.HasUnsavedChanges) await Task.Delay(10, token);
    }

    private sealed class FixtureExecutor(DownloadQueueService queue, HistoryService history, Guid first) : IDownloadJobExecutor
    {
        internal TaskCompletionSource<Guid> Second { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ExecuteAsync(DownloadQueueItem item, Action<Action<DownloadQueueItem>, bool> update, CancellationToken token)
        {
            if (item.Id != first)
            {
                Second.TrySetResult(item.Id);
                await Task.Delay(Timeout.Infinite, token);
                return;
            }
            foreach (var phase in new[] { DownloadStatus.DownloadingVideo, DownloadStatus.DownloadingAudio, DownloadStatus.Finalizing })
            {
                update(current => current.Status = phase, true);
                await WaitForWriteAsync(queue, token);
            }
            await history.AddAsync(new(item.Id, item.Title, item.SourceUrl, item.VideoId, "Synthetic", "Best",
                "D:/Synthetic/fixture.mp4", DateTimeOffset.UtcNow, "Completed"), token);
            update(current => { current.Status = DownloadStatus.Completed; current.FinalFile = "D:/Synthetic/fixture.mp4"; }, true);
            await WaitForWriteAsync(queue, token);
        }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("The fixture is offline."));
    }
}
