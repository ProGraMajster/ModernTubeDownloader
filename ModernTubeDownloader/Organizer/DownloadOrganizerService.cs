using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Organizer;

/// <summary>Plans and journals relocation of existing MTD downloads; never downloads or decodes media.</summary>
public sealed partial class DownloadOrganizerService : IDisposable
{
    public const int MaximumScanFiles = 100_000, MaximumPlanEntries = 10_000, PageSize = 40;
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".webm", ".mp3", ".m4a", ".ogg", ".opus", ".flac", ".wav", ".mov", ".avi" };
    private static readonly HashSet<string> CompanionExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".vtt", ".ass", ".lrc", ".jpg", ".jpeg", ".png", ".webp", ".description", ".chapters" };
    private readonly AppPaths paths;
    private readonly HistoryService history;
    private readonly DownloadQueueService queue;
    private readonly SettingsService settings;
    private readonly IAppLogger logger;
    private readonly IOrganizerFaultObserver? observer;
    private readonly Func<string, long?, double?, CancellationToken, Task<MediaVerification>>? probeRelinkMedia;
    private readonly HashSet<string> pendingRefresh = new(OrganizerPathSafety.Comparer);
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object workSync = new();
    private readonly HashSet<Task> activeTasks = [];
    private int activeCount, disposed;
    private long referenceVersion, indexedReferenceVersion = -1;
    private HashSet<string> protectedReferences = new(OrganizerPathSafety.Comparer);
    private HashSet<string> protectedIdentities = new(StringComparer.Ordinal);
    private Dictionary<string, CanonicalReference[]> canonicalReferences = new(OrganizerPathSafety.Comparer);
    private sealed record CanonicalReference(string SourceUrl, string VideoId, MediaTimeRange Range, string? Quality, bool Protected);
    private sealed record MetadataEvidence(string Identity, string VideoId);
    private sealed record PlanLookup(Dictionary<string, DownloadHistoryEntry[]> History,
        Dictionary<string, DownloadQueueItem[]> Queue, Dictionary<string, string[]> CompanionsByStem,
        Dictionary<string, OrganizerFile> Fingerprints)
    {
        public Dictionary<string, MetadataEvidence?> Sidecars { get; } = new(OrganizerPathSafety.Comparer);
        public bool SidecarReadFailed { get; set; }
    }
    private volatile bool paused;
    private TaskCompletionSource pauseCompletion = NewSignal();
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool IsBusy => Volatile.Read(ref activeCount) > 0;
    public bool IsPaused => paused;
    public event EventHandler<OrganizerProgress>? ProgressChanged;
    public string JournalDirectory => Path.Combine(paths.RootDirectory, "Organizer");

    public DownloadOrganizerService(AppPaths paths, HistoryService history, DownloadQueueService queue,
        SettingsService settings, IAppLogger logger, IOrganizerFaultObserver? observer = null,
        Func<string, long?, double?, CancellationToken, Task<MediaVerification>>? probeRelinkMedia = null)
    {
        this.paths = paths; this.history = history; this.queue = queue; this.settings = settings; this.logger = logger; this.observer = observer;
        this.probeRelinkMedia = probeRelinkMedia;
        queue.Changed += QueueReferencesChanged; history.Changed += HistoryReferencesChanged;
    }
    private void QueueReferencesChanged(object? sender, QueueChangedEventArgs args) => Interlocked.Increment(ref referenceVersion);
    private void HistoryReferencesChanged(object? sender, EventArgs args) => Interlocked.Increment(ref referenceVersion);

    public static string SuggestDestination(string root, string listName) => SuggestDestination(root, listName, null);

    internal string SuggestDestinationWithDiagnostics(string root, string listName)
    {
        var operationId = Guid.NewGuid();
        try
        {
            return SuggestDestination(root, listName, (type, result) => LogVolume(logger, operationId, type, result));
        }
        catch (OrganizerPathException error)
        {
            LogFailure(nameof(SuggestDestination), error, operationId);
            throw;
        }
    }

    private static string SuggestDestination(string root, string listName, Action<DriveType, string>? volumeChecked)
    {
        root = DirectoryFor(root, "Organizer.Error.OutputFolder", allowRoot: true, volumeChecked: volumeChecked);
        try { return OrganizerPathSafety.DirectoryPath(Path.Combine(root, OrganizerPathSafety.ListName(listName)), volumeChecked: volumeChecked); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new OrganizerPathException("Organizer.Error.ListFolder", listName, error); }
    }

    private static string DirectoryFor(string path, string contextKey, string? listName = null,
        bool mustExist = false, bool allowRoot = false, Action<DriveType, string>? volumeChecked = null)
    {
        try { return OrganizerPathSafety.DirectoryPath(path, mustExist, allowRoot, volumeChecked); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new OrganizerPathException(contextKey, listName, error); }
    }

    internal void LogFailure(string operation, Exception error, Guid? operationId = null)
    {
        var cause = SafeError(error);
        var code = cause switch
        {
            "Organizer.Error.DriveUnavailable" => 1, "Organizer.Error.FolderMissing" => 2,
            "Organizer.Error.Permission" => 3, "Organizer.Error.PathType" => 4, "Organizer.Error.NotDirectory" => 5,
            "Organizer.Error.Reparse" => 6, "Organizer.Error.PathTraversal" => 7,
            "Organizer.Error.OutsideRoot" or "Organizer.Error.ProtectedFolder" => 8, _ => 0
        };
        var context = (error as OrganizerPathException)?.ContextKey switch
        {
            "Organizer.Source" => 1, "Organizer.Destination" => 2, "Organizer.Error.OutputFolder" => 3,
            "Organizer.Error.ListFolder" => 4, "Organizer.Error.InputList" => 5, _ => 0
        };
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Validate, DiagnosticOutcome.Failed,
            DiagnosticLevel.Warn, operationId, Exception: error, Counts: new(Code: code, Context: context))
        {
            Reason = (context, cause) switch
            {
                (1, "Organizer.Error.DriveUnavailable") => DiagnosticReason.ORGANIZER_SOURCE_DRIVE_UNAVAILABLE,
                (1, "Organizer.Error.FolderMissing") => DiagnosticReason.ORGANIZER_SOURCE_DIRECTORY_MISSING,
                (_, "Organizer.Reason.Collision") when operation is "MoveSelectedAsync" or "RevalidateDestinationsAsync" =>
                    DiagnosticReason.ORGANIZER_DESTINATION_CONFLICT,
                _ => null
            }
        });
    }

    private static void LogVolume(IAppLogger logger, Guid id, DriveType type, string result)
    {
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Validate,
            result == "Accessible" ? DiagnosticOutcome.Completed : DiagnosticOutcome.Unavailable,
            result == "Accessible" ? DiagnosticLevel.Debug : DiagnosticLevel.Warn, id,
            Counts: new(Code: (int)type, Context: result switch { "Accessible" => 1, "Network" => 2, "RootAttributesFailed" => 3, _ => 4 })));
    }
    public void SetPaused(bool value)
    {
        if (value == paused) return;
        if (value) { pauseCompletion = NewSignal(); paused = true; }
        else { paused = false; pauseCompletion.TrySetResult(); }
    }
    private async Task PauseBoundary(CancellationToken token)
    { token.ThrowIfCancellationRequested(); while (paused) await pauseCompletion.Task.WaitAsync(token).ConfigureAwait(false); }

    public Task<OrganizerPlan> BuildPlanAsync(IReadOnlyList<OrganizerSourceList> lists, string scanRoot, bool recursive,
        bool requireJson = true, CancellationToken token = default) =>
        BuildPlanAsync(lists, scanRoot, recursive, requireJson, Guid.NewGuid(), token);

    internal Task<OrganizerPlan> BuildPlanAsync(IReadOnlyList<OrganizerSourceList> lists, string scanRoot, bool recursive,
        bool requireJson, Guid operationId, CancellationToken token) =>
        RunOwnedAsync(ct => BuildPlanCoreAsync(lists, scanRoot, recursive, requireJson, operationId, ct), token, operationId);

    public async Task StopAsync()
    {
        Dispose();
        Task[] pending; lock (workSync) pending = activeTasks.ToArray();
        try { await Task.WhenAll(pending).ConfigureAwait(false); } catch { /* each mutation journal records its recovery state */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel(); SetPaused(false);
        queue.Changed -= QueueReferencesChanged; history.Changed -= HistoryReferencesChanged;
    }

    private Task<T> RunOwnedAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token,
        Guid? operationId = null, [CallerMemberName] string operationName = "")
    {
        lock (workSync)
        {
            lifetime.Token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref activeCount);
            var task = Task.Run(async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
                var entered = false;
                var elapsed = Stopwatch.StartNew();
                var outcome = DiagnosticOutcome.Failed;
                var id = operationId ?? Guid.NewGuid();
                var stage = operationName switch
                {
                    "BuildPlanAsync" => DiagnosticStage.Plan, "RevalidateDestinationsAsync" => DiagnosticStage.Validate,
                    "ReviewMissingAsync" => DiagnosticStage.Preview, "RecheckMissingAsync" => DiagnosticStage.Match,
                    "MoveSelectedAsync" => DiagnosticStage.Move,
                    "UndoAsync" => DiagnosticStage.Undo, "RecoverAsync" or "RecoverReviewedAsync" => DiagnosticStage.Recover, _ => DiagnosticStage.Run
                };
                var waitMs = 0L;
                logger.Event(new(DiagnosticModule.Organizer, stage, DiagnosticOutcome.Requested, OperationId: id));
                try
                {
                    await operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
                    entered = true;
                    waitMs = elapsed.ElapsedMilliseconds;
                    logger.Event(new(DiagnosticModule.Organizer, stage, DiagnosticOutcome.Started, OperationId: id, Counts: new(WaitMs: waitMs)));
                    using var references = await DownloadArtifactPublisher.LockReferencesAsync(paths, linked.Token).ConfigureAwait(false);
                    var pending = Path.Combine(paths.RootDirectory, "JsonRefresh");
                    pendingRefresh.Clear();
                    if (OrganizerPathSafety.CheckAncestors(pending, true) is not null)
                        foreach (var file in Directory.EnumerateFiles(pending, "*.pending"))
                            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var job) &&
                                queue.Find(job)?.FinalFile is { } output) pendingRefresh.Add(output);
                    var result = await operation(linked.Token).ConfigureAwait(false);
                    outcome = DiagnosticOutcome.Completed;
                    return result;
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested)
                {
                    outcome = DiagnosticOutcome.Cancelled;
                    throw;
                }
                catch (Exception error)
                {
                    LogFailure(operationName, error, id);
                    throw;
                }
                finally
                {
                    if (entered) operationGate.Release();
                    Interlocked.Decrement(ref activeCount);
                    SetPaused(false);
                    logger.Event(new(DiagnosticModule.Organizer, stage, outcome,
                        outcome == DiagnosticOutcome.Failed ? DiagnosticLevel.Warn : DiagnosticLevel.Info, id,
                        DurationMs: elapsed.ElapsedMilliseconds, Counts: new(WaitMs: waitMs)));
                }
            });
            activeTasks.Add(task);
            _ = task.ContinueWith(completed => { lock (workSync) activeTasks.Remove(completed); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private async Task<OrganizerPlan> BuildPlanCoreAsync(IReadOnlyList<OrganizerSourceList> lists, string scanRoot,
        bool recursive, bool requireJson, Guid operationId, CancellationToken token)
    {
        var plan = new OrganizerPlan { Id = operationId, Recursive = recursive, RequireJson = requireJson };
        using var trace = new PlanProgress(logger, plan, lists.Count, progress => ProgressChanged?.Invoke(this, progress));
        trace.Report("Organizer.Phase.Validating");
        scanRoot = DirectoryFor(scanRoot, "Organizer.Source", mustExist: true, allowRoot: true, volumeChecked: trace.VolumeChecked);
        plan.ScanRoot = scanRoot;
        if (recursive && OrganizerPathSafety.Comparer.Equals(scanRoot, Path.GetPathRoot(scanRoot)))
            throw new OrganizerPathException("Organizer.Source", null, new IOException("Organizer.Error.RootRecursive"));
        if (IsProtected(scanRoot))
            throw new OrganizerPathException("Organizer.Source", null, new IOException("Organizer.Error.ProtectedFolder"));
        if (lists.Count is < 1 or > 100) throw new IOException("Organizer.Error.Limit");

        var destinations = new List<OrganizerSourceList>(lists.Count);
        foreach (var list in lists)
        {
            token.ThrowIfCancellationRequested();
            var requested = list.RetryDestinationSuggestion
                ? Path.Combine(scanRoot, OrganizerPathSafety.ListName(Path.GetFileNameWithoutExtension(list.Name)))
                : list.DestinationDirectory;
            var destination = DirectoryFor(requested, "Organizer.Destination", list.Name, volumeChecked: trace.VolumeChecked);
            if (IsProtected(destination))
                throw new OrganizerPathException("Organizer.Destination", list.Name, new IOException("Organizer.Error.ProtectedFolder"));
            plan.ResolvedDestinations.Add(destination);
            destinations.Add(list with { DestinationDirectory = destination });
        }
        trace.Report("Organizer.Phase.ReadingLists", 0, destinations.Count);
        var input = new List<(OrganizerSourceList List, IReadOnlyList<BatchImportEntry> Rows)>(destinations.Count);
        foreach (var list in destinations)
        {
            await PauseBoundary(token).ConfigureAwait(false);
            var rows = list.Entries ?? await ReadListAsync(list, operationId, token).ConfigureAwait(false);
            if (rows.Count > MaximumPlanEntries - trace.LinkCount) throw new IOException("Organizer.Error.Limit");
            trace.LinkCount += rows.Count;
            input.Add((list, rows));
            plan.SourceLists.Add(list with { Entries = rows, LoadedFromFile = list.Entries is null });
            trace.Report("Organizer.Phase.ReadingLists", input.Count, destinations.Count);
        }
        trace.Report("Organizer.Phase.Scanning");
        var files = new HashSet<string>(OrganizerPathSafety.Comparer);
        var directories = new Stack<string>(); directories.Push(scanRoot);
        while (directories.TryPop(out var directory))
        {
            trace.DirectoryCount++;
            await PauseBoundary(token).ConfigureAwait(false);
            try
            {
                OrganizerPathSafety.CheckAncestors(directory);
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    token.ThrowIfCancellationRequested();
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 || IsProtected(entry))
                    {
                        plan.SkippedFiles++;
                        if ((recursive && attributes.HasFlag(FileAttributes.Directory)) || MediaExtensions.Contains(Path.GetExtension(entry)))
                            plan.IncompleteSourceCoverage = true;
                        continue;
                    }
                    if ((attributes & FileAttributes.Directory) != 0) { if (recursive) directories.Push(entry); continue; }
                    if (++plan.ScannedFiles > MaximumScanFiles) throw new IOException("Organizer.Error.Limit");
                    if (Path.GetFileName(entry).Contains(".part", StringComparison.OrdinalIgnoreCase) || entry.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.SkippedFiles++;
                        if (Path.GetFileName(entry).Contains(".part", StringComparison.OrdinalIgnoreCase))
                            plan.IncompleteSourceCoverage = true;
                        continue;
                    }
                    files.Add(Path.GetFullPath(entry));
                    if (plan.ScannedFiles % 100 == 0) trace.Report("Organizer.Phase.Scanning", plan.ScannedFiles);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                try { OrganizerPathSafety.RecheckVolumeOnMissing(directory, error); }
                catch (Exception unavailable) when (unavailable is IOException or UnauthorizedAccessException)
                { throw new OrganizerPathException("Organizer.Source", null, unavailable); }
                throw new OrganizerPathException("Organizer.Source", null, error);
            }
        }
        trace.Report("Organizer.Phase.Matching");
        var media = files.Where(file => MediaExtensions.Contains(Path.GetExtension(file))).ToHashSet(OrganizerPathSafety.Comparer);
        plan.ScannedMediaFiles = media.Count;
        var byStem = media.GroupBy(file => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)), OrganizerPathSafety.Comparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer);
        var known = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var sourceRead = Stopwatch.StartNew();
        var historyRows = history.Snapshot(); var queueRows = queue.Snapshot();
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Load, DiagnosticOutcome.Completed,
            DiagnosticLevel.Debug, operationId, DurationMs: sourceRead.ElapsedMilliseconds,
            Counts: new(History: historyRows.Count, Queue: queueRows.Count)));
        var lookup = new PlanLookup(historyRows.GroupBy(entry => entry.FinalPath, OrganizerPathSafety.Comparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer),
            queueRows.Where(item => item.FinalFile is not null).GroupBy(item => item.FinalFile!, OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer),
            files.Where(file => CompanionExtensions.Contains(Path.GetExtension(file)))
                .GroupBy(file => CompanionStem(file, byStem), OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer), new(OrganizerPathSafety.Comparer));
        void Add(string url, string path)
        {
            if (!media.Contains(path) || !TryIdentity(url, out var identity)) return;
            if (!known.TryGetValue(identity, out var pathsForId)) known[identity] = pathsForId = new(OrganizerPathSafety.Comparer);
            pathsForId.Add(path);
        }
        foreach (var item in historyRows.Where(item => !item.WasLiveRecording && !item.WasPartial)) Add(item.SourceUrl, item.FinalPath);
        foreach (var item in queueRows.Where(item => item.Status == DownloadStatus.Completed && item.FinalFile is not null)) Add(item.SourceUrl, item.FinalFile!);
        foreach (var json in files.Where(file => file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            await PauseBoundary(token).ConfigureAwait(false);
            var stem = json.EndsWith(".info.json", StringComparison.OrdinalIgnoreCase) ? json[..^10] : json[..^5];
            if (!byStem.TryGetValue(stem, out var mediaFiles)) continue;
            var identity = (await ReadPlanSidecarAsync(json, lookup, token).ConfigureAwait(false))?.Identity;
            if (identity is null) continue;
            if (!known.TryGetValue(identity, out var matches)) known[identity] = matches = new(OrganizerPathSafety.Comparer);
            foreach (var file in mediaFiles) matches.Add(file);
        }
        trace.Report("Organizer.Phase.BuildingPlan", 0, trace.LinkCount);
        for (var listIndex = 0; listIndex < input.Count; listIndex++)
        {
            var (list, rows) = input[listIndex];
            var listIdentities = new HashSet<(string Identity, string Quality, PreferredVideoContainer Container, MediaTimeRange Range)>();
            foreach (var row in rows)
            {
                await PauseBoundary(token).ConfigureAwait(false);
                if (plan.Matches.Count >= MaximumPlanEntries) throw new IOException("Organizer.Error.Limit");
                var (quality, container) = BatchImportService.ResolveEntryOptions(row, list.DefaultQuality, list.DefaultContainer, list.PreparedPreset);
                var match = new OrganizerMatch { ListName = list.Name, Url = row.Url, Identity = row.Identity, DestinationDirectory = list.DestinationDirectory,
                    RequestedRange = row.Range, RequestedQuality = quality, ListIndex = listIndex, SourceEntryId = row.Id, InputEntry = row,
                    RequestedContainer = container };
                plan.Matches.Add(match);
                trace.Report("Organizer.Phase.BuildingPlan", plan.Matches.Count, trace.LinkCount);
                if (row.ErrorKey is not null || !TryIdentity(row.Url, out var identity)) { match.Status = OrganizerMatchStatus.Invalid; match.ReasonKey = "Organizer.Reason.Invalid"; continue; }
                match.Identity = identity;
                var listIdentity = (identity, quality, container, row.Range);
                if (!listIdentities.Add(listIdentity)) { match.Status = OrganizerMatchStatus.Duplicate; match.ReasonKey = "Organizer.Reason.Duplicate"; continue; }
                match.IdentityCandidates = known.GetValueOrDefault(identity)?.ToArray() ?? [];
                var candidates = match.IdentityCandidates.Where(path =>
                {
                    if (container != PreferredVideoContainer.Auto && ContainerFor(path) != container) return false;
                    var recorded = lookup.History.GetValueOrDefault(path) ?? [];
                    var queued = lookup.Queue.GetValueOrDefault(path) ?? [];
                    return recorded.Length == 0 && queued.Length == 0 && row.Range == MediaTimeRange.Full && quality == "best" ||
                        recorded.Any(entry => (entry.RequestedRange ?? MediaTimeRange.Full) == row.Range &&
                        (quality == "best" || string.Equals(entry.QualityPresetId, quality, StringComparison.OrdinalIgnoreCase))) ||
                        queued.Any(entry => (entry.RequestedRange ?? MediaTimeRange.Full) == row.Range &&
                        (quality == "best" || string.Equals(entry.QualityPresetId, quality, StringComparison.OrdinalIgnoreCase)));
                }).ToArray();
                match.Candidates = candidates;
                if (candidates.Length == 0 && known.ContainsKey(identity))
                { match.Status = OrganizerMatchStatus.Attention; match.ReasonKey = "Organizer.Reason.Variant"; continue; }
                if (candidates.Length != 1) { match.Status = candidates.Length == 0 ? OrganizerMatchStatus.Missing : OrganizerMatchStatus.Ambiguous; match.ReasonKey = candidates.Length == 0 ? "Organizer.Reason.Missing" : "Organizer.Reason.Ambiguous"; continue; }
                await PopulateMatchAsync(plan, match, candidates[0], files, byStem, lookup, token).ConfigureAwait(false);
            }
        }
        DetectSourceConflicts(plan.Matches);
        foreach (var match in plan.Matches) match.SourceOutcome ??= (match.Status, match.ReasonKey);
        DetectTargetConflicts(plan.Matches);
        // Explain a sparse match without treating unrelated files as candidates.
        // Count files, not URL aliases, list duplicates or canonical references.
        var identifiedFiles = known.Values.SelectMany(value => value).ToHashSet(OrganizerPathSafety.Comparer);
        plan.IdentifiedMediaFiles = identifiedFiles.Count;
        plan.IncompleteSourceCoverage |= lookup.SidecarReadFailed;
        var unidentified = new List<UnidentifiedRecording>();
        foreach (var file in media.Where(file => !identifiedFiles.Contains(file)).Order(OrganizerPathSafety.Comparer))
        {
            token.ThrowIfCancellationRequested();
            var stem = Path.ChangeExtension(file, null);
            var hasSidecar = files.Contains(stem + ".json") || files.Contains(stem + ".info.json");
            try
            {
                var info = new FileInfo(file);
                unidentified.Add(new(file, hasSidecar ? "Organizer.UnknownIdentity.InvalidSidecar" : "Organizer.UnknownIdentity.NoSidecar",
                    info.Length, info.LastWriteTimeUtc));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DirectoryFor(scanRoot, "Organizer.Source", mustExist: true, allowRoot: true, volumeChecked: trace.VolumeChecked);
                throw new OrganizerPathException("Organizer.Source", null, error);
            }
        }
        plan.UnidentifiedRecordings = unidentified;
        foreach (var identity in plan.Matches.Where(match => match.Status != OrganizerMatchStatus.Invalid)
            .Select(match => match.Identity).Distinct(StringComparer.Ordinal))
            if (known.TryGetValue(identity, out var matchingFiles)) identifiedFiles.ExceptWith(matchingFiles);
        plan.UnmatchedIdentifiedMediaFiles = identifiedFiles.Count;
        token.ThrowIfCancellationRequested();
        // A volume can disappear while enumerating, reading sidecars or hashing media.
        DirectoryFor(scanRoot, "Organizer.Source", mustExist: true, allowRoot: true, volumeChecked: trace.VolumeChecked);
        foreach (var list in destinations)
        {
            token.ThrowIfCancellationRequested();
            DirectoryFor(list.DestinationDirectory, "Organizer.Destination", list.Name, volumeChecked: trace.VolumeChecked);
        }
        if (logger.IsEnabled(DiagnosticLevel.Debug) || logger is FileAppLogger log && log.IsSupportEnabled(DiagnosticModule.Organizer))
            logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Match, DiagnosticOutcome.Completed, DiagnosticLevel.Debug, operationId,
                Counts: new(Items: plan.Matches.Count, Matches: plan.Matches.Count(x => x.Status == OrganizerMatchStatus.Found),
                    Missing: plan.Matches.Count(x => x.Status == OrganizerMatchStatus.Missing),
                    Duplicates: plan.Matches.Count(x => x.Status == OrganizerMatchStatus.Duplicate),
                    Errors: plan.Matches.Count(x => x.Status == OrganizerMatchStatus.Invalid),
                    Conflicts: plan.Matches.Count(x => x.Status == OrganizerMatchStatus.Conflict),
                    MediaFiles: plan.ScannedMediaFiles, MetadataFiles: lookup.Sidecars.Count)));
        return plan;
    }

    private sealed class PlanProgress(IAppLogger logger, OrganizerPlan plan, int listCount, Action<OrganizerProgress> publish) : IDisposable
    {
        private readonly Stopwatch stageClock = Stopwatch.StartNew();
        private readonly HashSet<(DriveType Type, string Result)> volumes = [];
        private string phase = "";
        private long lastProgress, lastLogged;
        public int LinkCount { get; set; }
        public int DirectoryCount { get; set; }
        private DiagnosticStage Stage => phase switch
        {
            "Organizer.Phase.Validating" => DiagnosticStage.Validate,
            "Organizer.Phase.ReadingLists" => DiagnosticStage.Import,
            "Organizer.Phase.Scanning" => DiagnosticStage.Scan,
            "Organizer.Phase.Matching" => DiagnosticStage.Match,
            _ => DiagnosticStage.Plan
        };

        public void VolumeChecked(DriveType driveType, string result) => volumes.Add((driveType, result));

        public void Report(string nextPhase, int completed = 0, int total = 0)
        {
            if (phase != nextPhase)
            {
                FinishStage();
                phase = nextPhase;
                stageClock.Restart();
                logger.Event(new(DiagnosticModule.Organizer, Stage, DiagnosticOutcome.Started, DiagnosticLevel.Debug, plan.Id));
            }
            else if (Stopwatch.GetElapsedTime(lastProgress) < TimeSpan.FromMilliseconds(125) && (total == 0 || completed < total)) return;
            lastProgress = Stopwatch.GetTimestamp();
            if ((logger.IsEnabled(DiagnosticLevel.Trace) || logger is FileAppLogger log && log.IsSupportEnabled(DiagnosticModule.Organizer)) &&
                Stopwatch.GetElapsedTime(lastLogged).TotalSeconds >= 2)
            {
                lastLogged = lastProgress;
                logger.Event(new(DiagnosticModule.Organizer, Stage, DiagnosticOutcome.Progress, DiagnosticLevel.Trace, plan.Id,
                    Counts: new(Items: completed, Total: total, Files: plan.ScannedFiles, Directories: DirectoryCount)));
            }
            publish(new OrganizerProgress(phase, completed, total, 0, 0) { OperationId = plan.Id });
        }

        private void FinishStage()
        {
            if (phase.Length > 0)
                logger.Event(new(DiagnosticModule.Organizer, Stage, DiagnosticOutcome.Completed, DiagnosticLevel.Debug, plan.Id,
                    DurationMs: stageClock.ElapsedMilliseconds,
                    Counts: new(Items: LinkCount, Total: listCount, Files: plan.ScannedFiles, Directories: DirectoryCount)));
        }

        public void Dispose()
        {
            FinishStage();
            foreach (var (type, result) in volumes)
                LogVolume(logger, plan.Id, type, result);
        }
    }

    /// <summary>Explicitly resolves a candidate already proven to have the requested source identity.</summary>
    public Task<OrganizerMatch> ResolveCandidateAsync(OrganizerPlan plan, Guid matchId, string candidate, CancellationToken token = default) =>
        RunOwnedAsync(async ct =>
        {
            var match = plan.Matches.Single(value => value.Id == matchId);
            if (!plan.DestinationsCurrent) throw new IOException("Organizer.Error.Selection");
            if (!match.Candidates.Contains(candidate, OrganizerPathSafety.Comparer)) throw new IOException("Organizer.Error.Selection");
            if (match.RequestedContainer != PreferredVideoContainer.Auto && ContainerFor(candidate) != match.RequestedContainer)
                throw new IOException("Organizer.Reason.Variant");
            OrganizerPathSafety.CheckFile(candidate, plan.ScanRoot);
            var files = Directory.EnumerateFiles(Path.GetDirectoryName(candidate)!).Take(MaximumScanFiles + 1).ToHashSet(OrganizerPathSafety.Comparer);
            if (files.Count > MaximumScanFiles) throw new IOException("Organizer.Error.Limit");
            var byStem = files.Where(file => MediaExtensions.Contains(Path.GetExtension(file)))
                .GroupBy(file => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)), OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer);
            var lookup = new PlanLookup(history.Snapshot().GroupBy(entry => entry.FinalPath, OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer),
                queue.Snapshot().Where(item => item.FinalFile is not null).GroupBy(item => item.FinalFile!, OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer),
                files.Where(file => CompanionExtensions.Contains(Path.GetExtension(file))).GroupBy(file => CompanionStem(file, byStem), OrganizerPathSafety.Comparer)
                .ToDictionary(group => group.Key, group => group.ToArray(), OrganizerPathSafety.Comparer), new(OrganizerPathSafety.Comparer));
            match.Files.Clear();
            match.SourceOutcome = null;
            await PopulateMatchAsync(plan, match, candidate, files, byStem, lookup, ct).ConfigureAwait(false);
            match.SourceOutcome ??= (match.Status, match.ReasonKey);
            if (match.Status == OrganizerMatchStatus.Found)
                foreach (var other in plan.Matches.Where(other => other.Id != match.Id && OrganizerPathSafety.Comparer.Equals(other.MediaPath, candidate)))
                {
                    other.Status = OrganizerMatchStatus.Conflict;
                    other.ReasonKey = "Organizer.Reason.MultipleLists";
                    other.SourceOutcome = (other.Status, other.ReasonKey);
                }
            DetectTargetConflicts(plan.Matches);
            return match;
        }, token);

    private async Task<IReadOnlyList<BatchImportEntry>> ReadListAsync(OrganizerSourceList list, Guid operationId, CancellationToken token)
    {
        try
        {
            if ((logger.IsEnabled(DiagnosticLevel.Debug) || logger is FileAppLogger log && log.IsSupportEnabled(DiagnosticModule.Organizer)) &&
                list.SourceFile is { } file)
            {
                var info = new FileInfo(file);
                var format = Path.GetExtension(file).ToLowerInvariant() switch { ".txt" => 1, ".csv" => 2, ".json" => 3, _ => 0 };
                logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Import, DiagnosticOutcome.Progress,
                    DiagnosticLevel.Debug, operationId, Counts: new(Bytes: info.Exists ? info.Length : null, Code: format)));
            }
            var session = new BatchImportSession { FileName = list.Name };
            var rows = new List<BatchImportEntry>();
            await foreach (var raw in BatchImportParser.ParseAsync(list.SourceFile ?? throw new IOException("Organizer.Error.List"), token))
            {
                if (rows.Count >= MaximumPlanEntries) throw new IOException("Organizer.Error.Limit");
                rows.Add(BatchImportParser.Validate(raw, session, rows.Count + 1));
            }
            return rows;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new OrganizerPathException("Organizer.Error.InputList", list.Name, error); }
    }

    private async Task PopulateMatchAsync(OrganizerPlan plan, OrganizerMatch match, string media,
        HashSet<string> files, Dictionary<string, string[]> byStem, PlanLookup lookup, CancellationToken token)
    {
        match.MediaPath = media;
        var historyRecords = lookup.History.GetValueOrDefault(media) ?? [];
        var queueRecords = lookup.Queue.GetValueOrDefault(media) ?? [];
        if (historyRecords.Any(entry => entry.WasLiveRecording || entry.WasPartial) || queueRecords.Any(item => item.Status != DownloadStatus.Completed || item.LiveSession is not null))
        { match.Status = OrganizerMatchStatus.Attention; match.ReasonKey = "Organizer.Error.Active"; return; }
        var stem = Path.Combine(Path.GetDirectoryName(media)!, Path.GetFileNameWithoutExtension(media));
        if (byStem[stem].Length > 1) { match.Status = OrganizerMatchStatus.Ambiguous; match.ReasonKey = "Organizer.Reason.SharedBasename"; return; }
        try
        {
            EnsureIdentityInactive(match.Identity);
            var ids = historyRecords.Select(entry => entry.VideoId).Concat(queueRecords.Select(item => item.VideoId)).Where(id => id.Length > 0).Distinct().ToArray();
            VerifyCanonicalEvidence(match, historyRecords.Select(Reference).Concat(queueRecords.Select(Reference)));
            match.VerifiedVideoId = ids.SingleOrDefault();
            match.Files.Add(await DescribeForPlanAsync(media, Path.Combine(match.DestinationDirectory, Path.GetFileName(media)), false, lookup, token).ConfigureAwait(false));
            var hasJson = false;
            var declared = historyRecords.SelectMany(entry => entry.Artifacts ?? [])
                .Concat(queueRecords.SelectMany(item => item.Artifacts ?? []))
                .Where(artifact => artifact.State == DownloadArtifactState.Published).Distinct().ToArray();
            foreach (var artifact in declared)
            {
                if (artifact.Path is not { } source || !OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(source), Path.GetDirectoryName(media)) ||
                    (artifact.Kind == DownloadArtifactKind.PrimaryMedia ? !OrganizerPathSafety.Comparer.Equals(source, media) :
                        !source.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Organizer.Error.Changed");
                var existing = match.Files.Find(file => OrganizerPathSafety.Comparer.Equals(file.Source, source));
                var described = existing ?? await DescribeForPlanAsync(source,
                    Path.Combine(match.DestinationDirectory, Path.GetFileName(source)), false, lookup, token).ConfigureAwait(false);
                if (described.Length != artifact.Bytes || !string.Equals(described.Sha256, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Organizer.Error.Changed");
                if (existing is null) match.Files.Add(described);
                if (artifact.Kind == DownloadArtifactKind.Metadata) hasJson = true;
            }
            foreach (var json in new[] { stem + ".json", stem + ".info.json" }.Where(files.Contains))
            {
                if (match.Files.Any(file => OrganizerPathSafety.Comparer.Equals(file.Source, json))) continue;
                var evidence = await ReadPlanSidecarAsync(json, lookup, token).ConfigureAwait(false);
                if (evidence is null || evidence.Identity != match.Identity ||
                    match.VerifiedVideoId is { } expectedId && evidence.VideoId != expectedId)
                    throw new IOException("Organizer.Error.JsonIdentity");
                match.VerifiedVideoId ??= evidence.VideoId;
                match.Files.Add(await DescribeForPlanAsync(json, Path.Combine(match.DestinationDirectory, Path.GetFileName(json)), false, lookup, token).ConfigureAwait(false)); hasJson = true;
            }
            if (!hasJson)
            {
                if (ids.Length == 1 && ids[0].Length > 0 && ids[0].IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                {
                    var central = Path.Combine(paths.MetadataDirectory, ids[0] + ".json");
                    if (File.Exists(central) && await MetadataIdentityAsync(central, token, ids[0]).ConfigureAwait(false) == match.Identity)
                    { match.Files.Add(await DescribeForPlanAsync(central, Path.Combine(match.DestinationDirectory, Path.GetFileName(stem) + ".json"), true, lookup, token).ConfigureAwait(false)); hasJson = true; }
                }
            }
            if (!hasJson && plan.RequireJson) throw new IOException("Organizer.Error.JsonMissing");
            foreach (var file in lookup.CompanionsByStem.GetValueOrDefault(stem) ?? [])
                if (!match.Files.Any(owned => OrganizerPathSafety.Comparer.Equals(owned.Source, file)))
                    match.Files.Add(await DescribeForPlanAsync(file, Path.Combine(match.DestinationDirectory, Path.GetFileName(file)), false, lookup, token).ConfigureAwait(false));
            match.SourceOutcome = (OrganizerMatchStatus.Found, hasJson ? "Organizer.Reason.Verified" : "Organizer.Reason.JsonOptional");
            ApplyTargetOutcome(match);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            match.Status = OrganizerMatchStatus.Attention;
            match.ReasonKey = SafeError(error);
            LogFailure(nameof(PopulateMatchAsync), error, plan.Id);
        }
    }

    private bool IsProtected(string path) => new[] { paths.RootDirectory, settings.Current.TemporaryDirectory }
        .Where(root => !string.IsNullOrWhiteSpace(root)).Any(root => OrganizerPathSafety.Comparer.Equals(path, Path.GetFullPath(root)) || OrganizerPathSafety.IsWithin(path, root));
    private static string CompanionStem(string file, Dictionary<string, string[]> mediaByStem)
    {
        var stem = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        if (mediaByStem.ContainsKey(stem)) return stem;
        if (Path.GetExtension(file).ToLowerInvariant() is ".srt" or ".vtt" or ".ass" or ".lrc")
        {
            var language = Path.GetExtension(stem);
            if (System.Text.RegularExpressions.Regex.IsMatch(language, @"^\.[a-zA-Z]{2,3}(?:-[a-zA-Z0-9]{2,8})?$")) return stem[..^language.Length];
        }
        return stem;
    }
    private static bool TryIdentity(string? url, out string identity)
    {
        identity = "";
        if (!YtDlpMetadataService.TryValidateSourceUrl(url ?? "", out var normalized, out _)) return false;
        identity = BatchImportParser.Identity(normalized); return true;
    }
    private static async Task<MetadataEvidence?> ReadPlanSidecarAsync(string file, PlanLookup lookup, CancellationToken token)
    {
        if (!lookup.Sidecars.TryGetValue(file, out var evidence))
            lookup.Sidecars[file] = evidence = await MetadataEvidenceAsync(file, token, readFailed: () => lookup.SidecarReadFailed = true).ConfigureAwait(false);
        return evidence;
    }

    private static async Task<string?> MetadataIdentityAsync(string file, CancellationToken token, string? expectedId = null)
        => (await MetadataEvidenceAsync(file, token, expectedId).ConfigureAwait(false))?.Identity;
    private static async Task<MetadataEvidence?> MetadataEvidenceAsync(string file, CancellationToken token, string? expectedId = null, Action? readFailed = null)
    {
        try
        {
            OrganizerPathSafety.CheckAncestors(file);
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            if (stream.Length > 4 * 1024 * 1024) return null;
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            var properties = json.RootElement.EnumerateObject().ToArray();
            if (properties.Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != properties.Length) return null;
            if (!json.RootElement.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idValue.GetString())) return null;
            var id = idValue.GetString();
            if (expectedId is not null && id != expectedId) return null;
            foreach (var key in new[] { "webpage_url", "original_url" })
                if (json.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && TryIdentity(value.GetString(), out var identity))
                    return identity.StartsWith("youtube:video:", StringComparison.Ordinal) && identity[14..] != id ? null : new(identity, id!);
            return null; // An unqualified ID or title is not sufficient cross-provider evidence.
        }
        catch (JsonException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { readFailed?.Invoke(); return null; }
    }
    private static CanonicalReference Reference(DownloadHistoryEntry entry) => new(entry.SourceUrl, entry.VideoId,
        entry.RequestedRange ?? MediaTimeRange.Full, entry.QualityPresetId, entry.WasLiveRecording || entry.WasPartial);
    private static CanonicalReference Reference(DownloadQueueItem entry) => new(entry.SourceUrl, entry.VideoId,
        entry.RequestedRange ?? MediaTimeRange.Full, entry.QualityPresetId, entry.Status != DownloadStatus.Completed || entry.LiveSession is not null);
    private static void VerifyCanonicalEvidence(OrganizerMatch match, IEnumerable<CanonicalReference> records)
    {
        string? id = match.VerifiedVideoId;
        foreach (var record in records)
        {
            if (!TryIdentity(record.SourceUrl, out var identity) || identity != match.Identity)
                throw new IOException("Organizer.Error.JsonIdentity");
            if (!string.IsNullOrEmpty(record.VideoId))
            {
                if (id is not null && id != record.VideoId) throw new IOException("Organizer.Error.JsonIdentity");
                id = record.VideoId;
            }
            if (record.Range != match.RequestedRange || match.RequestedQuality != "best" &&
                !string.Equals(record.Quality, match.RequestedQuality, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Organizer.Reason.Variant");
        }
    }
    private static async Task<OrganizerFile> DescribeAsync(string source, string destination, bool copyOnly, CancellationToken token)
    {
        OrganizerPathSafety.CheckAncestors(source);
        await using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None, 65536, true);
        var info = new FileInfo(source);
        return new() { Source = source, Destination = destination, Length = stream.Length,
            Sha256 = Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)),
            LastWriteUtc = info.LastWriteTimeUtc, CreationUtc = info.CreationTimeUtc, CopyOnly = copyOnly };
    }
    private static async Task<OrganizerFile> DescribeForPlanAsync(string source, string destination, bool copyOnly, PlanLookup lookup, CancellationToken token)
    {
        if (!lookup.Fingerprints.TryGetValue(source, out var fingerprint))
            lookup.Fingerprints[source] = fingerprint = await DescribeAsync(source, destination, copyOnly, token).ConfigureAwait(false);
        return new() { Source = source, Destination = destination, CopyOnly = copyOnly, Length = fingerprint.Length,
            Sha256 = fingerprint.Sha256, LastWriteUtc = fingerprint.LastWriteUtc, CreationUtc = fingerprint.CreationUtc };
    }
    private void Report(string phase, int completed, int total, long bytes, long totalBytes, string? name = null) =>
        ProgressChanged?.Invoke(this, new(phase, completed, total, bytes, totalBytes, name));
}
