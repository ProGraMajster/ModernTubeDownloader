using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using Fixture = ModernTubeDownloader.Tests.OrganizerTests.Fixture;

namespace ModernTubeDownloader.Tests;

public sealed class OrganizerRecoveryBatchTests
{
    [Fact]
    public async Task ResumesOnlyConfirmedIndependentMovesAndRetriesAfterConflictClears()
    {
        await using var fixture = new Fixture();
        var service = fixture.Service();
        var first = await CreateAsync(fixture, service, 1);
        var conflict = await CreateAsync(fixture, service, 2);
        var unavailable = await CreateAsync(fixture, service, 3,
            journal => journal.ScanRoot = Path.Combine(fixture.Source, "missing-directory"));
        var target = conflict.Matches[0].Files[0].Destination;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, "existing file");
        var review = await service.ReviewRecoveryAsync(default);
        Assert.Equal(OrganizerRecoveryDisposition.Ready, review.Single(item => item.Id == first.Id).Disposition);
        Assert.Equal(OrganizerRecoveryDisposition.Conflict, review.Single(item => item.Id == conflict.Id).Disposition);
        Assert.Equal(OrganizerRecoveryDisposition.Unavailable, review.Single(item => item.Id == unavailable.Id).Disposition);
        Assert.Equal("existing file", await File.ReadAllTextAsync(target));
        Assert.All(new[] { first, conflict, unavailable }, journal => Assert.True(File.Exists(journal.Matches[0].MediaPath)));

