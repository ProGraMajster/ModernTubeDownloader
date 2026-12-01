using System.Threading.Channels;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class VodScheduleTests
{
    [Fact]
    public void DaylightSavingGapIsRejectedAndOverlapRequiresAnExplicitOffset()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
        var gap = new DateTime(2026, 3, 29, 2, 30, 0);
        Assert.Empty(VodSchedule.ValidOffsets(gap, berlin));
        Assert.Throws<ArgumentException>(() => VodSchedule.FromLocal(gap, berlin));
        var overlap = new DateTime(2026, 10, 25, 2, 30, 0);
        var offsets = VodSchedule.ValidOffsets(overlap, berlin);
        Assert.Equal(2, offsets.Count);
        Assert.Throws<ArgumentException>(() => VodSchedule.FromLocal(overlap, berlin));
        var first = VodSchedule.FromLocal(overlap, berlin, offsets[0]);
        var second = VodSchedule.FromLocal(overlap, berlin, offsets[1]);
        Assert.Equal(TimeSpan.FromHours(1), second.DueUtc - first.DueUtc);
        Assert.Equal(overlap, first.OriginalTime.DateTime);
        var otherZone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        Assert.NotEqual(first.OriginalTime.DateTime, TimeZoneInfo.ConvertTime(first.DueUtc, otherZone).DateTime);
        Assert.Equal(first.DueUtc, TimeZoneInfo.ConvertTime(first.DueUtc, otherZone).ToUniversalTime());
    }

    [Fact]
    public async Task ScheduleRoundTripRetainsUidAndPausedRestartAndRejectsAnEditedPreview()
    {
        using var fixture = new Fixture();
        await fixture.Queue.LoadAsync();
        var baseline = new DateTimeOffset(2026, 12, 1, 18, 30, 0, TimeSpan.Zero);
        var item = new DownloadQueueItem { VideoId = "scheduled", Priority = DownloadPriority.High };
        fixture.Queue.Add(item);
        fixture.Queue.SetPaused(true);
        await fixture.Settings.SaveAsync();
        var first = Schedule(baseline.AddHours(1));
        var second = Schedule(baseline.AddHours(2));
        var initial = Change(fixture.Queue, item.Id, first);
        var stale = Change(fixture.Queue, item.Id, second);
        Assert.Equal(QueueBatchResult.Committed, await fixture.Queue.CommitBatchAsync(initial));
        Assert.Equal(QueueBatchResult.Changed, await fixture.Queue.CommitBatchAsync(stale));
        await fixture.Queue.SaveAsync();
        var reopened = new DownloadQueueService(new QueuePersistenceService(fixture.Paths, fixture.Logger),
            fixture.Logger, fixture.Settings);
        await reopened.LoadAsync();
        Assert.Equal(item.Id, Assert.Single(reopened.Snapshot()).Id);
        Assert.Equal(first, reopened.Find(item.Id)?.ScheduledStart);
        Assert.Null(reopened.TryTakeNext(baseline.AddDays(1), out var nextWhilePaused));
        Assert.Null(nextWhilePaused);
        Assert.Equal(QueueBatchResult.Committed, await reopened.CommitBatchAsync(Change(reopened, item.Id, second)));
        reopened.SetPaused(false);
        Assert.Equal(item.Id, reopened.TryTakeNext(baseline.AddDays(1), out _)?.Id);
        Assert.Null(reopened.TryTakeNext(baseline.AddDays(1), out _));
        reopened.ReleaseAdmission(item.Id);
        reopened.Update(item.Id, row => row.Status = DownloadStatus.Queued);
        reopened.SetPaused(true);
        Assert.Equal(QueueBatchResult.Committed, await reopened.CommitBatchAsync(Change(reopened, item.Id, null)));
        Assert.True(reopened.IsPaused);
        Assert.Null(reopened.Find(item.Id)?.ScheduledStart);
        await fixture.Settings.SaveAsync();
    }

    [Fact]
    public async Task ProcessorWakesForDueJobsWithoutBlockingReadyJobsOrCreatingAnotherWorkerPool()
    {
        using var fixture = new Fixture();
        await fixture.Queue.LoadAsync();
        var clock = new ManualClock();
        var high = new DownloadQueueItem { VideoId = "future-high", Priority = DownloadPriority.High, ScheduledStart = Schedule(clock.UtcNow.AddSeconds(5)) };
        var low = new DownloadQueueItem { VideoId = "future-low", Priority = DownloadPriority.Low, ScheduledStart = Schedule(clock.UtcNow.AddSeconds(8)) };
        var ready = new DownloadQueueItem { VideoId = "ready" };
        fixture.Queue.AddRangeSkippingDuplicates([high, low, ready]);
        var executor = new Executor();
        using var scheduler = new QueueProcessor(fixture.Queue, executor, fixture.Settings, fixture.Logger, clock);
        scheduler.Start();
        try
        {
            Assert.Equal(ready.Id, await executor.Started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            await clock.WaitForTimerAsync();
            Assert.False(executor.Started.Reader.TryRead(out _));
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.Equal(high.Id, await executor.Started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            await clock.WaitForTimerAsync();
            clock.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal(low.Id, await executor.Started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(executor.Started.Reader.TryRead(out _));
        }
        finally { await scheduler.StopAsync(); await fixture.Queue.SaveAsync(); await fixture.Settings.SaveAsync(); }
    }

    private static VodSchedule Schedule(DateTimeOffset utc) => new(utc, "UTC", 0);
    private static QueueBatchPreview Change(DownloadQueueService queue, Guid id, VodSchedule? schedule) =>
        queue.PreviewBatch(QueueBatchAction.Schedule, DownloadPriority.Normal, new HashSet<Guid> { id }, scheduledStart: schedule);

    private sealed class Executor : IDownloadJobExecutor
    {
        public Channel<Guid> Started { get; } = Channel.CreateUnbounded<Guid>();
        public Task ExecuteAsync(DownloadQueueItem item, Action<Action<DownloadQueueItem>, bool> update, CancellationToken token)
        {
            Started.Writer.TryWrite(item.Id);
            return Task.CompletedTask;
        }
    }

    private sealed class ManualClock : IDownloadTiming
    {
        private readonly object sync = new();
        private long ticks;
        private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<TimeSpan> timers = Channel.CreateUnbounded<TimeSpan>();
        public DateTimeOffset UtcNow { get { lock (sync) return DateTimeOffset.UnixEpoch.AddTicks(ticks); } }
        public void Advance(TimeSpan amount)
        {
            lock (sync)
            {
                ticks += amount.Ticks;
                changed.TrySetResult();
                changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        public Task<TimeSpan> WaitForTimerAsync() => timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        public TimeSpan NextAdmissionDelay(int minimumSeconds, int maximumSeconds) => TimeSpan.Zero;
        public TimeSpan RetryDelay(int failedAttempt, DownloadFailureCategory category) => TimeSpan.Zero;
        public async Task DelayAsync(TimeSpan delay, CancellationToken token)
        {
            var until = UtcNow + delay;
            timers.Writer.TryWrite(delay);
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (UtcNow >= until) return;
                    wait = changed.Task;
                }
                await wait.WaitAsync(token);
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal AppPaths Paths { get; } = AppPaths.Create(Path.Combine(Path.GetTempPath(), "mtd-vod-schedule", Guid.NewGuid().ToString("N")));
        internal NullAppLogger Logger { get; } = new();
        internal SettingsService Settings { get; }
        internal DownloadQueueService Queue { get; }
        internal Fixture()
        {
            Paths.EnsureCreated();
            Settings = new(Paths, Logger);
            Queue = new(new QueuePersistenceService(Paths, Logger), Logger, Settings);
        }
        public void Dispose() => Directory.Delete(Paths.RootDirectory, true);
    }
}
