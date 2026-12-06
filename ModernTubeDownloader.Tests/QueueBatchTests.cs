using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class QueueBatchTests
{
    [Fact]
    public async Task ContinuousHighTrafficLeavesBoundedTurnsForBothOtherPriorities()
    {
        var high = Enumerable.Range(0, 40).Select(i => Job($"high-{i}", DownloadPriority.High)).ToArray();
        var normal = Enumerable.Range(0, 10).Select(i => Job($"normal-{i}")).ToArray();
        var low = Enumerable.Range(0, 5).Select(i => Job($"low-{i}", DownloadPriority.Low)).ToArray();
        var queue = new DownloadQueueService(new FixtureStore(low.Concat(normal).Concat(high).ToArray()), new NullAppLogger());
        await queue.LoadAsync();
        for (var turn = 0; turn < 5; turn++)
        {
            var admitted = Enumerable.Range(0, 7).Select(_ => queue.TryTakeNext()!).ToArray();
            Assert.Equal(high.Skip(turn * 4).Take(4).Concat(normal.Skip(turn * 2).Take(2)).Append(low[turn])
                .Select(job => job.Id), admitted.Select(job => job.Id));
            Assert.All(admitted, job => Assert.Equal(DownloadStatus.Waiting, job.Status));
        }
    }

    [Fact]
    public async Task ConfirmationRevalidatesExactSelectionAndKeepsActiveJobsUntouched()
    {
        var first = Job("first");
        var other = Job("other");
        var queue = new DownloadQueueService(new FixtureStore([first, other]), new NullAppLogger());
        await queue.LoadAsync();
        var selected = new HashSet<Guid> { first.Id, other.Id, Guid.NewGuid() };
        var preview = queue.PreviewBatch(QueueBatchAction.Priority, DownloadPriority.High, selected);
        Assert.Equal(2, preview.Eligible);
        Assert.Contains(preview.Entries, entry => entry.Skip == QueueBatchSkip.Missing);

        Assert.Equal(first.Id, queue.TryTakeNext()!.Id);
        Assert.Equal(QueueBatchResult.Changed, await queue.CommitBatchAsync(preview));
        Assert.All(queue.Snapshot(), job => Assert.Equal(DownloadPriority.Normal, job.Priority));

        var eligible = queue.PreviewBatch(QueueBatchAction.Priority, DownloadPriority.High, selected);
        Assert.Equal(1, eligible.Eligible);
        Assert.Contains(eligible.Entries, entry => entry.Id == first.Id && entry.Skip == QueueBatchSkip.Active);
        Assert.Equal(QueueBatchResult.Committed, await queue.CommitBatchAsync(eligible));
        Assert.Equal(DownloadPriority.Normal, queue.Find(first.Id)!.Priority);
        Assert.Equal(DownloadPriority.High, queue.Find(other.Id)!.Priority);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchChangesBecomeVisibleAfterDurableWrite(bool fail)
    {
        var job = Job("single");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new FixtureStore([job])
        {
            BeforeSave = async () =>
            {
                entered.SetResult();
                await release.Task;
                if (fail) throw new IOException("Synthetic write failure");
            }
        };
        var queue = new DownloadQueueService(store, new NullAppLogger());
        await queue.LoadAsync();
        var preview = queue.PreviewBatch(QueueBatchAction.Priority, DownloadPriority.High, new HashSet<Guid> { job.Id });
        var update = queue.CommitBatchAsync(preview);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(update.IsCompleted);
        Assert.Null(queue.TryTakeNext());
        Assert.Equal(DownloadPriority.Normal, queue.Find(job.Id)!.Priority);
        release.SetResult();
        if (fail)
        {
            await Assert.ThrowsAsync<IOException>(() => update);
            Assert.Equal(DownloadPriority.Normal, queue.Find(job.Id)!.Priority);
            Assert.True(queue.Storage.State.PersistenceDegraded);
        }
        else
        {
            Assert.Equal(QueueBatchResult.Committed, await update);
            Assert.Equal(DownloadPriority.High, queue.Find(job.Id)!.Priority);
            Assert.Equal(DownloadPriority.High, Assert.Single(store.Items).Priority);
            Assert.False(queue.IsPaused);
        }
    }

    [Fact]
    public async Task LegacyNormalAndShowablePageStayStableAfterRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-queue-batch", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        paths.EnsureCreated();
        try
        {
            var rows = Enumerable.Range(0, 2700).Select(i => new
            {
                id = Guid.NewGuid(), videoId = $"synthetic-{i}", title = $"Synthetic {i}", status = i % 4 == 0 ? DownloadStatus.Failed : DownloadStatus.Queued
            }).ToArray();
            await File.WriteAllTextAsync(paths.QueueFile, System.Text.Json.JsonSerializer.Serialize(rows));
            var logger = new NullAppLogger();
            var queue = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger);
            await queue.LoadAsync();
            var page = queue.ReadPage(30, 30, row => row.Status == DownloadStatus.Queued, default);
            Assert.Equal(30, page.Items.Count);
            Assert.All(page.Items, row => Assert.Equal(DownloadPriority.Normal, row.Item.Priority));
            var ids = page.Items.Select(row => row.Item.Id).ToHashSet();
            var preview = queue.PreviewBatch(QueueBatchAction.Priority, DownloadPriority.Low, ids);
            Assert.Equal(QueueBatchResult.Committed, await queue.CommitBatchAsync(preview));
            var reopened = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger);
            await reopened.LoadAsync();
            Assert.Equal(rows.Select(row => row.id), reopened.Snapshot().Select(row => row.Id));
            Assert.Equal(ids.Order(), reopened.SelectIds(row => row.Priority == DownloadPriority.Low).Order());
        }
        finally { Directory.Delete(root, true); }
    }

    private static DownloadQueueItem Job(string name, DownloadPriority priority = DownloadPriority.Normal) =>
        new() { Title = name, VideoId = name, Priority = priority };

    [Fact]
    public async Task ApplyPresetSkipsClaimedAndRecoveryJobsAndRetainsExplicitFolder()
    {
        var active = Job("active");
        var recovery = Job("recovery");
        recovery.AttemptCount = 1;
        var eligible = Job("eligible");
        eligible.OutputDirectory = Path.Combine(Path.GetTempPath(), "explicit");
        var store = new FixtureStore([active, recovery, eligible]);
        var queue = new DownloadQueueService(store, new NullAppLogger());
        await queue.LoadAsync();
        Assert.Equal(active.Id, queue.TryTakeNext()!.Id);
        var preset = new EffectiveDownloadPreset("Preset", QualityPreset.Find("360"), PreferredVideoContainer.Mkv,
            new(), new(), Path.Combine(Path.GetTempPath(), "default"), new(true, true, false, false));
        var preview = queue.PreviewBatch(QueueBatchAction.ApplyPreset, DownloadPriority.Normal,
            new HashSet<Guid> { active.Id, recovery.Id, eligible.Id }, preset);
        Assert.Equal(1, preview.Eligible);
        Assert.Contains(preview.Entries, entry => entry.Id == active.Id && entry.Skip == QueueBatchSkip.Active);
        Assert.Contains(preview.Entries, entry => entry.Id == recovery.Id && entry.Skip == QueueBatchSkip.State);
        Assert.Equal(QueueBatchResult.Committed, await queue.CommitBatchAsync(preview));
        Assert.Null(queue.Find(active.Id)!.OutputOptions);
        Assert.Null(queue.Find(recovery.Id)!.OutputOptions);
        var saved = store.Items.Single(item => item.Id == eligible.Id);
        Assert.Equal(eligible.OutputDirectory, saved.OutputDirectory);
        Assert.Equal(preset.Output, saved.OutputOptions);
        Assert.Equal("360", saved.QualityPresetId);
    }

    private sealed class FixtureStore(IReadOnlyList<DownloadQueueItem> initial) : IQueuePersistence
    {
        internal IReadOnlyList<DownloadQueueItem> Items { get; private set; } = initial;
        internal Func<Task>? BeforeSave { get; init; }
        public Task<IReadOnlyList<DownloadQueueItem>> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Items);
        public async Task SaveAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken cancellationToken = default)
        {
            if (BeforeSave is { } before) await before();
            Items = items;
        }
    }
}
