using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Models;

internal sealed record ApprovedPlaylistInput(PlaylistMetadata Playlist, YtDlpOutputIntent? Output,
    IReadOnlyList<DownloadQueueItem> Jobs, bool StoppedByFilter);

internal sealed class ApprovedPlaylistInputs(ApprovedPlaylistInput first, YtDlpSelectionIntent policy)
{
    internal ApprovedPlaylistInput First { get; } = first;
    internal bool PerInput { get; } = policy.BreakPerInput ?? throw new ArgumentException("Selection.Invalid");

    internal string? SecondStopReason => PerInput ? null :
        First.StoppedByFilter ? "Selection.GroupFilterStop" :
        First.Jobs.Count == policy.MaxAccepted ? "Selection.GroupLimitStop" : null;

    internal YtDlpSelectionIntent SecondPolicy => !PerInput && policy.MaxAccepted is { } maximum && First.Jobs.Count < maximum
        ? policy with { MaxAccepted = maximum - First.Jobs.Count } : policy;

    internal IReadOnlyList<DownloadQueueItem> Bind(ApprovedPlaylistInput second)
    {
        if (SecondStopReason is not null && second.Jobs.Count != 0 ||
            SecondPolicy.MaxAccepted is { } limit && second.Jobs.Count > limit)
            throw new ArgumentException("Selection.Invalid");
        var id = Guid.NewGuid();
        var sequence = 0;
        BindInput(First, 0);
        BindInput(second, 1);
        return [.. First.Jobs, .. second.Jobs];

        void BindInput(ApprovedPlaylistInput input, int index)
        {
            var inputPosition = 0;
            foreach (var job in input.Jobs)
            {
                job.SelectionScopeId = id;
                job.SelectionInputIndex = index;
                job.SelectionSequence = ++sequence;
                job.SelectionNumber = PerInput ? ++inputPosition : sequence;
                job.SelectionBreakPerInput = PerInput;
            }
        }
    }
}
