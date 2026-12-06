using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Updates;

internal static class InstallerLogBudget
{
    internal const int MaximumBytes = 64 * 1024;
    internal const int TerminalReserve = 24 * 1024;

    internal static bool CanAppend(long stored, int next, DiagnosticOutcome outcome)
    {
        var limit = outcome == DiagnosticOutcome.Progress ? MaximumBytes - TerminalReserve : MaximumBytes;
        return stored >= 0 && next > 0 && stored <= limit - next;
    }
}
