using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Tests;

public sealed class OrganizerBulkReviewTests
{
    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(10000)]
    public void ScopesCoverAllPagesAndExcludeEveryIneligibleRow(int entries)
    {
        var excluded = new[] { OrganizerMatchStatus.Missing, OrganizerMatchStatus.Ambiguous, OrganizerMatchStatus.Conflict,
            OrganizerMatchStatus.AlreadyOrganized, OrganizerMatchStatus.Attention, OrganizerMatchStatus.Invalid, OrganizerMatchStatus.Duplicate };
        var plan = new OrganizerPlan
        {
            Matches = Enumerable.Range(0, entries).Select(i => new OrganizerMatch
            {
                ListIndex = i % 2, Status = i % 10 == 0 ? excluded[(i / 10) % excluded.Length] : OrganizerMatchStatus.Found,
                ReasonKey = i % 10 == 0 ? "Organizer.Reason.Excluded" : "Organizer.Reason.Verified",
                DestinationDirectory = "destination-" + (i % 2),
                Files = [new OrganizerFile { Length = 23 }, new OrganizerFile { Length = 5 }]
            }).ToList()
        };
        var eligible = plan.Matches.Where(match => match.Status == OrganizerMatchStatus.Found).ToArray();
        var all = Assert.IsType<OrganizerBulkReview>(OrganizerBulkReview.Create(plan, null));
        Assert.Equal(eligible.Select(match => match.Id), all.Ids);
        Assert.Equal(eligible.Length * 2, all.FileCount);
        Assert.Equal(eligible.Length * 28, all.Bytes);
        Assert.Equal(2, all.Destinations.Length);
        Assert.Equal(entries / 10, all.Exclusions.Sum(group => group.Count));
        var oneList = OrganizerBulkReview.Eligible(plan, OrganizerBulkScope.List, listIndex: 1).Select(match => match.Id).ToHashSet();
        Assert.Equal(eligible.Count(match => match.ListIndex == 1), oneList.Count);
        Assert.Equal(eligible.Length - oneList.Count, OrganizerBulkReview.Create(plan, oneList)?.Unselected);
        Assert.Empty(OrganizerBulkReview.Eligible(plan, OrganizerBulkScope.Filter, OrganizerMatchStatus.Conflict));
        Assert.Equal(all.Ids, OrganizerBulkReview.Eligible(plan, OrganizerBulkScope.Filter, OrganizerMatchStatus.Found).Select(match => match.Id));
        plan.RevokeDestinations();
        Assert.Null(OrganizerBulkReview.Create(plan, null));
    }
}
