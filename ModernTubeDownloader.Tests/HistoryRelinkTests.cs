using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class HistoryRelinkTests
{
    [Fact]
    public async Task HistoryAppendReusesUnrelatedDuplicateEntriesAndKeepsBoundedNewestPaths()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var source = await fixture.SeedAsync(number: 7, queue: false);
        var unrelated = await fixture.SeedAsync(number: 8, queue: false);
        var sourceKey = HistoryDuplicateGuidance.Identity(source.SourceUrl)!;
        var unrelatedKey = HistoryDuplicateGuidance.Identity(unrelated.SourceUrl)!;
        var old = fixture.History.ReadDuplicatePaths(default);
        var replacements = new List<DownloadHistoryEntry>();
        for (var index = 0; index < 4; index++)
        {
            var appended = source with { QueueItemId = Guid.NewGuid(), FinalPath = source.FinalPath + index };
            await fixture.History.AddAsync(appended);
            replacements.Add(appended);
            Assert.Same(old[unrelatedKey], fixture.History.ReadDuplicatePaths(default)[unrelatedKey]);
        }

        var updated = fixture.History.ReadDuplicatePaths(default)[sourceKey];
        Assert.Equal(replacements.TakeLast(3).Reverse().Select(item => item.FinalPath), updated.Paths);
        Assert.True(updated.More);
        Assert.Equal(source.FinalPath, Assert.Single(old[sourceKey].Paths));

        var last = replacements[^1];
        await fixture.History.AddAsync(last with { FinalPath = source.FinalPath });
        var reopened = new HistoryService(fixture.Paths, new NullAppLogger());
        await reopened.LoadAsync();
        var expected = reopened.ReadDuplicatePaths(default)[sourceKey];
        var actual = fixture.History.ReadDuplicatePaths(default)[sourceKey];
        Assert.Equal(expected.Paths, actual.Paths);
        Assert.Equal(expected.More, actual.More);
    }

    [Fact]
    public async Task HistoryDuplicateGuidanceDistinguishesStoredReadableQueuedAndUncertainRows()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var readable = await fixture.SeedAsync(number: 1, queue: false);
        var absent = await fixture.SeedAsync(number: 2, queue: false);
        var unconfirmed = await fixture.SeedAsync(number: 3, queue: false);
        File.Delete(absent.FinalPath);
        await fixture.History.AddAsync(unconfirmed with { FinalPath = "unknown" });
        fixture.Queue.Add(new() { SourceUrl = readable.SourceUrl, VideoId = readable.VideoId, Status = DownloadStatus.Queued });
        var index = fixture.History.ReadDuplicatePaths(default);
        Assert.Same(index, fixture.History.ReadDuplicatePaths(default));
        var summary = HistoryDuplicateGuidance.Inspect(fixture.History, fixture.Queue,
            [readable.SourceUrl, absent.SourceUrl, unconfirmed.SourceUrl], default);
        Assert.Equal(new HistoryDuplicateSummary(1, 1, 0, 1, 1, false), summary);
        Assert.Single(fixture.Queue.Snapshot());
        var unavailable = HistoryDuplicateGuidance.Inspect(fixture.History, fixture.Queue,
            Enumerable.Repeat(OrganizerTests.Fixture.Url(99), HistoryDuplicateGuidance.MaximumSources + 1).ToArray(), default);
        Assert.True(unavailable.Limited);
        Assert.True(unavailable.RequiresReview);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HistoryRelinkReopensAfterCheckpointFailureAndPreservesCanonicalRecords(bool priorHash)
    {
        await using var fixture = new OrganizerTests.Fixture();
        var (entry, target, bytes) = await PrepareAsync(fixture, priorHash);
        var originalQueue = fixture.Queue.Find(entry.QueueItemId)!;
        var jobSession = originalQueue.JobSessionId;
        var fault = new Interrupt(() => Assert.False(fixture.Queue.Remove(entry.QueueItemId)));
        await using var owner = new OwnedOrganizer(fixture, fault);
        var service = owner.Service;
        var review = await service.ReviewHistoryRelinkAsync(entry.QueueItemId, [fixture.Destination], default);
        Assert.Equal(priorHash ? HistoryRelinkConfidence.HashConfirmed : HistoryRelinkConfidence.Probable,
            Assert.Single(review.Candidates).Confidence);
        Assert.NotNull(review.ApprovedCandidate);
        await Assert.ThrowsAsync<IOException>(() => service.RelinkHistoryAsync(review.ApprovedCandidate, [fixture.Destination], default));
        Assert.Equal(target, fixture.History.Find(entry.QueueItemId)!.FinalPath);
        Assert.Equal(entry.FinalPath, originalQueue.FinalFile);
        var journal = Assert.Single(await service.JournalsAsync());
        Assert.Equal(OrganizerJournalState.RecoveryRequired, journal.State);
        Assert.True(journal.IsRelink);
        Assert.True(await service.HasPendingRecoveryAsync());
        var blockedMove = await Assert.ThrowsAsync<IOException>(() => service.MoveSelectedAsync(new(), []));
        Assert.Equal("Organizer.Error.RecoveryRequired", blockedMove.Message);

        var history = new HistoryService(fixture.Paths, new NullAppLogger());
        var queue = new DownloadQueueService(new QueuePersistenceService(fixture.Paths, new NullAppLogger()), new NullAppLogger(), fixture.Settings);
        await history.LoadAsync();
        await queue.LoadAsync();
        using var recovery = new DownloadOrganizerService(fixture.Paths, history, queue, fixture.Settings, new NullAppLogger());
        Assert.Equal(entry.FinalPath, queue.Find(entry.QueueItemId)!.FinalFile);
        Assert.Equal(OrganizerJournalState.Completed, (await recovery.RecoverAsync(journal.Id)).State);
        Assert.Equal(OrganizerJournalState.Completed, (await recovery.RecoverAsync(journal.Id)).State);
        var restored = history.Find(entry.QueueItemId)!;
        Assert.Equal(entry.QueueItemId, restored.QueueItemId);
        Assert.Equal(entry.CompletedAt, restored.CompletedAt);
        Assert.Equal(entry.PlaylistId, restored.PlaylistId);
        Assert.Equal("preserve", restored.AdditionalData!["futureField"].GetString());
        Assert.Equal(priorHash ? entry.Verification : null, restored.Verification);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), restored.FileSha256);
        Assert.Equal(target, restored.FinalPath);
        var job = queue.Find(entry.QueueItemId)!;
        Assert.Equal(jobSession, job.JobSessionId);
        Assert.Equal(DownloadStatus.Completed, job.Status);
        Assert.Equal(target, job.FinalFile);
        Assert.False(File.Exists(entry.FinalPath));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(target));
        await Assert.ThrowsAsync<IOException>(() => recovery.UndoAsync(journal.Id));
    }

    [Fact]
    public async Task HistoryRelinkRefusesAmbiguousUncorroboratedAndChangedCandidates()
    {
        await using var fixture = new OrganizerTests.Fixture();
        var (entry, target, bytes) = await PrepareAsync(fixture, priorHash: false);
        var sidecar = Path.ChangeExtension(target, ".json");
        await using var owner = new OwnedOrganizer(fixture);
        var service = owner.Service;
        await File.WriteAllTextAsync(sidecar, OrganizerTests.Fixture.Metadata(2));
        var unsupported = await service.ReviewHistoryRelinkAsync(entry.QueueItemId, [fixture.Destination], default);
        Assert.Null(unsupported.ApprovedCandidate);
        Assert.Equal(HistoryRelinkConfidence.Unconfirmed, Assert.Single(unsupported.Candidates).Confidence);
        await File.WriteAllTextAsync(sidecar, OrganizerTests.Fixture.Metadata());
        var nested = Directory.CreateDirectory(Path.Combine(fixture.Destination, "another")).FullName;
        var copy = Path.Combine(nested, Path.GetFileName(target));
        await File.WriteAllBytesAsync(copy, bytes);
        await File.WriteAllTextAsync(Path.ChangeExtension(copy, ".json"), OrganizerTests.Fixture.Metadata());
        var ambiguous = await service.ReviewHistoryRelinkAsync(entry.QueueItemId, [fixture.Destination], default);
        Assert.Null(ambiguous.ApprovedCandidate);
        Assert.All(ambiguous.Candidates, candidate => Assert.Equal(HistoryRelinkConfidence.Ambiguous, candidate.Confidence));
        File.Delete(copy);
        var review = await service.ReviewHistoryRelinkAsync(entry.QueueItemId, [fixture.Destination], default);
        Assert.NotNull(review.ApprovedCandidate);
        bytes[0] ^= 0xFF;
        await File.WriteAllBytesAsync(target, bytes);
        await Assert.ThrowsAsync<IOException>(() => service.RelinkHistoryAsync(review.ApprovedCandidate, [fixture.Destination], default));
        Assert.Equal(entry.FinalPath, fixture.History.Find(entry.QueueItemId)!.FinalPath);
        Assert.Empty(await service.JournalsAsync());
    }

    private static async Task<(DownloadHistoryEntry Entry, string Target, byte[] Bytes)> PrepareAsync(OrganizerTests.Fixture fixture, bool priorHash)
    {
        var original = await fixture.SeedAsync();
        var bytes = await File.ReadAllBytesAsync(original.FinalPath);
        var entry = original with
        {
            FileSha256 = priorHash ? Convert.ToHexString(SHA256.HashData(bytes)) : null,
            DurationSeconds = 12,
            Verification = new(MediaVerificationStatus.Verified, MediaVerificationCode.Recognized, DateTimeOffset.UtcNow, DurationSeconds: 12, HasVideo: true),
            AdditionalData = new() { ["futureField"] = JsonSerializer.SerializeToElement("preserve") }
        };
        await fixture.History.AddAsync(entry);
        var target = Path.Combine(Directory.CreateDirectory(fixture.Destination).FullName, Path.GetFileName(entry.FinalPath));
        File.Move(entry.FinalPath, target);
        File.Move(Path.ChangeExtension(entry.FinalPath, ".json"), Path.ChangeExtension(target, ".json"));
        return (entry, target, bytes);
    }

    private sealed class Interrupt(Action observed) : IOrganizerFaultObserver
    {
        public void Checkpoint(string step, int completedFiles)
        {
            if (step != "AfterRelinkHistory") return;
            observed();
            throw new IOException("Synthetic interruption between durable media references.");
        }
    }

    private sealed class OwnedOrganizer(OrganizerTests.Fixture fixture, IOrganizerFaultObserver? observer = null) : IAsyncDisposable
    {
        internal DownloadOrganizerService Service { get; } = new(fixture.Paths, fixture.History, fixture.Queue, fixture.Settings, new NullAppLogger(),
            observer, (_, _, _, _) => Task.FromResult(new MediaVerification(MediaVerificationStatus.Verified,
                MediaVerificationCode.Recognized, DateTimeOffset.UtcNow, DurationSeconds: 12, HasVideo: true)));
        public async ValueTask DisposeAsync() => await Service.StopAsync();
    }
}
