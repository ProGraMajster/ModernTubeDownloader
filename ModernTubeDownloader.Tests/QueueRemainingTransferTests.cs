using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class QueueRemainingTransferTests
{
    [Theory]
    [InlineData(-1L, 10)]
    [InlineData(0L, 10)]
    [InlineData(900L, 1)]
    [InlineData(1000L, 0)]
    [InlineData(1100L, 0)]
    [InlineData(long.MaxValue, 0)]
    public void DownloadsAndBatchUseBoundedRemainingBytes(long downloaded, int seconds)
    {
        var job = new DownloadQueueItem { EstimatedSizeBytes = 1000, SelectedFormats = new("v", null, "mp4", null, false, false) };
        var queue = Queue(job);
        queue.Update(job.Id, item =>
        {
            item.Status = DownloadStatus.DownloadingVideo;
            item.TotalBytes = 1000;
            item.DownloadedBytes = downloaded;
            item.ProgressPercent = 90;
            item.SpeedBytesPerSecond = 100;
        });
        var session = new BatchImportSession();
        session.Entries.Add(new() { Id = job.Id, QueueItemId = job.Id, Status = BatchEntryStatus.Downloading });
        var downloads = queue.ReadProgressSummary();
        var batch = QueueProgressSummary.Build(queue.ProgressSnapshot(new HashSet<Guid> { job.Id }), queue.IsPaused);
        Assert.Equal(TimeSpan.FromSeconds(seconds), downloads.TransferRemaining);
        Assert.Equal(downloads, batch);
        Assert.Equal(downloads.TransferRemaining, BatchImportService.TransferRemaining(session, batch));
        Assert.Equal(1000, downloads.KnownBytes);
        Assert.Equal(0d, downloads.Percent);
        queue.SetPaused(true);
        Assert.Null(queue.ReadProgressSummary().TransferRemaining);
        Assert.Null(QueueProgressSummary.Build(queue.ProgressSnapshot(), queue.IsPaused).TransferRemaining);
    }

    [Fact]
    public void ResumedAudioUsesEachCumulativeSampleOnceAndNeverInventsSpeedOrSize()
    {
        var row = new QueueProgressItem(Guid.NewGuid(), DownloadStatus.DownloadingAudio, 5, null, 1000, 900, 100);
        static TimeSpan? Estimate(QueueProgressItem item) => QueueProgressSummary.Build([item], false).TransferRemaining;
        Assert.Equal(TimeSpan.FromSeconds(1), Estimate(row));
        Assert.Equal(TimeSpan.FromSeconds(1), Estimate(row));
        Assert.Equal(TimeSpan.FromMilliseconds(500), Estimate(row with { StreamDownloadedBytes = 950 }));
        Assert.Equal(TimeSpan.FromSeconds(9), Estimate(row with { StreamDownloadedBytes = 100 }));
        Assert.Null(Estimate(row with { StreamTotalBytes = null }));
        foreach (var speed in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity })
            Assert.Null(Estimate(row with { BytesPerSecond = speed }));
        Assert.Equal(TimeSpan.FromSeconds(10), Estimate(row with { EstimatedBytes = 1000, StreamTotalBytes = null }));
        Assert.Equal(TimeSpan.FromSeconds(10), Estimate(row with { EstimatedBytes = 1000, StreamTotalBytes = 800 }));
        Assert.Equal(TimeSpan.FromSeconds(10), Estimate(row with { StreamDownloadedBytes = null }));
        Assert.Equal(TimeSpan.Zero, Estimate(row with { Status = DownloadStatus.Completed }));
    }

    [Fact]
    public void SplitStreamsNeverSubtractAStreamCounterFromTheJobAndSnapshotsRemainDetached()
    {
        var job = new DownloadQueueItem { EstimatedSizeBytes = 1000, SelectedFormats = new("v", "a", "mp4", "m4a", false, true) };
        var queue = Queue(job);
        queue.Update(job.Id, item =>
        {
            item.Status = DownloadStatus.DownloadingVideo;
            item.TotalBytes = 800;
            item.DownloadedBytes = 700;
            item.SpeedBytesPerSecond = 100;
        });
        Assert.Equal(TimeSpan.FromSeconds(10), queue.ReadProgressSummary().TransferRemaining);
        queue.Update(job.Id, item =>
        {
            item.Status = DownloadStatus.DownloadingAudio;
            item.TotalBytes = 1000;
            item.DownloadedBytes = 900;
        });
        var snapshot = queue.ProgressSnapshot();
        Assert.Equal(TimeSpan.FromSeconds(10), queue.ReadProgressSummary().TransferRemaining);
        queue.Update(job.Id, item => item.SelectedFormats = new(null, null, "", null, false, false));
        Assert.Equal(TimeSpan.FromSeconds(10), queue.ReadProgressSummary().TransferRemaining);
        queue.Update(job.Id, item => item.SelectedFormats = new(null, "a", "", "m4a", true, false));
        Assert.Equal(TimeSpan.FromSeconds(1), queue.ReadProgressSummary().TransferRemaining);
        Assert.Equal(TimeSpan.FromSeconds(10), QueueProgressSummary.Build(snapshot, false).TransferRemaining);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StreamSizeCannotStandInForAnUnknownJobSize(bool nativePlaylist)
    {
        var job = nativePlaylist
            ? new DownloadQueueItem { MediaIntent = new(YtDlpFormatMode.Native, "bv*+ba/b") }
            : new DownloadQueueItem { SelectedFormats = new("v", "a", "mp4", "m4a", false, true) };
        var queue = Queue(job);
        QueueProgressSummary SelectedBatch() =>
            QueueProgressSummary.Build(queue.ProgressSnapshot(new HashSet<Guid> { job.Id }), queue.IsPaused);
        queue.Update(job.Id, item =>
        {
            item.Status = DownloadStatus.DownloadingVideo;
            item.TotalBytes = 1000;
            item.DownloadedBytes = 900;
            item.SpeedBytesPerSecond = 100;
        });
        var unknown = queue.ReadProgressSummary();
        Assert.Equal(unknown, SelectedBatch());
        Assert.Equal(1, unknown.UnknownSizes);
        Assert.Equal(0, unknown.KnownBytes);
        Assert.Null(unknown.TransferRemaining);

        queue.Update(job.Id, item => item.EstimatedSizeBytes = 1000);
        var known = queue.ReadProgressSummary();
        Assert.Equal(known, SelectedBatch());
        Assert.Equal(0, known.UnknownSizes);
        Assert.Equal(1000, known.KnownBytes);
        Assert.Equal(TimeSpan.FromSeconds(10), known.TransferRemaining);
    }

    [Fact]
    public void QueueAndSelectedBatchScopesCountOnlyTheirOwnWorkAndRates()
    {
        var first = new DownloadQueueItem { EstimatedSizeBytes = 1000 };
        var second = new DownloadQueueItem { EstimatedSizeBytes = 2000 };
        var waiting = new DownloadQueueItem { EstimatedSizeBytes = 400, TotalBytes = 400, DownloadedBytes = 399 };
        var complete = new DownloadQueueItem { EstimatedSizeBytes = 3000, Status = DownloadStatus.Completed };
        var queue = Queue(first, second, waiting, complete);
        void Report(Guid id, long downloaded, double speed) => queue.Update(id, item =>
        {
            item.Status = DownloadStatus.DownloadingVideo;
            item.TotalBytes = item.EstimatedSizeBytes;
            item.DownloadedBytes = downloaded;
            item.SpeedBytesPerSecond = speed;
        });
        Report(first.Id, 900, 100);
        Report(second.Id, 1600, 200);
        var all = queue.ReadProgressSummary();
        Assert.Equal(TimeSpan.FromSeconds(3), all.TransferRemaining); // (100 + 400 + 400) / 300
        Assert.Equal(6400, all.KnownBytes);
        Assert.Equal(25d, all.Percent);
        Assert.Equal(all, QueueProgressSummary.Build(queue.ProgressSnapshot(), false));
        var selected = queue.ProgressSnapshot(new HashSet<Guid> { first.Id, waiting.Id });
        Assert.Equal(TimeSpan.FromSeconds(5), QueueProgressSummary.Build(selected, false).TransferRemaining);
        queue.Update(waiting.Id, item => { item.TotalBytes = null; item.EstimatedSizeBytes = null; });
        Assert.Null(queue.ReadProgressSummary().TransferRemaining);
    }

    private static DownloadQueueService Queue(params DownloadQueueItem[] jobs)
    {
        var queue = new DownloadQueueService(new UnusedPersistence(), new NullAppLogger());
        queue.ApplyLoadedQueue(jobs);
        return queue;
    }

    private sealed class UnusedPersistence : IQueuePersistence
    {
        public Task<IReadOnlyList<DownloadQueueItem>> LoadAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();
        public Task SaveAsync(IReadOnlyList<DownloadQueueItem> items, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();
    }
}
