namespace ModernTubeDownloader.Models;

public readonly record struct DownloadAttempt(Guid JobId, Guid AttemptId)
{
    public static DownloadAttempt Start(Guid jobId) => new(jobId, Guid.NewGuid());
}

public enum DownloadJobState
{
    Queued = 0, Running = 1, Publishing = 2, Completed = 3, Failed = 4, Cancelled = 5, Interrupted = 6
}

public enum DownloadFailure { Download, Timeout, Cancelled, Interrupted, Storage, Output, Incompatible }

public static class DownloadJobTransitions
{
    public static bool Allows(DownloadJobState from, DownloadJobState to) => (from, to) switch
    {
        (DownloadJobState.Queued, DownloadJobState.Running or DownloadJobState.Cancelled) => true,
        (DownloadJobState.Running, DownloadJobState.Publishing or DownloadJobState.Failed or
            DownloadJobState.Cancelled or DownloadJobState.Interrupted) => true,
        (DownloadJobState.Publishing, DownloadJobState.Completed or DownloadJobState.Interrupted) => true,
        (DownloadJobState.Failed or DownloadJobState.Cancelled or DownloadJobState.Interrupted,
            DownloadJobState.Queued) => true,
        _ => false
    };

    public static bool IsActive(DownloadJobState state) => state is DownloadJobState.Running or DownloadJobState.Publishing;

    public static bool CanRetry(DownloadJobState state) => Allows(state, DownloadJobState.Queued);

    public static bool Owns(DownloadAttempt supplied, Guid jobId, Guid? activeAttempt, DownloadJobState state) =>
        supplied.JobId == jobId && supplied.AttemptId == activeAttempt && IsActive(state);
}

public sealed record DownloadTransfer(long Bytes, long? Total, double? BytesPerSecond, double? SecondsRemaining)
{
    public int? Percent => Total is > 0 ? (int)Math.Clamp(Bytes * 100d / Total.Value, 0, 100) : null;
}
