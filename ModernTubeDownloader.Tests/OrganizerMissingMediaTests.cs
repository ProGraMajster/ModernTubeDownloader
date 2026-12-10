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
    public async Task UnknownMediaRequiresConsentAndChangedLibraryInvalidatesTheReview()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var service = fixture.Service();
        var unknown = Path.Combine(fixture.Source, "unknown.mp4");
        await File.WriteAllBytesAsync(unknown, [4, 5, 6]);
        var list = new OrganizerSourceList("List.txt", fixture.Destination, Entries: [new() { Url = OrganizerTests.Fixture.Url() }]);
        var uncertain = await service.BuildPlanAsync([list], fixture.Source, true);
        var partial = await service.ReviewMissingAsync(uncertain, Guid.NewGuid(), default);
        Assert.False(partial.Complete);
        Assert.True(partial.CanPrepare);
        Assert.Equal(1, partial.Potential);
        await Assert.ThrowsAsync<IOException>(() => service.RecheckMissingAsync(uncertain, partial, default));
        var choice = new HashSet<MissingMediaChoice> { new(0, list.Entries![0].Id) };
        await Assert.ThrowsAsync<IOException>(() => service.RecheckMissingAsync(uncertain, partial, choice, false, default));
        var approved = await service.RecheckMissingAsync(uncertain, partial, choice, true, default);
        Assert.True(approved.AcceptedUncertainty);
        Assert.False(approved.Evidence.Complete);
        await File.AppendAllTextAsync(unknown, "changed");
        await Assert.ThrowsAsync<IOException>(() => service.RecheckMissingAsync(uncertain, partial, choice, true, default));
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

    [Fact]
    public async Task ReviewReportsTheManualSessionInventoryAndAdmitsOnlyConsentedRows()
    {
        await using var fixture = new OrganizerTests.Fixture();
        await fixture.SeedAsync(queue: false);
        for (var index = 200; index < 302; index++)
        {
            var file = Path.Combine(fixture.Source, $"media-{index}.mp4");
            await File.WriteAllBytesAsync(file, [1]);
            await File.WriteAllTextAsync(Path.ChangeExtension(file, ".json"), OrganizerTests.Fixture.Metadata(index));
        }
        for (var index = 0; index < 3; index++)
            await File.WriteAllBytesAsync(Path.Combine(fixture.Source, $"unidentified-{index}.mp4"), [1]);
        var rows = Enumerable.Range(1, 118).Concat([2, 3, 4, 5])
            .Select(index => new BatchImportEntry { Url = OrganizerTests.Fixture.Url(index) }).ToArray();
        var organizer = fixture.Service();
        var list = new OrganizerSourceList("List.txt", fixture.Destination, Entries: rows);
        var plan = await organizer.BuildPlanAsync([list], fixture.Source, true);
        Assert.Equal(209, plan.ScannedFiles);
        Assert.Equal(106, plan.ScannedMediaFiles);
        Assert.Equal(103, plan.IdentifiedMediaFiles);
        Assert.Equal(102, plan.UnmatchedIdentifiedMediaFiles);
        Assert.Single(plan.Matches, match => match.Status == OrganizerMatchStatus.Found);
        Assert.Equal(117, plan.Matches.Count(match => match.Status == OrganizerMatchStatus.Missing));
        Assert.Equal(122, plan.Matches.Count);
        var review = await organizer.ReviewMissingAsync(plan, Guid.NewGuid(), default);
        Assert.Equal(4, review.Duplicates);
        Assert.Equal(1, review.AlreadyPresent);
        Assert.Equal(117, review.Potential);
        Assert.Equal(3, review.Unidentified.Count);
        Assert.All(review.Unidentified, row => Assert.Equal("Organizer.UnknownIdentity.NoSidecar", row.ReasonKey));
        var selected = new HashSet<MissingMediaChoice> { new(0, rows[1].Id), new(0, rows[3].Id) };
        var approval = await organizer.RecheckMissingAsync(plan, review, selected, true, default);
        var store = new BatchSessionStore(Path.Combine(fixture.Paths.RootDirectory, "batch"));
        using var batch = new BatchImportService(store, (_, _) => throw new InvalidOperationException("Unexpected analysis."),
            fixture.Queue, fixture.Settings, new NullAppLogger());
        var prepared = Assert.Single(await batch.PrepareOrganizerMissingAsync(approval, default));
        Assert.Equal(prepared.Id, Assert.Single(await batch.PrepareOrganizerMissingAsync(approval, default)).Id);
        Assert.Equal(rows[1].Id, prepared.Snapshot()[0].OrganizerSourceEntryId);
        Assert.Equal(rows[3].Id, prepared.Snapshot()[1].OrganizerSourceEntryId);
        Assert.True((await store.LoadAsync(prepared.Id)).Paused);
        Assert.True(fixture.Queue.IsPaused);
        Assert.Empty(fixture.Queue.Snapshot());
        Assert.False(Directory.Exists(fixture.Destination));
    }

    [Fact]
    public async Task IncompleteDiskReadOrDamagedHistoryDoesNotPermitConsentedPreparation()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var organizer = fixture.Service();
        var row = new BatchImportEntry { Url = OrganizerTests.Fixture.Url() };
        var list = new OrganizerSourceList("List.txt", fixture.Destination, Entries: [row]);
        var selected = new HashSet<MissingMediaChoice> { new(0, row.Id) };
        var media = Path.Combine(fixture.Source, "unknown.mp4");
        await File.WriteAllBytesAsync(media, [1]);
        await using (var locked = new FileStream(Path.ChangeExtension(media, ".json"), FileMode.CreateNew,
                         FileAccess.ReadWrite, FileShare.None))
        {
            var disk = await organizer.BuildPlanAsync([list], fixture.Source, true);
            var reviewed = await organizer.ReviewMissingAsync(disk, Guid.NewGuid(), default);
            Assert.True(reviewed.Coverage.HasFlag(MissingMediaCoverage.ScanIncomplete));
            Assert.False(reviewed.CanPrepare);
            await Assert.ThrowsAsync<IOException>(() => organizer.RecheckMissingAsync(disk, reviewed, selected, true, default));
        }
        await File.WriteAllTextAsync(fixture.Paths.HistoryFile, "{broken");
        await fixture.History.LoadAsync();
        var plan = await organizer.BuildPlanAsync([list], fixture.Source, true);
        var damaged = await organizer.ReviewMissingAsync(plan, Guid.NewGuid(), default);
        Assert.True(damaged.Coverage.HasFlag(MissingMediaCoverage.HistoryUnavailable));
        Assert.False(damaged.CanPrepare);
        await Assert.ThrowsAsync<IOException>(() => organizer.RecheckMissingAsync(plan, damaged, selected, true, default));
    }

    [Fact]
    public async Task ReviewRechecksTheImportedListAndTargetBeforeCreatingBatch()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var organizer = fixture.Service();
        var file = Path.Combine(fixture.Root, "urls.txt");
        await File.WriteAllTextAsync(file, OrganizerTests.Fixture.Url());
        var list = new OrganizerSourceList("List.txt", fixture.Destination, SourceFile: file);
        var plan = await organizer.BuildPlanAsync([list], fixture.Source, true);
        var review = await organizer.ReviewMissingAsync(plan, Guid.NewGuid(), default);
        await File.WriteAllTextAsync(file, OrganizerTests.Fixture.Url(2));
        await Assert.ThrowsAsync<IOException>(() => organizer.RecheckMissingAsync(plan, review, default));

        var current = await organizer.BuildPlanAsync([list], fixture.Source, true);
        var currentReview = await organizer.ReviewMissingAsync(current, Guid.NewGuid(), default);
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.Destination)!);
        await File.WriteAllTextAsync(fixture.Destination, "destination is now a file");
        await Assert.ThrowsAsync<OrganizerPathException>(() => organizer.RecheckMissingAsync(current, currentReview, default));
    }
}
