using ModernTubeDownloader.Batch;

namespace ModernTubeDownloader.Services;

internal sealed record HistoryDuplicateSummary(int Available, int Missing, int Offline, int Queued, int Unknown, bool Limited)
{
    internal bool RequiresReview => Limited || Available + Missing + Offline + Queued + Unknown != 0;
}
internal sealed record HistoryDuplicatePaths(string[] Paths, bool More);

internal static class HistoryDuplicateGuidance
{
    internal const int MaximumSources = 120;
    internal const int PathsPerSource = 3;

    internal static string? Identity(string source) =>
        YtDlpMetadataService.TryValidateSourceUrl(source, out var url, out _) ? BatchImportParser.Identity(url) : null;

    internal static HistoryDuplicateSummary Inspect(HistoryService history, DownloadQueueService queue,
        IReadOnlyList<string> sources, CancellationToken token)
    {
        var keys = sources.Take(MaximumSources).Select(Identity).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (keys.Count == 0) return new(0, 0, 0, 0, 0, false);
        var queued = queue.PendingDuplicateSources(keys, token);
        var index = history.ReadDuplicatePaths(token);
        var available = 0;
        var missing = 0;
        var offline = 0;
        var unknown = 0;
        foreach (var key in keys)
        {
            token.ThrowIfCancellationRequested();
            if (!index.TryGetValue(key, out var paths))
            {
                if (history.LoadFailed) unknown++;
                continue;
            }
            var statuses = paths.Paths.Select(HistoryLocationAudit.Check).ToArray();
            if (statuses.Contains(HistoryLocationStatus.Present)) available++;
            else if (statuses.Contains(HistoryLocationStatus.DriveUnavailable)) offline++;
            else if (!paths.More && statuses.All(item => item == HistoryLocationStatus.Missing)) missing++;
            else unknown++;
        }
        return new(available, missing, offline, queued.Count, unknown, sources.Count > MaximumSources);
    }
}
