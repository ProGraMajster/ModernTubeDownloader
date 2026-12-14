namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpWorkflowIntent(YtDlpSelectionIntent? Selection = null, DownloadArchiveIntent? Archive = null,
    YtDlpTransferIntent? Transfer = null, YtDlpNetworkIntent? Network = null, YtDlpStreamIntent? Streams = null,
    YtDlpScopedMediaIntent? ScopedMedia = null)
{
    public static YtDlpWorkflowIntent? Freeze(YtDlpWorkflowIntent? intent)
    {
        if (intent is null) return null;
        var normalized = intent with { Selection = YtDlpSelectionPolicy.Freeze(intent.Selection),
            Archive = YtDlpArchivePolicy.Freeze(intent.Archive), Transfer = YtDlpTransferPolicy.Freeze(intent.Transfer),
            Network = YtDlpNetworkPolicy.Freeze(intent.Network), Streams = YtDlpStreamIntent.Freeze(intent.Streams),
            ScopedMedia = YtDlpScopedMediaIntent.Freeze(intent.ScopedMedia) };
        return normalized == new YtDlpWorkflowIntent() ? null : normalized;
    }
}
