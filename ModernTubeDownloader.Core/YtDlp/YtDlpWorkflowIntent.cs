namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpWorkflowIntent(YtDlpSelectionIntent? Selection = null, DownloadArchiveIntent? Archive = null,
    YtDlpTransferIntent? Transfer = null)
{
    public static YtDlpWorkflowIntent? Freeze(YtDlpWorkflowIntent? intent)
    {
        if (intent is null) return null;
        var normalized = intent with { Selection = YtDlpSelectionPolicy.Freeze(intent.Selection),
            Archive = YtDlpArchivePolicy.Freeze(intent.Archive), Transfer = YtDlpTransferPolicy.Freeze(intent.Transfer) };
        return normalized == new YtDlpWorkflowIntent() ? null : normalized;
    }
}
