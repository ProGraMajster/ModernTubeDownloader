namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpWorkflowIntent(YtDlpSelectionIntent? Selection = null)
{
    public static YtDlpWorkflowIntent? Freeze(YtDlpWorkflowIntent? intent)
    {
        if (intent is null) return null;
        var normalized = intent with { Selection = YtDlpSelectionPolicy.Freeze(intent.Selection) };
        return normalized == new YtDlpWorkflowIntent() ? null : normalized;
    }
}
