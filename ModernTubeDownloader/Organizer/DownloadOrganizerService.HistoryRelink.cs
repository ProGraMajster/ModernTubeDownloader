using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Organizer;

[Flags]
internal enum HistoryRelinkEvidence { None = 0, Name = 1, Size = 2, Sidecar = 4, Duration = 8, Container = 16, Streams = 32, Digest = 64 }
internal enum HistoryRelinkConfidence { Unconfirmed, Probable, HashConfirmed, Ambiguous }
internal sealed record HistoryRelinkCandidate(string Path, HistoryRelinkEvidence Evidence, HistoryRelinkConfidence Confidence);
internal sealed record HistoryRelinkReview(IReadOnlyList<HistoryRelinkCandidate> Candidates, HistoryRelinkIntent? ApprovedCandidate);
internal sealed record HistoryRelinkIntent(Guid Id, string RecordKey, string Original, string Target, string Root,
    string Sha256, long Length, bool HadQueueReference, bool PreserveVerification)
{
    internal static bool IsDigest(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
    internal static bool Eligible(DownloadHistoryEntry row) => row.Status == "Completed" &&
        !row.WasPartial && !row.WasLiveRecording && row.LivePartIndex is null;
    internal static string Key(DownloadHistoryEntry row) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { row.VideoId, row.SourceUrl, row.CompletedAt, row.QualityPresetId,
            row.RequestedRange, row.FileSizeBytes, row.DurationSeconds }, JsonDefaults.Options)));
}

public sealed partial class DownloadOrganizerService
{
    private sealed record RelinkAssessment(HistoryRelinkCandidate Candidate, string? Digest, long Length);

    internal async Task<HistoryRelinkReview> ReviewHistoryRelinkAsync(Guid id, IReadOnlyList<string> roots, CancellationToken token)
    {
        var row = history.Find(id);
        if (row is null || !HistoryRelinkIntent.Eligible(row) || roots.Count == 0) return new([], null);
        var audit = HistoryLocationAudit.Run([row], roots, null, token);
        var original = audit.Rows[0];
        if (original.Status is not (HistoryLocationStatus.Missing or HistoryLocationStatus.DriveUnavailable))
            return new([], null);
        var assessments = new List<RelinkAssessment>(original.Candidates.Count);
        foreach (var candidate in original.Candidates)
            assessments.Add(await ReadRelinkCandidateAsync(row, candidate.Path, token).ConfigureAwait(false));
        var candidates = assessments.Select(item => item.Candidate).ToArray();
        var eligible = assessments.Where(item => item.Digest is not null).ToArray();
        if (audit.SearchIncomplete || eligible.Length != 1)
        {
            if (eligible.Length > 1)
                return new(candidates.Select(candidate => candidate.Confidence == HistoryRelinkConfidence.Unconfirmed
                    ? candidate : candidate with { Confidence = HistoryRelinkConfidence.Ambiguous }).ToArray(), null);
            return new(candidates, null);
        }

        var winner = eligible[0];
        var root = roots.Select(OrganizerPathSafety.LocalPath)
            .First(path => OrganizerPathSafety.IsWithin(winner.Candidate.Path, path));
        var priorHash = winner.Candidate.Confidence == HistoryRelinkConfidence.HashConfirmed;
        return new(candidates, new(row.QueueItemId, HistoryRelinkIntent.Key(row), OrganizerPathSafety.LocalPath(row.FinalPath),
            winner.Candidate.Path, root, winner.Digest!, winner.Length, queue.Find(row.QueueItemId) is not null, priorHash));
    }

    private async Task<RelinkAssessment> ReadRelinkCandidateAsync(DownloadHistoryEntry row, string candidate, CancellationToken token)
    {
        var evidence = HistoryRelinkEvidence.Name;
        RelinkAssessment Result(HistoryRelinkConfidence confidence = HistoryRelinkConfidence.Unconfirmed, string? digest = null, long size = 0) =>
            new(new(candidate, evidence, confidence), digest, size);
        try
        {
            if (IsProtected(candidate) || !MediaExtensions.Contains(Path.GetExtension(candidate))) return Result();
            OrganizerPathSafety.CheckAncestors(candidate);
            await using var opened = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            if (opened.Length <= 0) return Result();
            if (row.FileSizeBytes == opened.Length) evidence |= HistoryRelinkEvidence.Size;
            else if (row.FileSizeBytes.HasValue) return Result();
            if (HistoryRelinkIntent.IsDigest(row.FileSha256))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(opened, token).ConfigureAwait(false));
                if (!hash.Equals(row.FileSha256, StringComparison.OrdinalIgnoreCase)) return Result();
                evidence |= HistoryRelinkEvidence.Digest;
                return Result(HistoryRelinkConfidence.HashConfirmed, hash, opened.Length);
            }

