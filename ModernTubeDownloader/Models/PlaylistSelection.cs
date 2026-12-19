using ModernTubeDownloader.Core.YtDlp;
using System.Collections.Concurrent;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Models;

public sealed class PlaylistSelection
{
    private readonly bool[] selected;
    private readonly ConcurrentDictionary<int, PlaylistFormatCheck> checks = new();
    private int checking;
    private int revision;
    private HashSet<string>? skipIds;
    internal const int CheckBatchSize = 20;
    private (YtDlpSelectionIntent Policy, PlaylistSelectionResult Result)? preview;

    public PlaylistSelection(PlaylistMetadata playlist) : this(playlist, false, false) { }

    internal PlaylistSelection(PlaylistMetadata playlist, bool requireChecks, bool isSearch)
    {
        Playlist = playlist;
        RequiresChecks = requireChecks;
        IsSearch = isSearch;
        selected = new bool[playlist.Entries.Count];
        if (!isSearch) SelectAll();
    }

    public PlaylistMetadata Playlist { get; }
    internal Guid ImportId { get; } = Guid.NewGuid();
    internal bool RequiresChecks { get; }
    internal bool IsSearch { get; }
    internal bool IsChecking => Volatile.Read(ref checking) != 0;
    internal PlaylistFormatCheck CheckAt(int ordinal) => checks.GetValueOrDefault(ordinal) ?? Unchecked;
    private static readonly PlaylistFormatCheck Unchecked = new(PlaylistCheckState.Unchecked);
    internal IEnumerable<int> SelectedOrdinals => Enumerable.Range(0, selected.Length).Where(IsSelected);
    internal bool SkipsArchive => skipIds is { Count: > 0 };
    internal void SetArchiveExclusions(HashSet<string>? ids)
    {
        skipIds = ids;
        preview = null;
        Interlocked.Increment(ref revision);
    }

    internal bool CanAdmit(int ordinal) => Playlist.Entries[ordinal].IsAvailable &&
        !(skipIds?.Contains(Playlist.Entries[ordinal].Id) == true &&
            LocalVodSearch.IsYoutubeUrl(Playlist.Entries[ordinal].SourceUrl, Playlist.Entries[ordinal].Id)) &&
        !CheckAt(ordinal).KnownNoFormats && (!RequiresChecks || CheckAt(ordinal).State == PlaylistCheckState.Ready) &&
        (!IsSearch || LocalVodSearch.IsYoutubeUrl(Playlist.Entries[ordinal].SourceUrl, Playlist.Entries[ordinal].Id));
    internal int[] NextCheckBatch() => Enumerable.Range(0, selected.Length)
        .Where(index => Playlist.Entries[index].IsAvailable &&
            CheckAt(index).State is PlaylistCheckState.Unchecked or PlaylistCheckState.Cancelled).Take(CheckBatchSize).ToArray();

