using System.Collections.Concurrent;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("repeat")]
    [InlineData("parallel")]
    [InlineData("mutation")]
    [InlineData("deleted")]
    [InlineData("disk-edit")]
    [InlineData("failed-retry")]
    [InlineData("restart")]
    [InlineData("versioned")]
    public async Task QueueWritesRequireActualByteEqualityAndRespectBarriers(string mode)
    {
        var p = AppPaths.Create(Path.Combine(root, "checkpoint"));
        p.EnsureCreated();
        var log = new NullAppLogger();
        var store = new QueuePersistenceService(p, log);
        var item = new DownloadQueueItem { VideoId = "original", Title = "original", SourceUrl = "https://example.test/one" };
        if (mode == "versioned") item.RawMetadataJson = new string('a', 2 * 1024 * 1024);
        await store.SaveAsync([item]);
        DownloadQueueService Create() => new(new QueuePersistenceService(p, log), log);
        var queue = Create();
        await queue.LoadAsync();
        var writes = new ConcurrentQueue<long>();
        var callbacks = new ConcurrentQueue<QueueStoreTrace.Sample>();
        QueueStoreTrace.Observer = callbacks.Enqueue;
        StoreWriteTrace.Observer = (file, bytes) =>
        {
            if (file is "queue.json.tmp" or ".queue-tmp") writes.Enqueue(bytes);
        };
        try
        {
            await queue.SaveAsync();
            Assert.Single(writes);
            var expected = await File.ReadAllBytesAsync(p.QueueFile);
            writes.Clear();
            switch (mode)
            {
                case "repeat":
                    await queue.SaveAsync();
                    await queue.SaveAsync();
                    Assert.Empty(writes);
                    Assert.Equal(3, callbacks.Count);
                    Assert.Equal(2, callbacks.Count(s => s.Bytes == 0));
                    break;
                case "parallel":
                    await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => queue.SaveAsync()));
                    Assert.Empty(writes);
                    break;
                case "mutation":
                    var live = queue.Snapshot().Single();
                    live.Title = "modified";
                    live.TemporaryFiles.Add("fixture");
                    Assert.False(queue.HasUnsavedChanges);
                    await queue.SaveAsync();
                    Assert.Single(writes);
                    var saved = Assert.Single(await new QueuePersistenceService(p, log).LoadAsync());
                    Assert.Equal("modified", saved.Title);
                    Assert.Equal("fixture", Assert.Single(saved.TemporaryFiles));
                    return;
                case "deleted":
                    File.Move(p.QueueFile, p.QueueFile + ".retained");
                    await queue.SaveAsync();
                    Assert.Single(writes);
                    break;
                case "disk-edit":
                    var stamp = File.GetLastWriteTimeUtc(p.QueueFile);
                    var changed = expected.ToArray();
                    var where = changed.AsSpan().IndexOf("original"u8);
                    Assert.True(where > 0);
                    changed[where] = (byte)'X';
                    await File.WriteAllBytesAsync(p.QueueFile, changed);
                    File.SetLastWriteTimeUtc(p.QueueFile, stamp);
                    await queue.SaveAsync();
                    Assert.Single(writes);
                    break;
                case "failed-retry":
                    var row = queue.Snapshot().Single();
                    row.Title = "modified";
                    StoreWriteTrace.Observer = (_, _) => throw new IOException("Controlled failure before replacement");
                    await Assert.ThrowsAsync<IOException>(() => queue.SaveAsync());
                    Assert.Equal(expected, await File.ReadAllBytesAsync(p.QueueFile));
                    StoreWriteTrace.Observer = (_, bytes) => writes.Enqueue(bytes);
                    row.Title = "original";
                    await queue.SaveAsync();
                    Assert.Single(writes);
                    break;
                case "restart":
                    var other = Create();
                    await other.LoadAsync();
                    await other.SaveAsync();
                    Assert.Single(writes);
                    break;
                case "versioned":
                    await queue.SaveAsync();
                    Assert.Single(writes);
                    Assert.Equal(new string('a', 2 * 1024 * 1024), await queue.ReadRawMetadataAsync(queue.Snapshot().Single()));
                    break;
            }
            Assert.Equal(expected, await File.ReadAllBytesAsync(p.QueueFile));
        }
        finally { QueueStoreTrace.Observer = null; StoreWriteTrace.Observer = null; }
    }

    [Fact]
    public async Task QueueWritesPreserveAddBeforeParallelExplicitSaves()
    {
        var p = AppPaths.Create(Path.Combine(root, "save-flow"));
        p.EnsureCreated();
        var log = new NullAppLogger();
        var queue = new DownloadQueueService(new QueuePersistenceService(p, log), log);
        await queue.LoadAsync();
        var writes = new ConcurrentQueue<long>();
        StoreWriteTrace.Observer = (_, bytes) => writes.Enqueue(bytes);
        try
        {
            queue.Add(new() { Title = "first", SourceUrl = "https://example.test/a" });
            await Task.WhenAll(queue.SaveAsync(), queue.SaveAsync());
            Assert.Single(writes);
            Assert.Equal("first", Assert.Single(await new QueuePersistenceService(p, log).LoadAsync()).Title);
        }
        finally { StoreWriteTrace.Observer = null; }
    }
}