            if (!TryIdentity(row.SourceUrl, out var identity) || string.IsNullOrEmpty(row.VideoId)) return Result();
            var matchingSidecar = false;
            var stem = Path.Combine(Path.GetDirectoryName(candidate)!, Path.GetFileNameWithoutExtension(candidate));
            foreach (var sidecar in new[] { stem + ".json", stem + ".info.json" })
            {
                if (OrganizerPathSafety.CheckAncestors(sidecar) is null) continue;
                var source = await MetadataEvidenceAsync(sidecar, token, row.VideoId).ConfigureAwait(false);
                if (source?.Identity != identity) return Result();
                matchingSidecar = true;
            }
            if (matchingSidecar) evidence |= HistoryRelinkEvidence.Sidecar;
            var duration = row.Verification?.DurationSeconds ?? row.DurationSeconds;
            if (!matchingSidecar || !evidence.HasFlag(HistoryRelinkEvidence.Size) || duration is not > 0 ||
                probeRelinkMedia is null) return Result();
            var probe = await probeRelinkMedia(candidate, opened.Length, duration, token).ConfigureAwait(false);
            if (probe.Status != MediaVerificationStatus.Verified || probe.DurationSeconds is not { } actual ||
                Math.Abs(actual - duration.Value) > Math.Max(0.5, duration.Value * 0.01)) return Result();
            evidence |= HistoryRelinkEvidence.Duration | HistoryRelinkEvidence.Container;
            if (!(probe.HasAudio || probe.HasVideo) || row.Verification is { Status: MediaVerificationStatus.Verified } previous &&
                (previous.HasAudio != probe.HasAudio || previous.HasVideo != probe.HasVideo)) return Result();
            evidence |= HistoryRelinkEvidence.Streams;
            var digest = Convert.ToHexString(await SHA256.HashDataAsync(opened, token).ConfigureAwait(false));
            return Result(HistoryRelinkConfidence.Probable, digest, opened.Length);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Result(); }
    }

    internal Task<OrganizerJournal> RelinkHistoryAsync(HistoryRelinkIntent reviewed, IReadOnlyList<string> roots, CancellationToken token) =>
        RunOwnedAsync(async ct =>
        {
            EnsureStoresAvailable();
            if (await HasPendingRecoveryAsync(ct).ConfigureAwait(false)) throw new IOException("Organizer.Error.RecoveryRequired");
            var current = await ReviewHistoryRelinkAsync(reviewed.Id, roots, ct).ConfigureAwait(false);
            if (current.ApprovedCandidate != reviewed) throw new IOException("Organizer.Error.Changed");
            var journal = new OrganizerJournal { Relink = reviewed };
            return await ApplyHistoryRelinkAsync(journal, recovery: false, ct).ConfigureAwait(false);
        }, token);

    private void ValidateRelinkIntent(HistoryRelinkIntent intent)
    {
        if (intent.Id == Guid.Empty || !HistoryRelinkIntent.IsDigest(intent.RecordKey) || !HistoryRelinkIntent.IsDigest(intent.Sha256) ||
            intent.Length <= 0 || !OrganizerPathSafety.Comparer.Equals(intent.Original, OrganizerPathSafety.LocalPath(intent.Original)) ||
            !OrganizerPathSafety.Comparer.Equals(intent.Target, OrganizerPathSafety.LocalPath(intent.Target)) ||
            OrganizerPathSafety.Comparer.Equals(intent.Original, intent.Target) || IsProtected(intent.Target) ||
            !OrganizerPathSafety.IsWithin(intent.Target, OrganizerPathSafety.LocalPath(intent.Root)) ||
            !MediaExtensions.Contains(Path.GetExtension(intent.Target)))
            throw new IOException("Organizer.Error.Journal");
    }

    private FileStream OpenRelinkFile(string file, string root)
    {
        OrganizerPathSafety.DirectoryPath(root, mustExist: true, allowRoot: true);
        OrganizerPathSafety.CheckFile(file, root);
        return new(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private async Task<OrganizerJournal> ApplyHistoryRelinkAsync(OrganizerJournal journal, bool recovery, CancellationToken token)
    {
        ValidateJournal(journal);
        var intent = journal.Relink!;
        var durable = recovery;
        try
        {
            var original = HistoryLocationAudit.Check(intent.Original);
            if (original is not (HistoryLocationStatus.Missing or HistoryLocationStatus.DriveUnavailable) ||
                history.Find(intent.Id) is not { } row) throw new IOException("Organizer.Error.Changed");
            EnsureInactive(intent.Target);
            RefreshReferenceIndex();
            if (TryIdentity(row.SourceUrl, out var identity) && protectedIdentities.Contains(identity))
                throw new IOException("Organizer.Error.Active");
            await using var lease = OpenRelinkFile(intent.Target, intent.Root);
            if (lease.Length != intent.Length ||
                Convert.ToHexString(await SHA256.HashDataAsync(lease, token).ConfigureAwait(false)) != intent.Sha256)
                throw new IOException("Organizer.Error.Changed");
            await history.CommitRelinkAsync(intent, recovery, async writeHistory =>
            {
                await queue.CommitRelinkAsync(intent, recovery, async () =>
                {
                    if (!recovery)
                    {
                        await SaveJournalAsync(journal).ConfigureAwait(false);
                        durable = true;
                    }
                    journal.State = OrganizerJournalState.UpdatingReferences; journal.ErrorCode = null;
                    await SaveJournalAsync(journal).ConfigureAwait(false);
                    await writeHistory().ConfigureAwait(false);
                    observer?.Checkpoint("AfterRelinkHistory", 1);
                }, token).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
            observer?.Checkpoint("AfterRelinkQueue", 1);
            journal.State = OrganizerJournalState.Completed;
            await SaveJournalAsync(journal).ConfigureAwait(false);
            return journal;
        }
        catch (Exception error) when (durable)
        {
            journal.State = OrganizerJournalState.RecoveryRequired;
            journal.ErrorCode = SafeError(error);
            await SaveJournalAsync(journal).ConfigureAwait(false);
            throw;
        }
    }
}
