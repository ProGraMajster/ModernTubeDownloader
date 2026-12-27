using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class SavedListService
{
    internal Task<SavedListReview> ReviewAsync(Guid id, CancellationToken token = default) => Task.Run(async () =>
    {
        using var hold = await EnterAsync(token).ConfigureAwait(false);
        var source = Find(await ReadDocumentAsync(paths, token).ConfigureAwait(false), id);
        return await ReviewCoreAsync(source, token).ConfigureAwait(false);
    }, token);

    private async Task<SavedListReview> ReviewCoreAsync(SavedListSource source, CancellationToken token)
    {
        var current = source.Current ?? [];
        var previous = source.Previous ?? [];
        var ids = current.Concat(previous).Select(item => item.MediaId).ToHashSet(StringComparer.Ordinal);
        var local = await LocalAsync(source.Options.Archive, ids, token).ConfigureAwait(false);
        var old = previous.Index().ToLookup(pair => pair.Item.MediaId, StringComparer.Ordinal);
        var counts = current.CountBy(item => item.MediaId).ToDictionary();
        var returned = source.Returned.ToHashSet(StringComparer.Ordinal);
        var seen = source.Seen.ToHashSet(StringComparer.Ordinal);
        var occurrence = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<SavedListRow>(current.Length);
        foreach (var (index, item) in current.Index())
        {
            token.ThrowIfCancellationRequested();
            var id = item.MediaId;
            var nth = occurrence[id] = occurrence.GetValueOrDefault(id) + 1;
            var matches = old[id];
            var prior = matches.ElementAtOrDefault(nth - 1);
            var change = item.Unavailable ? SavedListChange.Unavailable : SavedListChange.None;
            if (matches.Count() > 1 || counts[id] > 1 || !seen.Contains(id)) change |= SavedListChange.Ambiguous;
            if (prior.Item is not null)
            {
                if (prior.Index != index) change |= SavedListChange.Moved;
                if (prior.Item.Title != item.Title) change |= SavedListChange.Renamed;
                if (prior.Item.Unavailable && !item.Unavailable) change |= SavedListChange.Returned;
            }
            else if (source.Previous is not null)
                change |= returned.Contains(id) ? SavedListChange.Returned : SavedListChange.Added;
            rows.Add(new(index + 1, item.Title, id, nth, prior.Item is null ? null : prior.Index + 1,
                change, local.GetValueOrDefault(id)));
        }
        occurrence.Clear();
        foreach (var (index, item) in previous.Index())
        {
            var id = item.MediaId;
            var nth = occurrence[id] = occurrence.GetValueOrDefault(id) + 1;
            if (nth <= counts.GetValueOrDefault(id)) continue;
            var change = SavedListChange.Removed;
            if (old[id].Count() > 1) change |= SavedListChange.Ambiguous;
            rows.Add(new(index + 1, item.Title, id, nth, index + 1, change, local.GetValueOrDefault(id)));
        }
        SavedListApproval? approval = null;
        try { approval = Describe(source, source.Options, await ResolveAsync(source.Options, token).ConfigureAwait(false)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        { /* A missing preset/destination must not hide the review, but cannot authorize a handoff. */ }
        return new(source, rows.AsReadOnly()) { Approval = approval };
    }

    private async Task<Dictionary<string, SavedListLocal>> LocalAsync(string archive, HashSet<string> ids, CancellationToken token)
    {
        var state = new Dictionary<string, SavedListLocal>(StringComparer.Ordinal);
        void Mark(string id, SavedListLocal flag) => state[id] = state.GetValueOrDefault(id) | flag;
        if (queue.IsReadOnly || history.LoadFailed)
            return ids.ToDictionary(id => id, _ => SavedListLocal.Unconfirmed);
        foreach (var id in await archives.FindYoutubeIdsAsync(archive, ids, token).ConfigureAwait(false))
            Mark(id, SavedListLocal.Archived);
        var known = new HashSet<Guid>();
        foreach (var entry in history.OrderedForRead(token))
        {
            token.ThrowIfCancellationRequested();
            if (!TryMatch(entry.SourceUrl, entry.VideoId, out var id)) continue;
            known.Add(entry.QueueItemId);
            Mark(id, SavedListLocal.History);
            Mark(id, HistoryRelinkIntent.Eligible(entry) && !entry.IsPlaylistJoin
                ? await EvidenceAsync(entry.FinalPath, entry.FileSizeBytes, entry.FileSha256, token).ConfigureAwait(false)
                : SavedListLocal.Unconfirmed);
        }
        foreach (var job in queue.Snapshot())
        {
            token.ThrowIfCancellationRequested();
            if (job.Status is DownloadStatus.Cancelled or DownloadStatus.Failed || !TryMatch(job.SourceUrl, job.VideoId, out var id)) continue;
            if (job.Status != DownloadStatus.Completed) Mark(id, SavedListLocal.Queued);
            else if (!known.Contains(job.Id))
                Mark(id, await EvidenceAsync(job.FinalFile, null, null, token).ConfigureAwait(false));
        }
        return state;

        bool TryMatch(string url, string id, out string match)
        {
            match = "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out _)) return false;
            var identity = BatchImportParser.Identity(url);
            const string prefix = "youtube:video:";
            if (!identity.StartsWith(prefix, StringComparison.Ordinal)) return false;
            match = identity[prefix.Length..];
            if (!ids.Contains(match)) return false;
            if (match == id) return true;
            Mark(match, SavedListLocal.Unconfirmed);
            return false;
        }
    }

    private static async Task<SavedListLocal> EvidenceAsync(string? path, long? size, string? digest, CancellationToken token)
    {
        if (string.IsNullOrEmpty(path)) return SavedListLocal.Unconfirmed;
        var state = HistoryLocationAudit.Check(path);
        if (state == HistoryLocationStatus.Missing) return SavedListLocal.Missing;
        if (state != HistoryLocationStatus.Present || size is null && digest is null) return SavedListLocal.Unconfirmed;
        try
        {
            await using var opened = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (opened.Length == 0 || size.HasValue && size != opened.Length) return SavedListLocal.Unconfirmed;
            if (digest is not null && (!HistoryRelinkIntent.IsDigest(digest) ||
                !Convert.ToHexString(await SHA256.HashDataAsync(opened, token).ConfigureAwait(false))
                    .Equals(digest, StringComparison.OrdinalIgnoreCase))) return SavedListLocal.Unconfirmed;
            return SavedListLocal.Present;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return SavedListLocal.Unconfirmed; }
    }

    private async Task<EffectiveDownloadPreset> ResolveAsync(SavedListOptions options, CancellationToken token)
    {
        var preset = options.PresetId is not { } id ? new DownloadPreset(Guid.Empty, "", 1, new()) :
            (await presets.ReadAsync(token).ConfigureAwait(false)).SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidDataException("Preset.Changed");
        var resolved = DownloadPresetLibrary.Resolve(settings.Current, preset, MediaTimeRange.Full);
        if (options.AutoAdd && (resolved.Media is not null || resolved.SponsorBlock.Mode != SponsorBlockMode.Off ||
            resolved.Subtitles.Enabled || settings.Current.LegacyArguments.IsActive || settings.LoadFailed))
            throw new InvalidDataException("Preset.Invalid");
        var media = resolved.Media ?? YtDlpMediaIntent.Default;
        var workflow = media.Workflow ?? new YtDlpWorkflowIntent();
        if (workflow.Archive is { } existing && (existing.Name != options.Archive || existing.Mode != DownloadArchiveMode.SkipExisting))
            throw new InvalidDataException("Archive.Invalid");
        return resolved with
        {
            Media = YtDlpMediaPolicy.Freeze(media with { Workflow = workflow with
            {
                Archive = new(options.Archive, DownloadArchiveMode.SkipExisting),
                Network = options.AutoAdd ? new(WithoutCredentials: true) : workflow.Network
            } })
        };
    }

    private static SavedListApproval Describe(SavedListSource? source, SavedListOptions options, EffectiveDownloadPreset resolved)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Id = source?.Id, Url = source?.Url, resolved,
            options.PresetId, options.Archive, options.AutoLimit });
        return new(resolved.Quality.Id, resolved.Directory, resolved.Container.ToString(), resolved.Name,
            options.Archive, Convert.ToHexString(SHA256.HashData(bytes)), source?.Revision);
    }

    internal async Task<SavedListApproval> PreviewAsync(SavedListOptions options, CancellationToken token = default) =>
        Describe(null, options, await ResolveAsync(options, token).ConfigureAwait(false));

    internal async Task<SavedListApproval> PreviewAsync(Guid id, SavedListOptions options, CancellationToken token = default) =>
        Describe(Find(await ReadDocumentAsync(paths, token).ConfigureAwait(false), id), options,
            await ResolveAsync(options, token).ConfigureAwait(false));

    internal Task<BatchImportSession> PrepareAsync(SavedListReview reviewed, IReadOnlySet<int> positions,
        CancellationToken token = default)
    {
        var selection = positions.ToHashSet();
        return Task.Run(async () =>
        {
            using var hold = await EnterAsync(token).ConfigureAwait(false);
            var source = Find(await ReadDocumentAsync(paths, token).ConfigureAwait(false), reviewed.Source.Id);
            if (selection.Count is < 1 or > 30 || source.Revision != reviewed.Source.Revision ||
                !source.HasBaseline || queue.IsReadOnly || queue.Storage.State.IsBlocked || history.LoadFailed)
                throw new InvalidDataException("Organizer.MissingChanged");
            var preset = await ResolveAsync(source.Options, token).ConfigureAwait(false);
            if (Describe(source, source.Options, preset) != reviewed.Approval) throw new InvalidDataException("Preset.Changed");
            var current = await ReviewCoreAsync(source, token).ConfigureAwait(false);
            var rows = current.Rows.Where(row => row.CanPrepare && selection.Contains(row.Position)).ToArray();
            if (rows.Length != selection.Count || !reviewed.Rows.Where(row => row.CanPrepare && selection.Contains(row.Position)).SequenceEqual(rows))
                throw new InvalidDataException("Organizer.MissingChanged");
            var entries = rows.Select(row =>
            {
                var url = LocalVodSearch.YoutubeUrl(row.MediaId);
                var identity = BatchImportParser.Identity(url);
                var entry = new BatchImportEntry { Url = url, Identity = identity, ExpectedYoutubeMediaId = row.MediaId,
                    Ordinal = row.Position, Source = "YouTube", Title = row.Title, Quality = preset.Quality.Id, Container = preset.Container };
                return new MissingMediaEntry(entry, identity, preset.Quality.Id, preset.Container, false);
            }).ToArray();
            var list = new MissingMediaList(0, $"YouTube-{source.Id:N}.txt", preset.Directory,
                preset.Quality.Id, preset.Container, preset, entries);
            var evidence = new MissingMediaReview(Guid.NewGuid(), source.Revision, preset.Directory, false,
                MissingMediaCoverage.Complete, [list], 0, 0, 0, [], []);
            var prepared = await batch.PrepareOrganizerMissingAsync(new(evidence, [list], false), token).ConfigureAwait(false);
            return prepared.Single();
        }, token);
    }
}