    internal async Task CheckEntriesAsync(IEnumerable<int> ordinals,
        Func<PlaylistEntry, CancellationToken, Task<PlaylistFormatCheck>> inspect, IProgress<int>? progress, CancellationToken token)
    {
        if (IsSearch || Interlocked.CompareExchange(ref checking, 1, 0) != 0)
            throw new InvalidOperationException("Playlist.CheckBusy");
        var completed = 0;
        try
        {
            var scope = ordinals.Distinct().Order().ToArray();
            if (scope.Any(index => index < 0 || index >= selected.Length || !Playlist.Entries[index].IsAvailable))
                throw new ArgumentException("Discovery.Identity");
            foreach (var batch in scope.Chunk(CheckBatchSize))
                await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token },
                    async (ordinal, cancellation) =>
                    {
                        var before = CheckAt(ordinal);
                        checks[ordinal] = before with { State = PlaylistCheckState.Checking };
                        try
                        {
                            var result = await inspect(Playlist.Entries[ordinal], cancellation).ConfigureAwait(false);
                            cancellation.ThrowIfCancellationRequested();
                            if (before.KnownNoFormats && result.State != PlaylistCheckState.Ready)
                                result = result with { KnownNoFormats = true, Details = result.Details ?? before.Details };
                            checks[ordinal] = result;
                        }
                        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                        {
                            checks[ordinal] = before with { State = PlaylistCheckState.Cancelled };
                            throw;
                        }
                        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or TimeoutException)
                        {
                            checks[ordinal] = before with { State = PlaylistCheckState.Failed, MessageKey = "Analysis.Incomplete" };
                        }
                        progress?.Report(Interlocked.Increment(ref completed));
                    }).ConfigureAwait(false);
        }
        finally
        {
            preview = null;
            Interlocked.Increment(ref revision);
            Volatile.Write(ref checking, 0);
        }
    }
    public int SelectedCount { get; private set; }
    public bool IsSelected(int index) => selected[index];

    public void Set(int index, bool value)
    {
        if (index < 0 || index >= selected.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var availableSelection = value && Playlist.Entries[index].IsAvailable;
        if (selected[index] == availableSelection) return;
        selected[index] = availableSelection;
        preview = null;
        Interlocked.Increment(ref revision);
        SelectedCount += availableSelection ? 1 : -1;
    }

    public void SelectAll()
    {
        for (var index = 0; index < selected.Length; index++)
            Set(index, true);
    }

    public void Clear()
    {
        Array.Clear(selected);
        SelectedCount = 0;
        preview = null;
        Interlocked.Increment(ref revision);
    }

    internal PlaylistSelectionResult Preview(YtDlpSelectionIntent intent)
    {
        if (preview is { } cached && cached.Policy == intent) return cached.Result;
        var chosen = SelectedOrdinals.Where(CanAdmit).ToHashSet();
        var computed = YtDlpSelectionPolicy.Evaluate(Playlist.Entries, intent, Playlist.IsPartial, chosen);
        preview = (intent, computed);
        return computed;
    }

    internal async Task<PlaylistSelectionResult> GetPreviewAsync(YtDlpSelectionIntent intent, CancellationToken token)
    {
        if (preview is { } cached && cached.Policy == intent) return cached.Result;
        var generation = Volatile.Read(ref revision);
        var chosen = SelectedOrdinals.Where(CanAdmit).ToHashSet();
        var result = await Task.Run(() => YtDlpSelectionPolicy.Evaluate(Playlist.Entries, intent, Playlist.IsPartial, chosen, token), token);
        token.ThrowIfCancellationRequested();
        if (Volatile.Read(ref revision) == generation) preview = (intent, result);
        return result;
    }

    public IReadOnlyList<DownloadQueueItem> CreateQueueItems(
        QualityPreset preset,
        PreferredVideoContainer preferredVideoContainer = PreferredVideoContainer.Auto,
        MediaTimeRange? requestedRange = null,
        SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null, YtDlpSelectionIntent? scope = null, bool stopOnArchive = false)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (IsChecking) throw new InvalidOperationException("Playlist.CheckBusy");
        requestedRange ??= MediaTimeRange.Full;
        if (IsSearch) scope = null;
        var selectedEntries = scope is null ? Playlist.Entries.Select((entry, ordinal) => (entry, ordinal))
            .Where(pair => selected[pair.ordinal] && CanAdmit(pair.ordinal))
            .OrderBy(pair => pair.entry.PlaylistIndex).ThenBy(pair => pair.ordinal).ToArray()
            : Preview(scope).Accepted.Where(CanAdmit).Select(ordinal => (entry: Playlist.Entries[ordinal], ordinal)).ToArray();
        if (selectedEntries.Any(pair => requestedRange.Validate(pair.entry.DurationSeconds) is not null))
            throw new ArgumentException("The requested range exceeds at least one selected playlist entry.", nameof(requestedRange));
        var errorLimit = scope?.AbortOnError == true ? 1 : scope?.StopAfterErrors;
        Guid? scopeId = errorLimit is not null || stopOnArchive ? Guid.NewGuid() : null;
        return selectedEntries
            .Select(pair => new DownloadQueueItem
            {
                VideoId = string.IsNullOrWhiteSpace(pair.entry.Id) ? pair.entry.SourceUrl : pair.entry.Id,
                Title = pair.entry.Title,
                SourceUrl = pair.entry.SourceUrl,
                Channel = pair.entry.Channel ?? Playlist.Channel ?? string.Empty,
                DurationSeconds = pair.entry.DurationSeconds,
                ThumbnailUrl = pair.entry.ThumbnailUrl,
                QualityPresetId = preset.Id,
                PreferredVideoContainer = preferredVideoContainer,
                RequestedRange = requestedRange,
                SubtitleOptions = subtitles?.Copy() ?? new(),
                SponsorBlockOptions = sponsorBlock?.Copy() ?? new(),
                ExpectedYoutubeMediaId = IsSearch ? pair.entry.Id : null,
                PlaylistId = IsSearch ? null : string.IsNullOrWhiteSpace(Playlist.Id) ? Playlist.SourceUrl : Playlist.Id,
                PlaylistTitle = IsSearch ? null : Playlist.Title,
                PlaylistIndex = IsSearch ? null : pair.entry.PlaylistIndex,
                PlaylistImportId = IsSearch || Playlist.IsMultiVideo ? null : ImportId,
                SelectionScopeId = scopeId, SelectionErrorLimit = errorLimit, SelectionStopOnArchive = stopOnArchive
                // Flat playlist entries have no formats. The existing FormatSelector runs
                // after each entry is fully analyzed by the ordinary queue worker.
            }).ToArray();
    }
}