        var recovered = Assert.Single(await service.RecoverReviewedAsync(review, default));
        Assert.Equal(first.Id, recovered.Id);
        Assert.Equal(OrganizerRecoveryDisposition.Recovered, recovered.Disposition);
        Assert.Equal(first.Matches[0].Files[0].Destination, fixture.History.Find(fixture.Queue.Snapshot().Single(job => job.VideoId == "1").Id)!.FinalPath);
        Assert.Equal("existing file", await File.ReadAllTextAsync(target));
        Assert.True(File.Exists(conflict.Matches[0].MediaPath));
        File.Delete(target);
        var retry = await service.ReviewRecoveryAsync(default);
        Assert.Equal(conflict.Id, Assert.Single(await service.RecoverReviewedAsync(retry, default)).Id);
        Assert.True(File.Exists(target));
        Assert.True(await service.HasPendingRecoveryAsync());
    }

    [Fact]
    public async Task SharedPathsAndUnreadableFootprintsLeaveOriginalsAndJournalsUntouched()
    {
        await using var fixture = new Fixture();
        var service = fixture.Service();
        var first = await CreateAsync(fixture, service, 1);
        var other = new OrganizerJournal
        {
            CreatedAt = first.CreatedAt.AddSeconds(1),
            ScanRoot = first.ScanRoot,
            Matches = [first.Matches[0].Retarget(Path.Combine(fixture.Root, "alternate"))]
        };
        await WriteAsync(service, other);
        var unrelated = await CreateAsync(fixture, service, 2);
        var review = await service.ReviewRecoveryAsync(default);
        Assert.Equal(new[] { first.Id, other.Id }, review.Where(item => item.Disposition == OrganizerRecoveryDisposition.Conflict)
            .Select(item => item.Id));
        var approved = Assert.Single(review, item => item.Disposition == OrganizerRecoveryDisposition.Ready);
        Assert.Equal(unrelated.Id, approved.Id);

        var corrupt = Path.Combine(service.JournalDirectory, Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(corrupt, "{torn");
        Assert.Equal(OrganizerRecoveryDisposition.Uncertain,
            Assert.Single(await service.RecoverReviewedAsync([approved], default)).Disposition);
        Assert.Contains(await service.JournalsAsync(), item => !item.Readable);
        Assert.Equal("{torn", await File.ReadAllTextAsync(corrupt));
        Assert.True(File.Exists(first.Matches[0].MediaPath));
        Assert.True(File.Exists(unrelated.Matches[0].MediaPath));
        Assert.False(Directory.Exists(fixture.Destination));
    }

    [Fact]
    public async Task CancellationKeepsLaterJournalsPendingAndNextReviewSkipsCompletedWork()
    {
        await using var fixture = new Fixture();
        using var cancel = new CancellationTokenSource();
        var service = fixture.Service(new CancelAfterFirst(cancel));
        // Reverse creation order deliberately. Recovery uses creation time, then id.
        var second = await CreateAsync(fixture, service, 2);
        var first = await CreateAsync(fixture, service, 1);
        var review = await service.ReviewRecoveryAsync(default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RecoverReviewedAsync(review.Reverse().ToArray(), cancel.Token));
        Assert.False(File.Exists(first.Matches[0].MediaPath));
        Assert.True(File.Exists(second.Matches[0].MediaPath));
        Assert.Equal(OrganizerJournalState.Completed, Assert.Single(await service.JournalsAsync(), item => item.Id == first.Id).State);
        var retry = await service.ReviewRecoveryAsync(default);
        Assert.Equal(second.Id, Assert.Single(retry).Id);
        Assert.Equal(OrganizerRecoveryDisposition.Recovered,
            Assert.Single(await service.RecoverReviewedAsync(retry, default)).Disposition);
        Assert.False(await service.HasPendingRecoveryAsync());
    }

    [Fact]
    public async Task ChangedManifestAndCanonicalReferencesAreRecheckedAfterConfirmation()
    {
        await using var fixture = new Fixture();
        var service = fixture.Service();
        var first = await CreateAsync(fixture, service, 1);
        var second = await CreateAsync(fixture, service, 2);
        var review = await service.ReviewRecoveryAsync(default);
        var destination = Path.Combine(fixture.Root, "new-target");
        first.Matches[0] = first.Matches[0].Retarget(destination);
        await WriteAsync(service, first);
        var original = Assert.Single(fixture.History.Snapshot(), row => row.VideoId == "2");
        await fixture.History.AddAsync(original with { VideoId = "different-identity" });
        var results = await service.RecoverReviewedAsync(review, default);
        Assert.All(results, result => Assert.Equal(OrganizerRecoveryDisposition.Review, result.Disposition));
        Assert.True(File.Exists(first.Matches[0].MediaPath));
        Assert.True(File.Exists(second.Matches[0].MediaPath));
        Assert.False(Directory.Exists(destination));
        Assert.False(Directory.Exists(fixture.Destination));
    }

    [Fact]
    public async Task ReviewsPendingJournalsBeyondTheRecentListLimit()
    {
        await using var fixture = new Fixture();
        var service = fixture.Service();
        var earliest = await CreateAsync(fixture, service, 1);
        for (var index = 2; index <= 102; index++)
        {
            var source = Path.Combine(fixture.Source, $"pending-{index}.mp4");
            var target = Path.Combine(fixture.Destination, Path.GetFileName(source));
            await WriteAsync(service, new()
            {
                CreatedAt = DateTimeOffset.UnixEpoch.AddSeconds(index), ScanRoot = fixture.Source,
                UndoRequested = true, State = OrganizerJournalState.RecoveryRequired,
                Matches = [new() { MediaPath = source, Files = [new() { Source = source, Destination = target }] }]
            });
        }
        Assert.DoesNotContain(await service.JournalsAsync(), item => item.Id == earliest.Id);
        var review = await service.ReviewRecoveryAsync(default);
        Assert.Equal(102, review.Count);
        Assert.Equal(earliest.Id, Assert.Single(review, item => item.Disposition == OrganizerRecoveryDisposition.Ready).Id);
    }

    [Fact]
    public async Task RetargetedSelectionAcrossThreePagesMovesVerifiedFilesAndRejectsTheOldPlan()
    {
        await using var fixture = new Fixture();
        var service = fixture.Service();
        var list = new OrganizerSourceList("multi-page fixture", fixture.Destination,
            Entries: Enumerable.Range(1, 84).Select(index => new BatchImportEntry { Url = Fixture.Url(index) }).ToArray());
        for (var index = 1; index <= 84; index++)
        {
            var media = Path.Combine(fixture.Source, $"recording {index}.mp4");
            await File.WriteAllBytesAsync(media, BitConverter.GetBytes(index));
            await File.WriteAllTextAsync(Path.ChangeExtension(media, ".json"), Fixture.Metadata(index));
        }
        var before = await service.BuildPlanAsync([list], fixture.Source, recursive: true);
        var target = Path.Combine(fixture.Root, "retargeted");
        var after = await service.RevalidateDestinationsAsync(before, [list with { DestinationDirectory = target }], Guid.NewGuid(), default);
        Assert.Equal(before.Matches.Select(match => match.Id), after.Matches.Select(match => match.Id));
        Assert.Equal(before.Matches.SelectMany(match => match.Files).Select(file => file.Sha256),
            after.Matches.SelectMany(match => match.Files).Select(file => file.Sha256));
        var selected = after.Matches.Chunk(DownloadOrganizerService.PageSize).Select(page => page[0].Id).ToArray();
        Assert.Equal(3, selected.Length);
        await Assert.ThrowsAsync<IOException>(() => service.MoveSelectedAsync(before, selected));
        var result = await service.MoveSelectedAsync(after, selected);
        Assert.Equal(3, result.Matches.Count);
        Assert.Equal(6, Directory.GetFiles(target).Length);
        Assert.Equal(162, Directory.GetFiles(fixture.Source).Length);
        Assert.False(Directory.Exists(fixture.Destination));
        await service.UndoAsync(result.Id);
        Assert.Equal(168, Directory.GetFiles(fixture.Source).Length);
    }

    private static async Task<OrganizerJournal> CreateAsync(Fixture fixture, DownloadOrganizerService service, int number,
        Action<OrganizerJournal>? configure = null)
    {
        await fixture.SeedAsync(number);
        var match = Assert.Single((await fixture.PlanAsync(service, number)).Matches);
        Assert.Equal(OrganizerMatchStatus.Found, match.Status);
        var journal = new OrganizerJournal
        {
            ScanRoot = fixture.Source, Matches = [match], CreatedAt = DateTimeOffset.UnixEpoch.AddSeconds(number),
            State = OrganizerJournalState.RecoveryRequired
        };
        configure?.Invoke(journal);
        await WriteAsync(service, journal);
        return journal;
    }

    private static Task WriteAsync(DownloadOrganizerService service, OrganizerJournal journal) =>
        AtomicJsonFile.WriteAsync(Path.Combine(service.JournalDirectory, $"{journal.Id:N}.json"), journal);

    private sealed class CancelAfterFirst(CancellationTokenSource cancel) : IOrganizerFaultObserver
    {
        public void Checkpoint(string step, int completedFiles)
        {
            if (step == "AfterQueue") cancel.Cancel();
        }
    }
}
