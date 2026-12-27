using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

/// <summary>One existing publication receipt per session and part. The queue item is a
/// binding for the publisher only. It never enters the VOD queue or its store.</summary>
internal static class LivePartPublication
{
    internal const string Publishing = "Live.Publishing";
    private const string Invalid = "OutputOptions.InvalidJournal";

    internal static DownloadQueueItem Job(LiveSession live) => new()
    {
        Id = live.Id,
        JobSessionId = new Guid(live.PartIndex, 0x4c49, 0x5645, 0x50, 0x41, 0x52, 0x54, 0, 0, 0, 1),
        VideoId = live.MediaId, SourceUrl = live.SourceUrl,
        QualityPresetId = live.QualityPresetId, PreferredVideoContainer = live.Container
    };

    internal static async Task RecoverAsync(LiveSession live, HistoryService history, IAppLogger logger, CancellationToken token)
    {
        try
        {
            var publisher = new DownloadArtifactPublisher(history.Profile, new QueueStorageSafety());
            var publication = await publisher.ResumePublicationAsync(Job(live), token, requireBinding: true).ConfigureAwait(false);
            if (publication is null)
            {
                // Older sessions and interrupted remuxes have no publication intent.
                // The durable marker, however, always follows a successful journal save.
                if (live.StatusMessageKey == Publishing) throw new InvalidDataException(Invalid);
                return;
            }
            await RecordAsync(live, publisher, publication.Artifacts.Single(), publication.Partial,
                history, null, (apply, _) => apply(live), null, token).ConfigureAwait(false);
            live.State = !publication.Partial ? LiveSessionState.Completed :
                live.PartFailures?.ContainsKey(live.PartIndex - 1) == true ? LiveSessionState.Interrupted : LiveSessionState.Partial;
            live.StopRequested = false;
            live.RecordingEndedAt = history.Find(live.Id, live.PartIndex - 1)?.RecordingEndedAt;
            live.CurrentSpeed = null;
            live.RetryAt = null;
            if (live.RecoveryWarningKey == Invalid) live.RecoveryWarningKey = null;
            logger.Info($"Recovered LIVE publication LiveSessionId={live.Id} PartIndex={live.PartIndex - 1}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            // Preserve the receipt, original bytes and part number. No filename search,
            // automatic re-recording, or replacement of a conflicting History row.
            live.StatusMessageKey = Publishing;
            live.RecoveryWarningKey = Invalid;
            live.State = LiveSessionState.Failed;
            live.CurrentSpeed = null;
            logger.Warning($"LIVE publication retained LiveSessionId={live.Id} PartIndex={live.PartIndex} Error={error.GetType().Name}");
        }
    }

    internal static async Task RecordAsync(LiveSession live, DownloadArtifactPublisher publisher,
        DownloadArtifact artifact, bool partial, HistoryService history, FfmpegService? ffmpeg,
        Action<Action<LiveSession>, bool> update, Func<CancellationToken, Task>? saveSession, CancellationToken token)
    {
        if (artifact is not { Kind: DownloadArtifactKind.PrimaryMedia, State: DownloadArtifactState.Published,
                Format: "mkv", Path: { } path, Bytes: > 0, Sha256.Length: 64, MediaProbe.DurationSeconds: > 0 } ||
            !double.IsFinite(artifact.MediaProbe.DurationSeconds)) throw new InvalidDataException(Invalid);
        var index = live.PartIndex;
        var next = checked(index + 1);
        var prior = history.Find(live.Id, index);
        if (prior is not null && (!prior.WasLiveRecording || prior.VideoId != live.MediaId ||
            prior.SourceUrl != live.SourceUrl || prior.WasPartial != partial || prior.FileSha256 != artifact.Sha256 ||
            !OrganizerPathSafety.Comparer.Equals(prior.FinalPath, path)))
            throw new InvalidDataException(Invalid);

        using var directory = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path)!, false, Invalid);
        using var held = await publisher.HoldLivePartAsync(Job(live), artifact, token).ConfigureAwait(false);
        var seconds = artifact.MediaProbe.DurationSeconds;
        var duration = TimeSpan.FromSeconds(seconds);
        var bytes = held.Length;
        var cache = Measurements.GetOrCreateValue(live);
        Remember(cache, path, await Stamp.ReadAsync(path, held.SafeFileHandle, artifact.Sha256, token).ConfigureAwait(false), seconds);
        foreach (var other in live.Parts.Distinct(OrganizerPathSafety.Comparer))
        {
            if (OrganizerPathSafety.Comparer.Equals(other, path) || !File.Exists(other)) continue;
            token.ThrowIfCancellationRequested();
            try
            {
                using var handle = ToolCleanupFile.Open(other, false, false);
                if (!ToolCleanupFile.HasSingleLink(handle)) continue;
                var stamp = await Stamp.ReadAsync(other, handle, null, token).ConfigureAwait(false);
                bytes = checked(bytes + RandomAccess.GetLength(handle));
                if (stamp is not null && cache.TryGetValue(other, out var saved) && stamp == saved.Stamp)
                {
                    duration += TimeSpan.FromSeconds(saved.Seconds);
                    continue;
                }
                cache.Remove(other);
                if (ffmpeg is null)
                {
                    // Startup cannot launch external tools. Reuse an earlier duration
                    // only if the previous part's recorded content still matches.
                    var row = history.OrderedForRead(token).FirstOrDefault(entry => entry.QueueItemId == live.Id &&
                        entry.WasLiveRecording && entry.LivePartIndex < index && OrganizerPathSafety.Comparer.Equals(entry.FinalPath, other));
                    if (row is { DurationSeconds: > 0, FileSha256.Length: 64 } &&
                        (stamp?.Hash ?? (await DownloadArtifactPublisher.InspectAsync(other, token).ConfigureAwait(false)).Hash) == row.FileSha256)
                        duration += TimeSpan.FromSeconds(row.DurationSeconds.Value);
                }
                else if (await ffmpeg.TryProbeMediaAsync(other, token, localArtifact: true).ConfigureAwait(false)
                    is { DurationSeconds: > 0 and var measured, HasAudio: true })
                {
                    duration += TimeSpan.FromSeconds(measured);
                    Remember(cache, other, stamp, measured);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                cache.Remove(other);
            }
        }
        update(current =>
        {
            if (!current.Parts.Contains(path, OrganizerPathSafety.Comparer)) current.Parts.Add(path);
            current.BytesWritten = bytes;
            current.RecordedDuration = duration;
        }, true);
        if (saveSession is not null) await saveSession(token).ConfigureAwait(false);
        if (prior is null)
            await history.AddAsync(new DownloadHistoryEntry(live.Id, live.Title, live.SourceUrl, live.MediaId, live.Channel,
                QualityPreset.Find(live.QualityPresetId).DisplayName, path, DateTimeOffset.Now, partial ? "Partial" : "Completed",
                live.ThumbnailUrl, live.QualityPresetId, LivePartIndex: index, WasLiveRecording: true,
                RecordingStartedAt: live.RecordingStartedAt, RecordingEndedAt: DateTimeOffset.UtcNow, RecordedDuration: duration,
                WasPartial: partial, PartsCount: live.Parts.Count, DurationSeconds: seconds, FileSizeBytes: held.Length)
                { FileSha256 = artifact.Sha256 }, token).ConfigureAwait(false);
        // The current index points to the exact receipt until both stores agree.
        update(current =>
        {
            current.PartIndex = next;
            current.StatusMessageKey = partial ? "Queue.Detail.Partial" : "Queue.Detail.Completed";
            if (!partial)
            {
                current.State = LiveSessionState.Completed;
                current.RecordingEndedAt = DateTimeOffset.UtcNow;
                current.CurrentSpeed = null;
            }
        }, true);
    }

