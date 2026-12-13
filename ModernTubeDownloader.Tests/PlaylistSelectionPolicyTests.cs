using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class PlaylistSelectionPolicyTests
{
    [Fact]
    public void ApprovedOrderUsesIndicesRangesReverseAndStableQueueIds()
    {
        var entries = Entries(9);
        var list = new PlaylistSelection(new("list", "Music", null, "https://example.test/playlist", null, entries));
        var filter = new YtDlpSelectionIntent(Items: "-1,2:6:2,7:4:-1", MaxAccepted: 5);
        var approved = list.Preview(filter);
        Assert.Equal(new[] { 8, 1, 3, 5, 6 }, approved.Accepted);
        var queued = list.CreateQueueItems(QualityPreset.All[0], scope: filter);
        Assert.Equal(new[] { "9", "2", "4", "6", "7" }, queued.Select(item => item.VideoId));
        Assert.All(queued, item => Assert.Equal("list", item.PlaylistId));
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Evaluate(entries, filter, partial: true));
    }

    [Fact]
    public void UnknownMetadataAndBreakBehaviorAreExplicit()
    {
        var entries = Entries(5);
        entries[1] = entries[1] with { Bytes = null, EstimatedBytes = 99 };
        entries[3] = entries[3] with { DurationSeconds = 12 };
        var scope = new YtDlpSelectionIntent(MinBytes: 100, DateAfter: "today-7days", Match: "title~song & channel=band | title=alternate",
            BreakMatch: "duration>=60", ReferenceDate: new DateOnly(2026, 12, 13));
        var plan = YtDlpSelectionPolicy.Evaluate(entries, scope, partial: false);
        Assert.Equal(new[] { 0, 2 }, plan.Accepted);
        Assert.Equal(SelectionDisposition.Unknown, plan.Outcomes[1]);
        Assert.Equal(SelectionDisposition.Break, plan.Outcomes[3]);
        Assert.Equal(SelectionDisposition.Break, plan.Outcomes[4]);
        Assert.Equal(SelectionDisposition.Accepted, YtDlpSelectionPolicy.Evaluate(entries,
            new(Match: "filesize?>=100"), partial: false).Outcomes[1]);
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Freeze(new(DateAfter: "today-7days")));
    }

    [Fact]
    public void LargePreviewRemainsBoundedAndPartialModeHasNoEndRelativeRange()
    {
        var entries = Entries(50_000);
        var result = YtDlpSelectionPolicy.Evaluate(entries, new(Lazy: true, MaxAccepted: 30), partial: false);
        Assert.True(result.Partial);
        Assert.Equal(30, result.Accepted.Count);
        Assert.Equal(SelectionDisposition.OutsideScope, result.Outcomes[200]);
        Assert.Throws<ArgumentException>(() => YtDlpSelectionPolicy.Evaluate(entries, new(Items: "-1", Lazy: true), partial: false));
    }

    [Fact]
    public async Task ScopedFailFastSerializesOnlyItsOwnPlaylist()
    {
        var root = Directory.CreateTempSubdirectory("mtd-scope-").FullName;
        try
        {
            var logger = new NullAppLogger();
            var queue = new DownloadQueueService(new QueuePersistenceService(AppPaths.Create(root), logger), logger);
            var scope = Guid.NewGuid();
            var first = new DownloadQueueItem { SelectionScopeId = scope, SelectionErrorLimit = 1 };
            var following = new DownloadQueueItem { SelectionScopeId = scope, SelectionErrorLimit = 1 };
            var unrelated = new DownloadQueueItem();
            queue.Add(first); queue.Add(following); queue.Add(unrelated);
            Assert.Equal(first.Id, queue.TryTakeNext()!.Id);
            Assert.Equal(unrelated.Id, queue.TryTakeNext()!.Id);
            queue.Update(first.Id, item => item.Status = DownloadStatus.Failed);
            Assert.Equal(DownloadStatus.Cancelled, queue.Find(following.Id)!.Status);
            Assert.Equal(DownloadStatus.Waiting, queue.Find(unrelated.Id)!.Status);
            await queue.SaveAsync();
        }
        finally { Directory.Delete(root, true); }
    }

    private static PlaylistEntry[] Entries(int count) => Enumerable.Range(1, count).Select(i =>
        new PlaylistEntry(i.ToString(), $"Song {i}", $"https://example.test/{i}", i, 90, "band", null, "public", null)
        { Bytes = 100, UploadDate = "20261210" }).ToArray();
}
