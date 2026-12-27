using ModernTubeDownloader.Core.YtDlp;
using System.Collections.Concurrent;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Models;

public sealed class PlaylistSelection
{
    private readonly bool[] selected;
    private readonly bool[] admitted;
    // Two concurrent inspectors and the UI update the same counters and filtered preview.
    private readonly object gate = new();
    private readonly ConcurrentDictionary<int, PlaylistFormatCheck> checks = new();
    private int checking;
    private int remainingChecks;
    private int admissibleCount;
    private ScopeIndex? scope;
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
        admitted = new bool[selected.Length];
        for (var index = 0; index < selected.Length; index++)
        {
            if (!playlist.Entries[index].IsAvailable) continue;
            AvailableCount++;
            selected[index] = !isSearch;
            admitted[index] = !isSearch && !requireChecks;
        }
        remainingChecks = AvailableCount;
        SelectedCount = isSearch ? 0 : AvailableCount;
        admissibleCount = requireChecks ? 0 : SelectedCount;
    }

    public PlaylistMetadata Playlist { get; }
    internal Guid ImportId { get; } = Guid.NewGuid();
    internal bool RequiresChecks { get; }
    internal bool IsSearch { get; }
    internal bool IsChecking => Volatile.Read(ref checking) != 0;
    internal int AvailableCount { get; }
    internal int AdmissibleCount { get { lock (gate) return admissibleCount; } }
    internal bool HasNextChecks { get { lock (gate) return (scope?.PendingChecks ?? remainingChecks) > 0; } }
    internal bool InCheckScope(int ordinal) { lock (gate) return scope?.Includes(ordinal) ?? true; }
    internal PlaylistFormatCheck CheckAt(int ordinal) => checks.GetValueOrDefault(ordinal) ?? Unchecked;
    private static readonly PlaylistFormatCheck Unchecked = new(PlaylistCheckState.Unchecked);
    internal IEnumerable<int> SelectedOrdinals => Enumerable.Range(0, selected.Length).Where(IsSelected);
    internal bool SkipsArchive => skipIds is { Count: > 0 };
    internal void SetArchiveExclusions(HashSet<string>? ids)
    {
        lock (gate)
        {
            if (skipIds is null && ids is null) return;
            skipIds = ids;
            RecountAdmissions();
        }
    }

    internal bool CanAdmit(int ordinal)
    {
        var entry = Playlist.Entries[ordinal];
        var check = CheckAt(ordinal);
        return entry.IsAvailable && !check.KnownNoFormats && (!RequiresChecks || check.State == PlaylistCheckState.Ready) &&
            !(skipIds?.Contains(entry.Id) == true && LocalVodSearch.IsYoutubeUrl(entry.SourceUrl, entry.Id)) &&
            (!IsSearch || LocalVodSearch.IsYoutubeUrl(entry.SourceUrl, entry.Id));
    }

    private static bool Pending(PlaylistCheckState state) => state is PlaylistCheckState.Unchecked or PlaylistCheckState.Cancelled;
    internal int[] NextCheckBatch() => Enumerable.Range(0, selected.Length)
        .Where(index => InCheckScope(index) && Playlist.Entries[index].IsAvailable && Pending(CheckAt(index).State)).Take(CheckBatchSize).ToArray();

    private void SetCheck(int ordinal, PlaylistFormatCheck next)
    {
        lock (gate)
        {
            var delta = (Pending(next.State) ? 1 : 0) - (Pending(CheckAt(ordinal).State) ? 1 : 0);
            remainingChecks += delta;
            if (scope is not null && scope.Includes(ordinal)) scope.PendingChecks += delta;
            checks[ordinal] = next;
            UpdateAdmission(ordinal);
        }
    }

    private void UpdateAdmission(int index)
    {
        var include = selected[index] && CanAdmit(index);
        if (include == admitted[index]) return;
        admitted[index] = include;
        admissibleCount += include ? 1 : -1;
        scope?.Update(index, include);
        preview = null;
    }

    private void RecountAdmissions()
    {
        admissibleCount = 0;
        for (var index = 0; index < selected.Length; index++)
        {
            admitted[index] = selected[index] && CanAdmit(index);
            if (admitted[index]) admissibleCount++;
        }
        scope?.Rebuild(admitted);
        preview = null;
    }

    internal async Task CheckEntriesAsync(IEnumerable<int> ordinals,
        Func<PlaylistEntry, CancellationToken, Task<PlaylistFormatCheck>> inspect, IProgress<int>? progress, CancellationToken token)
    {
        if (IsSearch || Interlocked.CompareExchange(ref checking, 1, 0) != 0)
            throw new InvalidOperationException("Playlist.CheckBusy");
        var completed = 0;
        try
        {
            var scope = ordinals.Distinct().Order().ToArray();
            if (scope.Any(index => index < 0 || index >= selected.Length || !InCheckScope(index) || !Playlist.Entries[index].IsAvailable))
                throw new ArgumentException("Discovery.Identity");
            foreach (var batch in scope.Chunk(CheckBatchSize))
                await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token },
                    async (ordinal, cancellation) =>
                    {
                        var before = CheckAt(ordinal);
                        SetCheck(ordinal, before with { State = PlaylistCheckState.Checking });
                        try
                        {
                            var result = await inspect(Playlist.Entries[ordinal], cancellation).ConfigureAwait(false);
                            cancellation.ThrowIfCancellationRequested();
                            if (before.KnownNoFormats && result.State != PlaylistCheckState.Ready)
                                result = result with { KnownNoFormats = true, Details = result.Details ?? before.Details };
                            SetCheck(ordinal, result);
                        }
                        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                        {
                            SetCheck(ordinal, before with { State = PlaylistCheckState.Cancelled });
                            throw;
                        }
                        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or TimeoutException)
                        {
                            SetCheck(ordinal, before with { State = PlaylistCheckState.Failed, MessageKey = "Analysis.Incomplete" });
                        }
                        progress?.Report(Interlocked.Increment(ref completed));
                    }).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref checking, 0);
        }
    }
    public int SelectedCount { get; private set; }
    public bool IsSelected(int index) => selected[index];

    public void Set(int index, bool value)
    {
        if (index < 0 || index >= selected.Length) throw new ArgumentOutOfRangeException(nameof(index));
        lock (gate)
        {
            var availableSelection = value && Playlist.Entries[index].IsAvailable;
            if (selected[index] == availableSelection) return;
            selected[index] = availableSelection;
            SelectedCount += availableSelection ? 1 : -1;
            UpdateAdmission(index);
        }
    }

    public void SelectAll()
    {
        lock (gate)
        {
            for (var index = 0; index < selected.Length; index++)
                selected[index] = Playlist.Entries[index].IsAvailable;
            SelectedCount = AvailableCount;
            RecountAdmissions();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            Array.Clear(selected);
            Array.Clear(admitted);
            SelectedCount = admissibleCount = 0;
            scope?.Rebuild(admitted);
            preview = null;
        }
    }

    internal PlaylistSelectionResult Preview(YtDlpSelectionIntent intent)
    {
        lock (gate)
        {
            if (preview is { } cached && cached.Policy == intent) return cached.Result;
            var computed = scope is { } index && index.Policy == intent
                ? index.Snapshot(admitted)
                : YtDlpSelectionPolicy.Evaluate(Playlist.Entries, intent, Playlist.IsPartial, SelectedOrdinals.Where(CanAdmit).ToHashSet());
            preview = (intent, computed);
            return computed;
        }
    }

    internal (int Accepted, int Unknown, bool Partial)? ScopeSummary
    {
        get { lock (gate) return scope?.Summary; }
    }

    internal SelectionDisposition? ScopeAt(int ordinal)
    {
        lock (gate) return scope?.OutcomeAt(ordinal, admitted[ordinal]);
    }

    internal Task PrepareScopeAsync(YtDlpSelectionIntent? intent, CancellationToken token)
    {
        lock (gate)
        {
            if (scope?.Policy == intent) return Task.CompletedTask;
            scope = null;
            preview = null;
        }
        if (intent is null) return Task.CompletedTask;
        return Task.Run(() =>
        {
            var index = new ScopeIndex(Playlist, intent, token);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                // Include changes made while immutable filter facts were being computed.
                index.Rebuild(admitted);
                index.PendingChecks -= checks.Count(pair => index.Includes(pair.Key) && !Pending(pair.Value.State));
                token.ThrowIfCancellationRequested();
                scope = index;
                preview = null;
            }
        }, token);
    }

    // Leaves are in policy order (including reversed ranges or one shuffle for this preview).
    // Each parent counts only the prefix through its first break. Changing a single admission
    // touches one path to the root, even when it moves the break or maximum-download boundary.
    private sealed class ScopeIndex
    {
        private readonly record struct Prefix(int Accepted, int Unknown, int? Stop)
        {
            public static Prefix Combine(Prefix left, Prefix right) => left.Stop.HasValue ? left :
                new(left.Accepted + right.Accepted, left.Unknown + right.Unknown, right.Stop);
        }

        private readonly int[] order;
        private readonly (int Rank, SelectionDisposition Outcome, Prefix Counts)[] facts;
        private readonly Prefix[] tree;
        private readonly int firstLeaf = 1;
        private readonly bool partial;
        private int lastRank;
        private SelectionDisposition tail;
        public YtDlpSelectionIntent Policy { get; }
        public int PendingChecks { get; set; }
        public bool Includes(int index) => facts[index].Outcome is not (SelectionDisposition.OutsideScope or SelectionDisposition.Unavailable);
        public (int Accepted, int Unknown, bool Partial) Summary { get; private set; }

        public ScopeIndex(PlaylistMetadata playlist, YtDlpSelectionIntent policy, CancellationToken token)
        {
            Policy = policy;
            var plan = YtDlpSelectionPolicy.Prepare(playlist.EntryCount, policy, playlist.IsPartial);
            order = plan.Order;
            partial = plan.Partial;
            facts = new (int, SelectionDisposition, Prefix)[playlist.EntryCount];
            for (var rank = 0; rank < order.Length; rank++)
            {
                if ((rank & 255) == 0) token.ThrowIfCancellationRequested();
                var ordinal = order[rank];
                var (outcome, stops) = plan.Inspect(playlist.Entries[ordinal]);
                if (outcome != SelectionDisposition.Unavailable) PendingChecks++;
                facts[ordinal] = (rank, outcome, new(outcome == SelectionDisposition.Accepted ? 1 : 0,
                    outcome == SelectionDisposition.Unknown ? 1 : 0, stops ? rank : null));
            }
            while (firstLeaf < order.Length) firstLeaf *= 2;
            tree = new Prefix[firstLeaf * 2];
        }

        public void Rebuild(bool[] admitted)
        {
            for (var i = 0; i < order.Length; i++)
                tree[firstLeaf + i] = admitted[order[i]] ? facts[order[i]].Counts : default;
            for (var node = firstLeaf - 1; node > 0; node--) Combine(node);
            RefreshBoundary();
        }

        public void Update(int ordinal, bool include)
        {
            var fact = facts[ordinal];
            if (fact.Outcome == SelectionDisposition.OutsideScope) return;
            var leaf = firstLeaf + fact.Rank;
            tree[leaf] = include ? fact.Counts : default;
            for (var node = leaf / 2; node > 0; node /= 2) Combine(node);
            RefreshBoundary();
        }

        private void Combine(int node) => tree[node] = Prefix.Combine(tree[node * 2], tree[node * 2 + 1]);

        private void RefreshBoundary()
        {
            var total = tree[1];
            if (Policy.MaxAccepted is not int limit || total.Accepted < limit)
            {
                lastRank = total.Stop ?? order.Length;
                tail = total.Stop.HasValue ? SelectionDisposition.Break : SelectionDisposition.OutsideScope;
                Summary = (total.Accepted, total.Unknown, partial);
                return;
            }

            // Find the last permitted acceptance and count only unknowns preceding it.
            var needed = limit;
            var unknown = 0;
            var current = 1;
            while (current < firstLeaf)
            {
                current *= 2;
                if (tree[current].Accepted >= needed) continue;
                needed -= tree[current].Accepted;
                unknown += tree[current].Unknown;
                current++;
            }
            lastRank = current - firstLeaf;
            tail = SelectionDisposition.Limit;
            Summary = (limit, unknown, partial);
        }

        public SelectionDisposition OutcomeAt(int ordinal, bool include)
        {
            var fact = facts[ordinal];
            if (!include || fact.Outcome == SelectionDisposition.OutsideScope) return SelectionDisposition.OutsideScope;
            return fact.Rank <= lastRank ? fact.Outcome : tail;
        }

        public PlaylistSelectionResult Snapshot(bool[] admitted)
        {
            var outcomes = new SelectionDisposition[admitted.Length];
            var accepted = new List<int>(Summary.Accepted);
            foreach (var ordinal in order)
            {
                outcomes[ordinal] = OutcomeAt(ordinal, admitted[ordinal]);
                if (outcomes[ordinal] == SelectionDisposition.Accepted) accepted.Add(ordinal);
            }
            return new(accepted, outcomes, partial, tail == SelectionDisposition.Break);
        }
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
