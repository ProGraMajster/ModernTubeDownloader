using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Models;

public sealed class PlaylistSelection
{
    private readonly bool[] selected;
    private (YtDlpSelectionIntent Policy, PlaylistSelectionResult Result)? preview;

    public PlaylistSelection(PlaylistMetadata playlist)
    {
        Playlist = playlist;
        selected = new bool[playlist.Entries.Count];
        SelectAll();
    }

    public PlaylistMetadata Playlist { get; }
    public int SelectedCount { get; private set; }
    public bool IsSelected(int index) => selected[index];

    public void Set(int index, bool value)
    {
        if (index < 0 || index >= selected.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var availableSelection = value && Playlist.Entries[index].IsAvailable;
        if (selected[index] == availableSelection) return;
        selected[index] = availableSelection;
        preview = null;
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
    }

    internal PlaylistSelectionResult Preview(YtDlpSelectionIntent intent)
    {
        if (preview is { } cached && cached.Policy == intent) return cached.Result;
        var chosen = Enumerable.Range(0, selected.Length).Where(index => selected[index]).ToHashSet();
        var computed = YtDlpSelectionPolicy.Evaluate(Playlist.Entries, intent, Playlist.IsPartial, chosen);
        preview = (intent, computed);
        return computed;
    }

    internal async Task<PlaylistSelectionResult> GetPreviewAsync(YtDlpSelectionIntent intent, CancellationToken token)
    {
        if (preview is { } cached && cached.Policy == intent) return cached.Result;
        var chosen = Enumerable.Range(0, selected.Length).Where(index => selected[index]).ToHashSet();
        var result = await Task.Run(() => YtDlpSelectionPolicy.Evaluate(Playlist.Entries, intent, Playlist.IsPartial, chosen, token), token);
        token.ThrowIfCancellationRequested();
        preview = (intent, result);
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
        requestedRange ??= MediaTimeRange.Full;
        var selectedEntries = scope is null ? Playlist.Entries.Select((entry, ordinal) => (entry, ordinal))
            .Where(pair => selected[pair.ordinal] && pair.entry.IsAvailable)
            .OrderBy(pair => pair.entry.PlaylistIndex).ThenBy(pair => pair.ordinal).ToArray()
            : Preview(scope).Accepted.Select(ordinal => (entry: Playlist.Entries[ordinal], ordinal)).ToArray();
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
                PlaylistId = string.IsNullOrWhiteSpace(Playlist.Id) ? Playlist.SourceUrl : Playlist.Id,
                PlaylistTitle = Playlist.Title,
                PlaylistIndex = pair.entry.PlaylistIndex,
                SelectionScopeId = scopeId, SelectionErrorLimit = errorLimit, SelectionStopOnArchive = stopOnArchive
                // Flat playlist entries have no formats. The existing FormatSelector runs
                // after each entry is fully analyzed by the ordinary queue worker.
            }).ToArray();
    }
}