    // Session-local optimization only. The publication and startup path always
    // authenticate the receipt, verify file identity and hash the actual bytes.
    private static readonly ConditionalWeakTable<LiveSession, Dictionary<string, (Stamp Stamp, double Seconds)>> Measurements = new();

    private static void Remember(Dictionary<string, (Stamp Stamp, double Seconds)> cache, string path, Stamp? stamp, double seconds)
    {
        if (stamp is not null) cache[path] = (stamp, seconds);
    }

    private sealed record Stamp(PublicationFileIdentity Identity, long Length, long Write, long Change, string? Hash)
    {
        internal static async Task<Stamp?> ReadAsync(string path, SafeFileHandle file, string? verifiedHash, CancellationToken token)
        {
            if (PublicationFileIdentity.Read(file) is not { } id) return null;
            if (WindowsStorageVolume.Find(Path.GetDirectoryName(path)!) is { CanAdopt: true } &&
                GetFileInformationByHandleEx(file, 0, out var basic, (uint)Marshal.SizeOf<BasicInfo>()) && basic.ChangeTime > 0)
                return new(id, RandomAccess.GetLength(file), basic.LastWriteTime, basic.ChangeTime, null);
            // A coarse or unspecified timestamp is insufficient to recognize unchanged content.
            verifiedHash ??= (await DownloadArtifactPublisher.InspectAsync(path, token, id).ConfigureAwait(false)).Hash;
            return new(id, RandomAccess.GetLength(file), 0, 0, verifiedHash);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        internal long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        internal uint FileAttributes;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out BasicInfo info, uint size);
}

internal sealed partial class DownloadArtifactPublisher
{
    internal Func<Task>? OnJournalSaved { get; init; }

    internal async Task<FileStream> HoldLivePartAsync(DownloadQueueItem item, DownloadArtifact artifact, CancellationToken token)
    {
        var path = JournalPath(item);
        using var gate = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        OrganizerPathSafety.CheckAncestors(path);
        var journal = await AtomicJsonFile.ReadAsync<Journal>(path, token).ConfigureAwait(false);
        if (journal?.Entries is not [var entry] || entry.Artifact != artifact || journal.RefreshSource != PublicationBinding(item))
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        CheckSeal(journal);
        var held = OpenVerified(artifact.Path!, entry, false, token);
        try
        {
            await VerifyHandleAsync(held, entry, token).ConfigureAwait(false);
            return held;
        }
        catch { held.Dispose(); throw; }
    }
}
