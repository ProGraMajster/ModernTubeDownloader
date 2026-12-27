using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    private static readonly ProfileCategory[] Stores = [ ProfileCategory.Settings, ProfileCategory.Presets,
        ProfileCategory.Queue, ProfileCategory.History, ProfileCategory.Batch, ProfileCategory.Live, ProfileCategory.Lists ];

    private static string StorePath(AppPaths profile, ProfileCategory category) => category switch
    {
        ProfileCategory.Settings => profile.SettingsFile,
        ProfileCategory.Presets => Path.Combine(profile.RootDirectory, "download-presets.json"),
        ProfileCategory.Queue => profile.QueueFile,
        ProfileCategory.History => profile.HistoryFile,
        ProfileCategory.Batch => Path.Combine(profile.RootDirectory, "Batch"),
        ProfileCategory.Live => profile.LiveSessionsFile,
        ProfileCategory.Lists => Path.Combine(profile.RootDirectory, "saved-lists.json"),
        _ => throw new InvalidDataException("ProfileBackup.Invalid")
    };

    private sealed class Snapshot
    {
        internal Preferences? Settings;
        internal Preset[] Presets = [];
        internal Queued[] Queue = [];
        internal Past[] History = [];
        internal BatchGroup[] Batch = [];
        internal Recording[] Live = [];
        internal SavedListDocument Lists = new(1, []);
        internal int Excluded;
        internal int SkippedQueue, SkippedBatch, SkippedLive;
        internal bool Active;
        internal string Digest = "";
        internal string ContentHash() => Hash(JsonSerializer.SerializeToUtf8Bytes(
            new { Settings, Presets, Queue, History, Batch, Live, Lists, Excluded }, Strict));
        internal int CurrentCount(ProfileCategory categories) => Count(categories) +
            (categories.HasFlag(ProfileCategory.Queue) ? SkippedQueue : 0) +
            (categories.HasFlag(ProfileCategory.Live) ? SkippedLive : 0) +
            (categories.HasFlag(ProfileCategory.Batch) ? SkippedBatch : 0);
        internal int Count(ProfileCategory categories) => Stores.Where(c => categories.HasFlag(c)).Sum(c => c switch
        {
            ProfileCategory.Settings => Settings is null ? 0 : 1,
            ProfileCategory.Presets => Presets.Length,
            ProfileCategory.Queue => Queue.Length,
            ProfileCategory.History => History.Length,
            ProfileCategory.Live => Live.Length,
            ProfileCategory.Batch => Batch.Length + Batch.Sum(group => group.Rows.Length),
            ProfileCategory.Lists => Lists.Sources.Length,
            _ => 0
        });
    }

    private bool IsBusy => owners is not null && (owners.Processor.ActiveCount != 0 ||
        owners.Live.HasActiveSessions || owners.Batch.IsOperating || owners.Queue.HasUnsavedChanges);

    // Check native bytes on both sides of the reads. No owner locks are held across
    // calls into another service. A racing writer invalidates the whole observation.
    private async Task<Snapshot> CaptureAsync(ProfileCategory categories, CancellationToken token)
    {
        var before = Fingerprint(paths, categories, token);
        var log = new NullAppLogger();
        var result = new Snapshot { Active = IsBusy, Digest = before };
        if (categories.HasFlag(ProfileCategory.Settings))
        {
            var service = new SettingsService(paths, log);
            await service.LoadAsync(token).ConfigureAwait(false);
            Require(!service.LoadFailed);
            var v = service.Current;
            result.Settings = new(v.Language, v.ThemeMode, v.DefaultQualityPresetId, v.PreferredVideoContainer,
                v.MaxSimultaneousDownloads, v.MaxSimultaneousLiveRecordings, v.RetryFailedDownloads,
                v.AdditionalRetryAttempts, v.StoreMetadataJson, v.SaveMetadataJsonSidecar, v.DownloadThumbnail,
                v.SetFileCreationTimeFromMediaPublishDate, v.ThumbnailDiskBudgetMiB, v.ShowQueuePositionNumbers,
                Caption(v.SubtitleDefaults), Sponsors(v.SponsorBlockDefaults));
        }
        if (categories.HasFlag(ProfileCategory.Presets))
        {
            var presets = await new DownloadPresetLibrary(paths).ReadAsync(token).ConfigureAwait(false);
            result.Presets = presets.Select(p =>
            {
                var o = p.Options;
                return new Preset(p.Id, PublicLabel(p.Name, p.Id.ToString("N")), o.Quality, o.Container,
                    Caption(o.Subtitles), o.Subtitles is { Enabled: false }, Sponsors(o.SponsorBlock),
                    o.SponsorBlock is { Mode: SponsorBlockMode.Off }, o.StoreMetadata, o.WriteSidecar, o.UsePublishDate, o.IncludeThumbnail);
            }).ToArray();
        }
        if (categories.HasFlag(ProfileCategory.Queue))
        {
            var service = new QueuePersistenceService(paths, log);
            var entries = await service.LoadAsync(token).ConfigureAwait(false);
            Require(!service.LoadFailed);
            var rows = new List<Queued>();
            foreach (var item in entries)
            {
                token.ThrowIfCancellationRequested();
                result.Active |= item.Status is DownloadStatus.Waiting or DownloadStatus.DownloadingVideo or
                    DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing ||
                    item.LiveSession is not null || item.FailureMessageKey == "OutputOptions.InvalidJournal";
                var url = PublicUrl(item.SourceUrl);
                if (url.Length == 0 || item.PlaylistJoin is not null || item.LocalJsonSource || item.LiveSession is not null)
                { result.Excluded++; result.SkippedQueue++; continue; }
                var info = new Media(item.Id, url, IdText(item.VideoId), PublicLabel(item.Title, ""), PublicLabel(item.Channel, ""),
                    item.QualityPresetId, item.PlaylistImportId, IdText(item.PlaylistId), PublicLabel(item.PlaylistTitle, ""),
                    item.PlaylistIndex, Range(item.RequestedRange));
                rows.Add(new(info, item.AddedAt, item.Status == DownloadStatus.Completed ? item.CompletedAt ?? item.AddedAt : null,
                    item.PreferredVideoContainer, item.Priority, MediaPath(item.FinalFile), item.OutputOptions));
            }
            result.Queue = [.. rows];
        }
        if (categories.HasFlag(ProfileCategory.History))
        {
            var service = new HistoryService(paths, log);
            await service.LoadAsync(token).ConfigureAwait(false);
            Require(!service.LoadFailed);
            result.History = service.OrderedForRead(token).Select(h =>
            {
                token.ThrowIfCancellationRequested();
                var info = new Media(h.QueueItemId, PublicUrl(h.SourceUrl), IdText(h.VideoId), PublicLabel(h.Title, ""),
                    PublicLabel(h.Channel, ""), PublicLabel(h.Quality, ""), h.PlaylistImportId, IdText(h.PlaylistId),
                    PublicLabel(h.PlaylistTitle, ""), h.PlaylistIndex, Range(h.RequestedRange));
                return new Past(info, h.CompletedAt, MediaPath(h.FinalPath), h.WasLiveRecording, h.LivePartIndex, h.WasPartial,
                    h.DurationSeconds, h.FileSizeBytes, IsDigest(h.FileSha256?.ToUpperInvariant()) ? h.FileSha256!.ToUpperInvariant() : null,
                    h.QualityPresetId is { } preset && IsQuality(preset) ? preset : null);
            }).ToArray();
        }
        if (categories.HasFlag(ProfileCategory.Live))
        {
            var service = new LiveSessionPersistenceService(paths, log);
            var entries = await service.LoadAsync(token).ConfigureAwait(false);
            Require(!service.LoadFailed);
            var rows = new List<Recording>();
            foreach (var item in entries)
            {
                token.ThrowIfCancellationRequested();
                result.Active |= item.IsActive || item.StatusMessageKey == LivePartPublication.Publishing;
                var url = PublicUrl(item.SourceUrl);
                if (url.Length == 0) { result.Excluded++; result.SkippedLive++; continue; }
                rows.Add(new(item.Id, url, IdText(item.MediaId), PublicLabel(item.Title, ""), PublicLabel(item.Channel, ""),
                    item.QualityPresetId, item.Container, item.CreatedAt, item.RecordedDuration,
                    item.State == LiveSessionState.Completed, item.PartIndex));
            }
            result.Live = [.. rows];
        }
        if (categories.HasFlag(ProfileCategory.Batch))
        {
            var folder = StorePath(paths, ProfileCategory.Batch);
            var service = new BatchSessionStore(folder);
            var groups = new List<BatchGroup>();
            foreach (var id in BatchIds(folder))
            {
                token.ThrowIfCancellationRequested();
                var session = await service.LoadAsync(id, token).ConfigureAwait(false);
                var rows = new List<BatchRow>();
                foreach (var entry in session.Snapshot())
                {
                    var url = PublicUrl(entry.Url);
                    if (url.Length == 0) { result.Excluded++; result.SkippedBatch++; continue; }
                    // Batch reconciliation also uses the stable entry ID if an
                    // interrupted hand-off has not persisted QueueItemId yet.
                    Guid? linked = entry.QueueItemId ?? (entry.AdmissionPending || entry.ErrorKey == "Batch.Error.QueueMissing"
                        ? entry.Id : null);
                    rows.Add(new(entry.Id, url, PublicLabel(entry.Title, ""), entry.Quality,
                        entry.Container, Range(entry.Range), linked, entry.Status == BatchEntryStatus.Completed));
                }
                groups.Add(new(session.Id, PublicLabel(session.ListName, "Batch"), session.CreatedAt, session.DefaultQuality,
                    session.DefaultContainer, [.. rows]));
            }
            result.Batch = [.. groups];
        }
        if (categories.HasFlag(ProfileCategory.Lists))
        {
            var document = await SavedListService.ReadDocumentAsync(paths, token).ConfigureAwait(false);
            result.Lists = ProjectLists(document, categories);
        }
        Observe?.Invoke("Captured");
        Require(before == Fingerprint(paths, categories, token));
        result.Active |= IsBusy;
        return result;
    }

    private static SavedListDocument ProjectLists(SavedListDocument document, ProfileCategory categories)
    {
        var clean = SavedListService.ValidateImport(document);
        foreach (var source in clean.Sources)
        {
            var identifier = source.Url.Split('=', '/').Last(part => part != "videos");
            Require(!Sensitive().IsMatch(identifier) && source.Seen.All(id => !Sensitive().IsMatch(id)) &&
                source.Returned.All(id => !Sensitive().IsMatch(id)) &&
                (source.Current ?? []).All(item => !Sensitive().IsMatch(item.MediaId)) &&
                (source.Previous ?? []).All(item => !Sensitive().IsMatch(item.MediaId)));
        }
        return categories.HasFlag(ProfileCategory.Watches) ? clean :
            new(1, clean.Sources.Select(s => s with { Options = new() }).ToArray());
    }

    private static IEnumerable<Guid> BatchIds(string root)
    {
        if (OrganizerPathSafety.CheckAncestors(root, true) is null) yield break;
        foreach (var directory in Directory.EnumerateFileSystemEntries(root).Take(4097).Order(StringComparer.Ordinal))
        {
            Require(Guid.TryParseExact(Path.GetFileName(directory), "N", out var id) && id != Guid.Empty &&
                OrganizerPathSafety.CheckAncestors(directory, true) is not null);
            yield return id;
        }
    }

    private static string Fingerprint(AppPaths profile, ProfileCategory scope, CancellationToken token) =>
        Hash(string.Join('|', Stores.Where(c => scope.HasFlag(c)).Select(c => $"{c}={Stamp(profile, c, token)}")));

    private static string? Stamp(AppPaths profile, ProfileCategory store, CancellationToken token)
    {
        var path = StorePath(profile, store);
        if (OrganizerPathSafety.CheckAncestors(path) is null) return null;
        if (store != ProfileCategory.Batch) return DigestFile(path, token);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int sessions = 0, files = 0;
        foreach (var id in BatchIds(path))
        {
            Require(++sessions <= 4096);
            digest.AppendData(id.ToByteArray());
            var folder = Path.Combine(path, id.ToString("N"));
            foreach (var file in Directory.EnumerateFileSystemEntries(folder).Take(250001).Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                Require(++files <= 250000 && (name is "session.json" or "entries.jsonl" or "updates.jsonl" ||
                    Path.GetExtension(name) == ".json" && Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out _)));
                digest.AppendData(Encoding.UTF8.GetBytes(name + ":" + DigestFile(file, token)));
            }
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    private static string DigestFile(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false, share: FileShare.Read | FileShare.Delete);
        Require(ToolCleanupFile.HasSingleLink(handle) && RandomAccess.GetLength(handle) <= 512L * 1024 * 1024);
        using var stream = new FileStream(handle, FileAccess.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
