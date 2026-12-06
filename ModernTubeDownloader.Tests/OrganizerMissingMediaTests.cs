using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class OrganizerMissingMediaTests
{
    [Fact]
    public async Task ReviewsOnlyAbsentVariantsAndPreparesDurableOrderedPausedBatchSessions()
    {
        await using var fixture = new OrganizerTests.Fixture();
        await fixture.SeedAsync();
        var source = OrganizerTests.Fixture.Url();
        var queueId = Guid.NewGuid();
        fixture.Queue.Add(new()
        {
            Id = queueId, SourceUrl = OrganizerTests.Fixture.Url(3), VideoId = "3", QualityPresetId = "best",
            Status = DownloadStatus.Queued, RequestedRange = MediaTimeRange.Full
        });
        var differentContainer = new BatchImportEntry { Url = source, Container = PreferredVideoContainer.Mkv, HasExplicitContainer = true };
        var range = new MediaTimeRange(MediaRangeMode.Custom, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));
        var missing = new BatchImportEntry { Url = OrganizerTests.Fixture.Url(2), Range = range };
        var preset = new DownloadPreset(Guid.NewGuid(), "Archive", 1, new(Quality: "720", StoreMetadata: true));
        var effective = DownloadPresetLibrary.Resolve(fixture.Settings.Current, preset, MediaTimeRange.Full,
            explicitDirectory: fixture.Destination);
        var lists = new OrganizerSourceList[]
        {
            new("First.txt", fixture.Destination, Entries:
                [new() { Url = source, Container = PreferredVideoContainer.Mp4, HasExplicitContainer = true }, differentContainer,
                 missing, new() { Url = OrganizerTests.Fixture.Url(3), Quality = "best", HasExplicitQuality = true }])
                { PreparedPreset = effective },
            new("Second.txt", Path.Combine(fixture.Root, "second"), Entries: [new() { Url = OrganizerTests.Fixture.Url(4) }])
        };
        var service = fixture.Service();
        var plan = await service.BuildPlanAsync(lists, fixture.Source, recursive: true);
        var review = await service.ReviewMissingAsync(plan, Guid.NewGuid(), default);
        Assert.True(review.Complete);
        Assert.Equal(3, review.Count);
        Assert.Equal(2, review.AlreadyPresent);
        Assert.Equal(new[] { differentContainer.Id, missing.Id }, review.Lists[0].Entries.Select(entry => entry.Source.Id));
        Assert.All(review.Lists[0].Entries, entry => Assert.Equal("720", entry.Quality));
        Assert.Equal(PreferredVideoContainer.Mkv, review.Lists[0].Entries[0].Container);

        var store = new BatchSessionStore(Path.Combine(fixture.Paths.RootDirectory, "batch"));
        using var batch = new BatchImportService(store, (_, _) => throw new InvalidOperationException("Handoff must not analyze sources."),
            fixture.Queue, fixture.Settings, new NullAppLogger());
        var approved = await service.RecheckMissingAsync(plan, review, default);
        var prepared = await batch.PrepareOrganizerMissingAsync(approved, default);
        var repeated = await batch.PrepareOrganizerMissingAsync(approved, default);
        Assert.Equal(prepared.Select(session => session.Id), repeated.Select(session => session.Id));
        Assert.Equal(lists.Select(list => list.DestinationDirectory), prepared.Select(session => session.OutputDirectory));
        var reopened = await store.LoadAsync(prepared[0].Id);
        Assert.True(reopened.Paused);
        Assert.Equal("Archive", reopened.PreparedPreset?.Name);
        Assert.True(reopened.PreparedPreset?.Output.StoreMetadata);
        Assert.Equal(new Guid?[] { differentContainer.Id, missing.Id }, reopened.Snapshot().Select(row => row.OrganizerSourceEntryId));
        Assert.Equal(range, reopened.Snapshot()[1].Range);
        Assert.All(reopened.Snapshot(), row => Assert.Equal(BatchEntryStatus.Pending, row.Status));
        Assert.All(prepared, session => Assert.False(Directory.Exists(session.OutputDirectory)));
        Assert.Equal(DownloadStatus.Queued, fixture.Queue.Find(queueId)?.Status);
        Assert.True(fixture.Queue.IsPaused);
        Assert.Equal(2, fixture.Queue.Snapshot().Count);
    }

    [Fact]
    public async Task UnknownMediaAndAChangedLibraryCannotAuthorizeMissingHandoff()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var service = fixture.Service();
        var unknown = Path.Combine(fixture.Source, "unknown.mp4");
        await File.WriteAllBytesAsync(unknown, [4, 5, 6]);
        var list = new OrganizerSourceList("List.txt", fixture.Destination, Entries: [new() { Url = OrganizerTests.Fixture.Url() }]);
        var uncertain = await service.BuildPlanAsync([list], fixture.Source, true);
        var blocked = await service.ReviewMissingAsync(uncertain, Guid.NewGuid(), default);
        Assert.False(blocked.Complete);
        Assert.Empty(blocked.Lists);
        File.Delete(unknown);
        var empty = await service.BuildPlanAsync([list], fixture.Source, true);
        var reviewed = await service.ReviewMissingAsync(empty, Guid.NewGuid(), default);
        Assert.Equal(1, reviewed.Count);
        await fixture.SeedAsync(queue: false);
        var stale = await Assert.ThrowsAsync<IOException>(() => service.RecheckMissingAsync(empty, reviewed, default));
        Assert.Equal("Organizer.MissingChanged", stale.Message);
        Assert.False(Directory.Exists(fixture.Destination));
        Assert.Empty(fixture.Queue.Snapshot());
    }
}
