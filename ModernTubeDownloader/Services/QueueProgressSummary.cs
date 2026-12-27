using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

/// <summary>Copied under the queue lock; never exposes mutable queue records to the Batch UI.</summary>
public sealed record QueueProgressItem(Guid Id, DownloadStatus Status, double Percent, long? EstimatedBytes,
    long? StreamTotalBytes, long? StreamDownloadedBytes, double? BytesPerSecond)
{
    internal bool SeparateStreams { get; init; }

    internal static QueueProgressItem From(DownloadQueueItem item) =>
        new(item.Id, item.Status, item.ProgressPercent, item.EstimatedSizeBytes, item.TotalBytes,
            item.DownloadedBytes, item.SpeedBytesPerSecond) { SeparateStreams = MayHaveSeparateStreams(item) };

    // Native format selection can leave both IDs unresolved. A progress counter may then
    // reset at an audio/video boundary, even when its total happens to equal the job estimate.
    internal static bool MayHaveSeparateStreams(DownloadQueueItem item) =>
        item.SelectedFormats is { RequiresMerge: true } or { VideoFormatId: null, AudioFormatId: null }
            or { VideoFormatId: not null, AudioFormatId: not null } ||
        item is { SelectedFormats: null, MediaIntent.Mode: YtDlpFormatMode.Native } ||
        item.MediaIntent?.Workflow?.Streams?.Multiple == true;
}

public sealed record QueueProgressSummary(int Total, int Completed, int Failed, int Settled,
    double Percent, long KnownBytes, int UnknownSizes, TimeSpan? TransferRemaining)
{
    public static QueueProgressSummary Build(IEnumerable<QueueProgressItem> source, bool paused)
    {
        var accumulator = new Accumulator();
        foreach (var row in source)
            accumulator.Add(row.Status, row.EstimatedBytes, row.StreamTotalBytes, row.StreamDownloadedBytes,
                row.BytesPerSecond, row.SeparateStreams);
        return accumulator.Complete(paused);
    }

    internal struct Accumulator
    {
        private int total, completed, failed, settled, unknown;
        private double speed;
        private decimal bytes, remaining;
        private bool remainingUnknown;

        internal void Add(DownloadStatus status, long? estimated, long? streamTotal, long? streamDownloaded,
            double? bytesPerSecond, bool separateStreams)
        {
            total++;
            if (status == DownloadStatus.Completed) completed++;
            if (status is DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial) failed++;
            var done = status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial;
            if (done) settled++;
            // A stream total is a fallback only for jobs with a single transfer.
            var size = estimated is > 0 ? estimated : separateStreams ? null : streamTotal;
            if (size is > 0) bytes += size.Value; else unknown++;
            if (done) return;

            var downloading = status is DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio;
            if (size is > 0)
            {
                // This is a cumulative counter, including any resumed prefix. Never subtract
                // a previous sample, a percentage, or a single stream from a multi-stream job.
                var transferred = downloading && !separateStreams && streamTotal == size && streamDownloaded is > 0
                    ? Math.Min(streamDownloaded.Value, size.Value) : 0;
                remaining += size.Value - transferred;
            }
            else remainingUnknown = true;
            if (downloading && bytesPerSecond is > 0 and < 1e15 && double.IsFinite(bytesPerSecond.Value))
                speed += bytesPerSecond.Value;
        }

        internal readonly QueueProgressSummary Complete(bool paused)
        {
            // Percent counts settled jobs and the conservative ETA excludes stream switches.
            var seconds = speed > 0 ? (double)remaining / speed : double.NaN;
            TimeSpan? eta = total == 0 ? null : settled == total ? TimeSpan.Zero : !paused && !remainingUnknown &&
                double.IsFinite(seconds) && seconds is >= 0 and < 31_536_000 ? TimeSpan.FromSeconds(seconds) : null;
            return new(total, completed, failed, settled, total == 0 ? 0 : 100d * settled / total,
                (long)Math.Min(bytes, long.MaxValue), unknown, eta);
        }
    }
}
