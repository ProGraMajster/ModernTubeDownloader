namespace ModernTubeDownloader.Organizer;

internal enum OrganizerBulkScope { Verified, Filter, List }

internal sealed record OrganizerBulkReview(Guid[] Ids, int FileCount, long Bytes, string[] Destinations,
    IReadOnlyList<(string Reason, int Count)> Exclusions, int Unselected)
{
    internal static IEnumerable<OrganizerMatch> Eligible(OrganizerPlan plan, OrganizerBulkScope scope,
        OrganizerMatchStatus? status = null, int listIndex = -1)
        => plan.DestinationsCurrent ? plan.Matches.Where(match => CanMove(match) && (scope switch
        {
            OrganizerBulkScope.Filter => status is null || match.Status == status,
            OrganizerBulkScope.List => match.ListIndex == listIndex,
            _ => true
        })) : [];

    internal static bool CanMove(OrganizerMatch match)
        => match.Status == OrganizerMatchStatus.Found && match.Files.Count > 0;

    internal static OrganizerBulkReview? Create(OrganizerPlan plan, IReadOnlySet<Guid>? selected)
    {
        if (!plan.DestinationsCurrent) return null;
        var eligible = plan.Matches.Where(CanMove).ToArray();
        var entries = eligible.Where(match => selected is null || selected.Contains(match.Id)).ToArray();
        if (entries.Length == 0) return null;
        var files = entries.SelectMany(match => match.Files);
        var exclusions = plan.Matches.Where(match => !CanMove(match)).GroupBy(match => match.ReasonKey)
            .Select(group => (Reason: group.Key, Count: group.Count())).OrderByDescending(group => group.Count).ToArray();
        return new(entries.Select(match => match.Id).ToArray(), entries.Sum(match => match.Files.Count),
            files.Sum(file => file.Length), entries.Select(match => match.DestinationDirectory).Distinct(OrganizerPathSafety.Comparer).ToArray(),
            exclusions, eligible.Length - entries.Length);
    }
}
