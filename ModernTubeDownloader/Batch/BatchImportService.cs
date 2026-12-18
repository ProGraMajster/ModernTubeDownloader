using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Batch;

/// <summary>Preparation only. Download ownership, authentication, recovery and concurrency remain canonical.</summary>
public sealed partial class BatchImportService : IDisposable
{
    private readonly BatchSessionStore store;
    private readonly Func<string, CancellationToken, Task<SourceCheckResult>> check;
    private readonly DownloadQueueService queue;
    private readonly SettingsService settings;
    private readonly IAppLogger logger;
    private readonly Func<IReadOnlySet<Guid>>? completedHistoryIds;
    private readonly Dictionary<Guid, BatchImportSession> loaded = [];
    private readonly object sync = new();
    private CancellationTokenSource? analysisCancellation;
    private Task analysis = Task.CompletedTask;
    private AnalysisRun? analysisRun;
    private readonly SemaphoreSlim openGate = new(1, 1);
    private readonly SemaphoreSlim importGate = new(1, 1);
    private readonly SemaphoreSlim destinationGate = new(1, 1);
    private Task automatic = Task.CompletedTask;
    private Task automaticCompletion = Task.CompletedTask;
    private Guid? automaticSession;
    private Guid[] automaticSelection = [];
    private CancellationTokenSource? automaticCancellation;
    private readonly HashSet<Task> handoffs = [];
    private TaskCompletionSource resume = NewSignal();
    private Task? stopping;
    private sealed class AnalysisRun(Guid sessionId, int total, int workers)
    {
        internal Guid SessionId { get; } = sessionId;
        internal int Total { get; } = total;
        internal int Workers { get; } = workers;
        internal int Completed, Active, PeakWorkers, Failures, Ready, Unavailable, AuthenticationRequired, Cancelled, Duplicates, ApplicationErrors;
        internal long CompletedTicks;
    }

    internal sealed record AnalysisProgress(int Completed, int Waiting, int Active, int Failures, TimeSpan? Remaining);

    internal AnalysisProgress? ReadAnalysisProgress(BatchImportSession session)
    {
        if (Volatile.Read(ref analysisRun) is not { } run || run.SessionId != session.Id) return null;
        var completed = Volatile.Read(ref run.Completed);
        var active = Volatile.Read(ref run.Active);
        var pending = Math.Max(0, run.Total - completed - active);
        TimeSpan? remaining = null;
        if (!session.Paused && completed > 0 && completed < run.Total)
        {
            var average = (double)Interlocked.Read(ref run.CompletedTicks) / System.Diagnostics.Stopwatch.Frequency / completed;
            var batches = (run.Total - completed) / (double)Math.Max(1, Volatile.Read(ref run.PeakWorkers));
            remaining = TimeSpan.FromSeconds(average * batches);
        }
        return new(completed, pending, active, Volatile.Read(ref run.Failures), remaining);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public BatchImportService(BatchSessionStore store, Func<string, CancellationToken, Task<SourceCheckResult>> check,
        DownloadQueueService queue, SettingsService settings, IAppLogger logger, Func<IReadOnlySet<Guid>>? completedHistoryIds = null)
    {
        this.store = store; this.check = check; this.queue = queue; this.settings = settings; this.logger = logger;
        this.completedHistoryIds = completedHistoryIds;
        queue.Changed += QueueChanged;
    }
    public Guid? ActiveSessionId { get; private set; }
    internal TimeSpan AnalysisTimeout { get; init; } = TimeSpan.FromMinutes(2);
    public event EventHandler<(int Analyzed, int Total)>? AnalysisCompleted;
    public bool IsAnalyzing { get { lock (sync) return !analysis.IsCompleted; } }
    public bool IsOperating { get { lock (sync) return !analysis.IsCompleted || !automatic.IsCompleted || handoffs.Count > 0 || importGate.CurrentCount == 0; } }
    public Task<IReadOnlyList<BatchImportSession>> RecentAsync(CancellationToken token = default) => store.RecentAsync(token);
    public async Task<BatchImportSession> OpenAsync(Guid id, CancellationToken token = default)
    {
        await openGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (sync) if (loaded.TryGetValue(id, out var existing)) return existing;
            var session = await Task.Run(() => store.LoadAsync(id, token), token).ConfigureAwait(false);
            lock (sync) loaded.Add(id, session);
            TrackSession(session);
            try { await RefreshQueueAsync(session, token).ConfigureAwait(false); }
            catch
            {
                lock (sync) loaded.Remove(id);
                throw;
            }
            return session;
        }
        finally { openGate.Release(); }
    }
    public async Task<BatchImportSession> ImportAsync(string file, string quality = "best", PreferredVideoContainer container = PreferredVideoContainer.Auto,
        int workers = 1, CancellationToken token = default, IProgress<BatchOperationProgress>? progress = null)
    {
        if (new FileInfo(file).Length > BatchImportParser.MaximumFileBytes) throw new InvalidDataException("Batch.Error.Size");
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        return await ImportCoreAsync(Path.GetFileName(file), cancellation => BatchImportParser.ParseAsync(file, cancellation), quality, container, workers, token, progress, hash);
    }

    public async Task<IReadOnlyList<BatchImportSession>> ImportFilesAsync(IReadOnlyList<string> files, string quality = "best",
        PreferredVideoContainer container = PreferredVideoContainer.Auto, int workers = 1,
        CancellationToken token = default, IProgress<BatchOperationProgress>? progress = null)
    {
        var selection = BatchFileSelection.Validate(files);
        var sessions = new List<BatchImportSession>(selection.Length);
        foreach (var file in selection)
        {
            token.ThrowIfCancellationRequested();
            sessions.Add(await ImportAsync(file, quality, container, workers, token, progress).ConfigureAwait(false));
        }
        return sessions;
    }

    public Task<BatchImportSession> ImportTextAsync(string text, string quality = "best", PreferredVideoContainer container = PreferredVideoContainer.Auto,
        int workers = 1, CancellationToken token = default, IProgress<BatchOperationProgress>? progress = null)
    {
        if (Encoding.UTF8.GetByteCount(text) > BatchImportParser.MaximumClipboardBytes) throw new InvalidDataException("Batch.Error.ClipboardSize");
        return ImportCoreAsync("clipboard.txt", cancellation => BatchImportParser.ParseTextAsync(text, cancellation), quality, container, workers, token, progress,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    internal Task<BatchImportSession> ImportApprovedSearchAsync(PlaylistSelection selection,
        QualityPreset quality, PreferredVideoContainer container, int workers, CancellationToken token)
    {
        if (!selection.IsSearch) throw new ArgumentException("Discovery.Identity");
        var matches = selection.CreateQueueItems(quality, container);
        if (matches.Count == 0 || matches.Count > LocalVodSearch.BatchLimit * LocalVodSearch.ResultLimit ||
            matches.Any(item => !LocalVodSearch.IsYoutubeUrl(item.SourceUrl, item.ExpectedYoutubeMediaId)))
            throw new ArgumentException("Discovery.Identity");
        var urls = string.Join('\n', matches.Select(item => item.SourceUrl));
        return ImportCoreAsync("YouTube.txt", cancellation => BatchImportParser.ParseTextAsync(urls, cancellation),
            quality.Id, container, workers, token, null,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(urls))), searchResults: true);
    }

    private async Task<BatchImportSession> ImportCoreAsync(string name, Func<CancellationToken, IAsyncEnumerable<BatchRawEntry>> source,
        string quality, PreferredVideoContainer container, int workers, CancellationToken token, IProgress<BatchOperationProgress>? progress,
        string sourceHash, bool searchResults = false)
    {
        if (!QualityPreset.All.Any(value => value.Id == quality) || !Enum.IsDefined(container) || workers is < 1 or > 8)
            throw new ArgumentException("Batch.Error.Options");
        var operation = Guid.NewGuid();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, DiagnosticOutcome.Requested, OperationId: operation));
        await importGate.WaitAsync(token).ConfigureAwait(false);
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, DiagnosticOutcome.Started, OperationId: operation,
            Counts: new(WaitMs: clock.ElapsedMilliseconds)));
        try
        {
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{name}\n{quality}\n{container}\n{sourceHash}")));
        var listName = name == "clipboard.txt" ? "Import " + DateTime.Now.ToString("yyyy-MM-dd") : Path.GetFileNameWithoutExtension(name);
        var outputRoot = DownloadOutputPolicy.NormalizeDirectory(settings.Current.FinalOutputDirectory);
        var outputDirectory = DownloadOutputPolicy.ForList(outputRoot, listName);
        var existing = await store.FindImportsAsync(fingerprint, outputDirectory, token).ConfigureAwait(false);
        if (existing.FirstOrDefault(value => value.SourceFingerprint == fingerprint) is { } previous)
        {
            var restored = await OpenAsync(previous.Id, token).ConfigureAwait(false);
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, DiagnosticOutcome.Completed, OperationId: operation,
                DurationMs: clock.ElapsedMilliseconds, Counts: new(Items: restored.ImportedCount, Context: 1)));
            return restored;
        }
        var session = new BatchImportSession { FileName = name, DefaultQuality = quality, DefaultContainer = container, AnalysisWorkers = workers,
            SourceFingerprint = fingerprint, OutputRoot = outputRoot, OutputDirectory = outputDirectory, ListName = listName, CreateListSubfolder = true,
            DestinationConfirmed = !existing.Any(value => string.Equals(value.OutputDirectory, outputDirectory, StringComparison.OrdinalIgnoreCase)),
            DestinationExplicitlySelected = false };
        await PublishImportedSessionAsync(session, Rows(token), token).ConfigureAwait(false);
        progress?.Report(new("Import", session.ImportedCount, session.ImportedCount));
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, DiagnosticOutcome.Completed, OperationId: operation,
            DurationMs: clock.ElapsedMilliseconds, Counts: new(Items: session.ImportedCount, Code: session.SchemaVersion)));
        return session;
        async IAsyncEnumerable<BatchImportEntry> Rows([EnumeratorCancellation] CancellationToken cancellation)
        {
            var identities = new HashSet<(string Identity, string Quality, PreferredVideoContainer Container, MediaTimeRange Range)>(); var ordinal = 0;
            await foreach (var raw in source(cancellation))
            {
                var entry = BatchImportParser.Validate(raw, session, ++ordinal);
                if (searchResults) entry.ExpectedYoutubeMediaId = new Uri(entry.Url).Query[3..];
                if (entry.Status == BatchEntryStatus.Pending && !identities.Add((entry.Identity, entry.Quality, entry.Container, entry.Range))) entry.Status = BatchEntryStatus.Duplicate;
                yield return entry;
                if (ordinal % 1000 == 0) progress?.Report(new("Import", ordinal));
            }
        }
        }
        catch (Exception error)
        {
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import,
                error is OperationCanceledException ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Failed,
                error is OperationCanceledException ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation,
                DurationMs: clock.ElapsedMilliseconds, Exception: error));
            throw;
        }
        finally { importGate.Release(); }
    }

    private async Task PublishImportedSessionAsync(BatchImportSession session, IAsyncEnumerable<BatchImportEntry> entries, CancellationToken token)
    {
        await Task.Run(() => store.CreateAsync(session, entries, token), token).ConfigureAwait(false);
        lock (sync) loaded.Add(session.Id, session);
        TrackSession(session);
    }
    public Task StartAsync(BatchImportSession session, IReadOnlySet<Guid>? selected = null)
        => StartAnalysisAsync(session, selected, false);
    private Task StartAnalysisAsync(BatchImportSession session, IReadOnlySet<Guid>? selected, bool fromAutomatic)
    {
        lock (sync)
        {
            if (!analysis.IsCompleted || !fromAutomatic && !automatic.IsCompleted) throw new InvalidOperationException("Batch.Error.Busy");
            analysisCancellation?.Dispose(); analysisCancellation = new();
            ActiveSessionId = session.Id; session.Paused = false; session.WorkflowPhase = BatchWorkflowPhase.Analyzing; resume.TrySetResult();
            Guid[] ids;
            lock (session.Sync) ids = session.Entries.Where(entry => !entry.Removed &&
                entry.QueueItemId is null && !entry.AdmissionPending &&
                !string.IsNullOrEmpty(entry.Identity) && entry.ErrorKey is not ("Batch.Error.Url" or "Batch.Error.Schema" or "Batch.Error.CsvRow" or "Batch.Error.Quality" or "Batch.Error.Container" or "Range.Error.Invalid") &&
                (entry.Status is BatchEntryStatus.Pending or BatchEntryStatus.Failed or BatchEntryStatus.Cancelled or BatchEntryStatus.AuthRequired or BatchEntryStatus.MetadataOnly) &&
                (selected is null || selected.Contains(entry.Id))).Select(entry => entry.Id).ToArray();
            var run = new AnalysisRun(session.Id, ids.Length, Math.Clamp(session.AnalysisWorkers, 1, 8));
            Volatile.Write(ref analysisRun, run);
            analysis = Task.Run(() => AnalyzeAsync(session, ids, run, analysisCancellation.Token));
            return NotifyWhenFinishedAsync(analysis, session);
        }
    }
    public async Task SetPausedAsync(BatchImportSession session, bool paused)
    {
        lock (sync) { if (session.Paused != paused) { session.Paused = paused; if (paused) resume = NewSignal(); else resume.TrySetResult(); } }
        await store.SaveSessionAsync(session);
        NotifySession(session, BatchPresentationChange.State);
    }
    public async Task CancelAsync()
    {
        Task pending, workflow;
        lock (sync) { automaticCancellation?.Cancel(); analysisCancellation?.Cancel(); pending = analysis; workflow = automatic; }
        try { await Task.WhenAll(pending, workflow).ConfigureAwait(false); }
        catch (Exception error) { logger.Error("Batch preparation stopped with a previously reported failure.", error); }
    }
    private async Task AnalyzeAsync(BatchImportSession session, Guid[] ids, AnalysisRun run, CancellationToken token)
    {
        var cursor = -1; var workersCompleted = false;
        var operation = Guid.NewGuid();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        lock (session.Sync)
            run.Duplicates = session.Entries.Count(row => !row.Removed && row.Status == BatchEntryStatus.Duplicate);
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Match, DiagnosticOutcome.Started, OperationId: operation,
            Counts: new(Items: ids.Length, Total: session.ImportedCount, Context: run.Workers)));
        try { await Task.WhenAll(Enumerable.Range(0, run.Workers).Select(_ => Worker())); workersCompleted = true; }
        finally
        {
            try
            {
                session.Paused = true;
                session.WorkflowPhase = token.IsCancellationRequested ? BatchWorkflowPhase.Cancelled :
                    workersCompleted ? BatchWorkflowPhase.Prepared : BatchWorkflowPhase.Attention;
                await store.SaveSessionAsync(session);
                if (workersCompleted && !token.IsCancellationRequested) AnalysisCompleted?.Invoke(this, (run.Completed, session.ImportedCount));
            }
            catch { workersCompleted = false; session.WorkflowPhase = BatchWorkflowPhase.Attention; throw; }
            finally
            {
                Volatile.Write(ref analysisRun, null);
                logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Match,
                    token.IsCancellationRequested ? DiagnosticOutcome.Cancelled : workersCompleted ? DiagnosticOutcome.Completed : DiagnosticOutcome.Failed,
                    workersCompleted ? DiagnosticLevel.Info : DiagnosticLevel.Warn, operation, DurationMs: clock.ElapsedMilliseconds,
                    Counts: new(Items: run.Completed, Total: ids.Length, Errors: run.Failures, Active: run.PeakWorkers, Context: run.Workers,
                        Ready: run.Ready, AuthenticationRequired: run.AuthenticationRequired, Unavailable: run.Unavailable,
                        Cancelled: run.Cancelled + (token.IsCancellationRequested ? ids.Length - Math.Min(ids.Length, run.Completed) : 0),
                        Duplicates: run.Duplicates, ApplicationErrors: run.ApplicationErrors)));
            }
        }
        async Task Worker()
        {
            while (!token.IsCancellationRequested)
            {
                Task wait; lock (sync) wait = session.Paused ? resume.Task : Task.CompletedTask;
                try { await wait.WaitAsync(token); } catch (OperationCanceledException) { return; }
                var index = Interlocked.Increment(ref cursor); if (index >= ids.Length) return;
                BatchImportEntry entry, original, owner;
                lock (session.Sync)
                { var row = session.ById[ids[index]]; if (row.Removed) continue; original = row.Copy(); owner = row; row.Status = BatchEntryStatus.Analyzing; row.Revision++; entry = row.Copy(); }
                if (entry.Removed) continue;
                try { await store.SaveEntryAsync(session, entry.Copy()).ConfigureAwait(false); }
                catch
                {
                    // No metadata worker has started. Restore this owned transition
                    // so an explicit retry can select the row after storage recovers.
                    RestoreEntryIfOwned(session, owner, entry.Revision, original);
                    throw;
                }
                var rowOperation = Guid.NewGuid();
                Exception? failureError = null;
                Services.DownloadFailure? failure = null;
                var applicationError = false;
                entry.FailureEvidence = null;
                using var correlation = ProcessLogContext.Begin(rowOperation, 0, "batch-entry");
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(AnalysisTimeout);
                var rowStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                var sampleRow = (index < 16 || index % 64 == 0) &&
                    (logger.IsEnabled(DiagnosticLevel.Debug) || logger is FileAppLogger file && file.IsSupportEnabled(DiagnosticModule.Batch));
                if (sampleRow)
                    logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Metadata, DiagnosticOutcome.Started,
                        DiagnosticLevel.Debug, rowOperation, operation));
                var running = Interlocked.Increment(ref run.Active);
                int previous;
                do { previous = Volatile.Read(ref run.PeakWorkers); }
                while (running > previous && Interlocked.CompareExchange(ref run.PeakWorkers, running, previous) != previous);
                NotifySession(session);
                try
                {
                    var result = await check(entry.Url, deadline.Token);
                    entry.ErrorKey = result.MessageKey;
                    failure = result.Failure;
                    failureError = result.UnexpectedError;
                    applicationError = failureError is not null;
                    if (applicationError) entry.ErrorKey = "Batch.Error.Analysis";
                    if (result.AuthenticationMayBeRequired) entry.Status = BatchEntryStatus.AuthRequired;
                    else if (result.OpenLive || result.Playlist is not null || result.Facts?.Kind == SourceMediaKind.Playlist)
                    { entry.Status = BatchEntryStatus.Unsupported; entry.ErrorKey = "Batch.Error.Interactive"; }
                    else if (result.Metadata is not { } metadata) entry.Status = result.MessageKey == "Sources.Unsupported" ? BatchEntryStatus.Unsupported : BatchEntryStatus.Failed;
                    else
                    {
                        LocalVodSearch.RequireYoutubeIdentity(entry.ExpectedYoutubeMediaId, entry.Url, metadata);
                        if (metadata.MetadataOnly)
                        {
                            entry.Title = metadata.Title;
                            entry.DurationSeconds = metadata.DurationSeconds;
                            await store.SaveMetadataAsync(session.Id, entry.Id, metadata, token);
                            entry.HasMetadata = true;
                            entry.Status = BatchEntryStatus.MetadataOnly;
                            entry.ErrorKey = "Analysis.MetadataOnly";
                            entry.EstimatedSizeBytes = null;
                        }
                        else
                        {
                            entry.Title = metadata.Title; entry.ErrorKey = entry.Range.Validate(metadata.DurationSeconds);
                            if (entry.ErrorKey is not null) entry.Status = BatchEntryStatus.Failed;
                            else
                            {
                                var preset = session.PreparedPreset;
                                var (quality, container) = ResolveEntryOptions(entry, session.DefaultQuality, session.DefaultContainer, preset);
                                var format = DownloadPreparation.SelectFormats(metadata, QualityPreset.Find(quality), container, preset?.Media);
                                entry.EstimatedSizeBytes = MediaSizeEstimator.Estimate(metadata, format, entry.Range);
                                entry.DurationSeconds = metadata.DurationSeconds;
                                await store.SaveMetadataAsync(session.Id, entry.Id, metadata, token);
                                entry.HasMetadata = true;
                                entry.Status = queue.ContainsPendingOrActive(metadata.Id, quality, container, entry.Range,
                                    preset?.Subtitles ?? settings.Current.SubtitleDefaults, preset?.SponsorBlock ?? settings.Current.SponsorBlockDefaults,
                                    preset?.Media)
                                    ? BatchEntryStatus.Duplicate : BatchEntryStatus.Ready;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                { entry.Status = BatchEntryStatus.Cancelled; entry.ErrorKey = null; }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested)
                {
                    entry.Status = BatchEntryStatus.Failed;
                    entry.ErrorKey = "Error.Download.Timeout";
                    failureError = new TimeoutException("Batch analysis deadline exceeded.");
                }
                catch (InvalidDataException error) when (error.Message == "Discovery.Identity")
                { entry.Status = BatchEntryStatus.Unsupported; entry.ErrorKey = error.Message; }
                catch (Exception ex) { entry.Status = BatchEntryStatus.Failed; entry.ErrorKey = "Batch.Error.Analysis"; failureError = ex; applicationError = true; }
                finally { Interlocked.Decrement(ref run.Active); }
                var rejected = entry.Status is BatchEntryStatus.Failed or BatchEntryStatus.Unsupported or BatchEntryStatus.AuthRequired;
                var rowMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(rowStarted).TotalMilliseconds;
                if (rejected && (Interlocked.Increment(ref run.Failures) <= 256 || applicationError))
                    entry.FailureEvidence = FailureEvidence.Record(logger, DiagnosticModule.Batch, DiagnosticStage.Match, rowOperation,
                        operation, failureError, failure ?? (failureError is null ? null : DownloadFailureClassifier.Classify(failureError)),
                        key: entry.ErrorKey, reason: entry.Status == BatchEntryStatus.AuthRequired ? DiagnosticReason.TOOL_AUTHENTICATION_REQUIRED :
                            entry.ErrorKey == "Error.Download.Unavailable" ? DiagnosticReason.TOOL_MEDIA_UNAVAILABLE :
                            failureError is TimeoutException && deadline.IsCancellationRequested ? DiagnosticReason.BATCH_ANALYSIS_TIMEOUT : null,
                        durationMs: rowMs, level: applicationError ? DiagnosticLevel.Error : DiagnosticLevel.Warn);
                if (sampleRow)
                    logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Metadata,
                        rejected ? DiagnosticOutcome.Failed : entry.Status == BatchEntryStatus.Cancelled ? DiagnosticOutcome.Cancelled :
                        DiagnosticOutcome.Completed, DiagnosticLevel.Debug,
                        rowOperation, operation, DurationMs: rowMs) { PreviousOutcome = DiagnosticOutcome.Started });
                var analyzingRevision = entry.Revision;
                entry.Revision++;
                try
                {
                    // Keep the row owned by analysis until the result is in the
                    // journal. Admission and edit must not consume uncommitted state.
                    await store.SaveEntryAsync(session, entry).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    RestoreEntryIfOwned(session, owner, analyzingRevision, original);
                    logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Save, DiagnosticOutcome.Failed,
                        DiagnosticLevel.Warn, rowOperation, operation, Exception: error)
                    { Reason = DiagnosticReason.BATCH_STORAGE_UNAVAILABLE });
                    throw;
                }
                lock (session.Sync)
                {
                    session.ById[entry.Id] = entry;
                    session.Entries[entry.Ordinal - 1] = entry;
                }
                switch (entry.Status)
                {
                    case BatchEntryStatus.Ready: Interlocked.Increment(ref run.Ready); break;
                    case BatchEntryStatus.AuthRequired: Interlocked.Increment(ref run.AuthenticationRequired); break;
                    case BatchEntryStatus.Duplicate: Interlocked.Increment(ref run.Duplicates); break;
                    case BatchEntryStatus.Cancelled: Interlocked.Increment(ref run.Cancelled); break;
                    case BatchEntryStatus.Failed when applicationError: Interlocked.Increment(ref run.ApplicationErrors); break;
                    case BatchEntryStatus.Failed when entry.ErrorKey == "Error.Download.Unavailable": Interlocked.Increment(ref run.Unavailable); break;
                }
                Interlocked.Add(ref run.CompletedTicks, System.Diagnostics.Stopwatch.GetTimestamp() - rowStarted);
                Interlocked.Increment(ref run.Completed);
                NotifySession(session);
            }
        }
    }
    public BatchPage Page(BatchImportSession session, BatchFilter filter, string search, int page, int pageSize = 20)
    {
        pageSize = Math.Clamp(pageSize, 1, 100); search = search.Trim();
        lock (session.Sync)
        {
            var rows = session.Entries.Where(entry => Matches(entry, filter, search));
            var total = rows.Count(); var pages = Math.Max(1, (total + pageSize - 1) / pageSize); page = Math.Clamp(page, 0, pages - 1);
            return new(rows.Skip(page * pageSize).Take(pageSize).Select(entry => entry.Copy()).ToArray(), total, page, pages);
        }
    }
    private static bool Matches(BatchImportEntry entry, BatchFilter filter, string search)
        => !entry.Removed && Matches(entry.Status, filter) && (search.Length == 0 ||
            entry.Url.Contains(search, StringComparison.OrdinalIgnoreCase) || entry.Title.Contains(search, StringComparison.OrdinalIgnoreCase) || entry.Source.Contains(search, StringComparison.OrdinalIgnoreCase));

    /// <summary>Actions apply to the filtered set across pages, intersected with explicit selection. Never null/all by accident.</summary>
    public IReadOnlySet<Guid> ActionSelection(BatchImportSession session, BatchFilter filter, string search, IReadOnlySet<Guid>? selected = null)
    {
        search = search.Trim();
        lock (session.Sync) return session.Entries.Where(entry => Matches(entry, filter, search) &&
            (selected is null || selected.Count == 0 || selected.Contains(entry.Id))).Select(entry => entry.Id).ToHashSet();
    }
    private static bool Matches(BatchEntryStatus status, BatchFilter filter) => filter switch
    {
        BatchFilter.Ready => status == BatchEntryStatus.Ready, BatchFilter.Errors => status is BatchEntryStatus.Failed or BatchEntryStatus.Cancelled,
        BatchFilter.Duplicates => status == BatchEntryStatus.Duplicate, BatchFilter.Unsupported => status is BatchEntryStatus.Unsupported or BatchEntryStatus.MetadataOnly,
        BatchFilter.AuthRequired => status == BatchEntryStatus.AuthRequired, BatchFilter.Queued => status is BatchEntryStatus.AddedToQueue or BatchEntryStatus.Downloading,
        BatchFilter.Completed => status == BatchEntryStatus.Completed, _ => true
    };
    public Task EditAsync(BatchImportSession session, IReadOnlySet<Guid> ids, string? quality = null,
        PreferredVideoContainer? container = null, MediaTimeRange? range = null, bool remove = false)
    {
        var selection = ids.ToHashSet();
        return Task.Run(() => EditCoreAsync(session, selection, quality, container, range, remove));
    }
    private async Task EditCoreAsync(BatchImportSession session, IReadOnlySet<Guid> ids, string? quality,
        PreferredVideoContainer? container, MediaTimeRange? range, bool remove)
    {
        if (quality is not null && !QualityPreset.All.Any(value => value.Id == quality) || container is { } c && !Enum.IsDefined(c) || range?.Validate(null) is not null)
            throw new ArgumentException("Batch.Error.Options");
        foreach (var id in ids)
        {
            BatchImportEntry original, owner, copy;
            lock (session.Sync)
            {
                if (!session.ById.TryGetValue(id, out var entry) || entry.Removed || entry.Status is BatchEntryStatus.Analyzing or BatchEntryStatus.Validating || entry.QueueItemId is not null || entry.AdmissionPending) continue;
                original = entry.Copy(); owner = entry;
                if (remove) { entry.Removed = true; entry.Status = BatchEntryStatus.Skipped; }
                else
                {
                    if (quality is not null) { entry.Quality = quality; entry.HasExplicitQuality = true; }
                    if (container is not null) { entry.Container = container.Value; entry.HasExplicitContainer = true; }
                    if (range is not null) entry.Range = range;
                    entry.EstimatedSizeBytes = null;
                }
                entry.Revision++; copy = entry.Copy();
            }
            try { await store.SaveEntryAsync(session, copy).ConfigureAwait(false); }
            catch
            {
                // A failed journal append must not silently change the effective
                // options/removal while presentation and disk retain the old row.
                // A newer edit/analysis owns its own state and must never be undone.
                RestoreEntryIfOwned(session, owner, copy.Revision, original);
                throw;
            }
            NotifySession(session);
        }
    }
    private static void RestoreEntryIfOwned(BatchImportSession session, BatchImportEntry owner, long revision, BatchImportEntry original)
    {
        lock (session.Sync)
            if (session.ById.TryGetValue(original.Id, out var current) && ReferenceEquals(current, owner) && current.Revision == revision)
            { session.ById[original.Id] = original; session.Entries[original.Ordinal - 1] = original; }
    }
    public async Task<VideoMetadata?> MetadataAsync(BatchImportSession session, Guid id, CancellationToken token = default)
    {
        var metadata = await Task.Run(() => store.MetadataAsync(session.Id, id, token), token).ConfigureAwait(false);
        if (metadata is not null)
            lock (session.Sync) metadata.MetadataOnly = session.ById.GetValueOrDefault(id)?.Status == BatchEntryStatus.MetadataOnly;
        return metadata;
    }
    public Task<int> AddReadyAsync(BatchImportSession session, IReadOnlySet<Guid>? selected = null, CancellationToken token = default,
        IProgress<BatchOperationProgress>? progress = null)
    {
        var selection = selected?.ToHashSet();
        // Metadata deserialization, format validation, journal writes and synchronous
        // canonical queue observers must never execute on the window's context.
        var task = Task.Run(() => AddReadyCoreAsync(session, selection, token, progress), token);
        lock (sync) handoffs.Add(task);
        NotifySession(session, BatchPresentationChange.State);
        return AwaitHandoffAsync(task, session);
    }
    private async Task<int> AwaitHandoffAsync(Task<int> task, BatchImportSession session)
    {
        try { return await task.ConfigureAwait(false); }
        catch { InvalidateFailedProjection(session); throw; }
        finally { lock (sync) handoffs.Remove(task); NotifySession(session, BatchPresentationChange.State); }
    }
    private async Task<int> AddReadyCoreAsync(BatchImportSession session, IReadOnlySet<Guid>? selected, CancellationToken token,
        IProgress<BatchOperationProgress>? progress)
    {
        await destinationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await RefreshQueueCoreAsync(session, token).ConfigureAwait(false);
            await session.ReconciliationGate.WaitAsync(token).ConfigureAwait(false);
            try { return await AddReadyWithDestinationCoreAsync(session, selected, token, progress).ConfigureAwait(false); }
            finally { session.ReconciliationGate.Release(); }
        }
        finally { destinationGate.Release(); }
    }
    private async Task<int> AddReadyWithDestinationCoreAsync(BatchImportSession session, IReadOnlySet<Guid>? selected, CancellationToken token,
        IProgress<BatchOperationProgress>? progress)
    {
        var id = Guid.NewGuid();
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Admission, DiagnosticOutcome.Started, OperationId: id));
        try
        {
            var added = await AdmitRowsAsync(session, selected, token, progress).ConfigureAwait(false);
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Admission, DiagnosticOutcome.Completed, OperationId: id,
                DurationMs: (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, Counts: new(Items: added)));
            return added;
        }
        catch (Exception error)
        {
            var cancelled = error is OperationCanceledException && token.IsCancellationRequested;
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Admission,
                cancelled ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Failed,
                cancelled ? DiagnosticLevel.Info : DiagnosticLevel.Warn, id,
                DurationMs: (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, Exception: error)
                { Reason = cancelled ? null : DiagnosticReason.BATCH_QUEUE_ADMISSION_FAILED });
            throw;
        }
    }

    private async Task<int> AdmitRowsAsync(BatchImportSession session, IReadOnlySet<Guid>? selected, CancellationToken token,
        IProgress<BatchOperationProgress>? progress)
    {
        if (!session.DestinationConfirmed) throw new InvalidDataException("Batch.Error.DestinationConflict");
        var outputDirectory = session.OutputDirectory is { } destination ? DownloadOutputPolicy.NormalizeDirectory(destination) : null;
        var preparedPreset = session.PreparedPreset;
        BatchImportEntry[] entries;
        lock (session.Sync)
        {
            if (preparedPreset?.Media?.Output?.CommentOptions is not null && (selected is null || session.AutomaticRequested))
                throw new InvalidOperationException("CommentOptions.Scope");
            entries = session.Entries.Where(entry => !entry.Removed && !entry.AdmissionPending && entry.QueueItemId is null && entry.Status == BatchEntryStatus.Ready && (selected is null || selected.Contains(entry.Id))).Select(entry => entry.Copy()).ToArray();
            foreach (var entry in entries) session.ById[entry.Id].Status = BatchEntryStatus.Validating;
        }
        var added = 0; var processed = 0;
        progress?.Report(new("Add", 0, entries.Length));
        try
        {
        // Bounded handoff chunks: one canonical event/save per chunk, never a second download scheduler.
        foreach (var chunk in entries.Chunk(100))
        {
            var candidates = new List<(BatchImportEntry Entry, DownloadQueueItem Item)>();
            foreach (var entry in chunk)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var metadata = await store.MetadataAsync(session.Id, entry.Id, token) ?? throw new InvalidDataException("Batch.Error.Metadata");
                    if (string.IsNullOrWhiteSpace(metadata.WebpageUrl)) metadata.WebpageUrl = entry.Url;
                    LocalVodSearch.RequireYoutubeIdentity(entry.ExpectedYoutubeMediaId, entry.Url, metadata);
                    var (qualityId, container) = ResolveEntryOptions(entry, session.DefaultQuality, session.DefaultContainer, preparedPreset);
                    var quality = QualityPreset.Find(qualityId);
                    var subtitles = preparedPreset?.Subtitles ?? settings.Current.SubtitleDefaults;
                    var sponsor = preparedPreset?.SponsorBlock ?? settings.Current.SponsorBlockDefaults;
                    var item = DownloadPreparation.PrepareVideo(metadata, quality, container, entry.Range,
                        subtitles, sponsor, preparedPreset, preparedPreset?.SubtitleLevel
                            ?? ModernTubeDownloader.Core.YtDlp.YtDlpConfigurationLevel.Global);
                    item.Id = entry.Id; // Stable durable operation identity, including terminal queue jobs.
                    item.ExpectedYoutubeMediaId = entry.ExpectedYoutubeMediaId;
                    item.OutputDirectory = outputDirectory;
                    candidates.Add((entry, item));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { BatchImportEntry failed; lock (session.Sync) { var row = session.ById[entry.Id]; row.Status = BatchEntryStatus.Failed; row.ErrorKey = "Batch.Error.Options"; row.Revision++; failed = row.Copy(); } logger.Error("Batch queue preparation failed for entry " + entry.Id, ex); await store.SaveEntryAsync(session, failed); NotifySession(session); }
            }
            if (candidates.Count == 0)
            {
                processed += chunk.Length;
                progress?.Report(new("Add", processed, entries.Length));
                continue;
            }
            var intent = new List<BatchImportEntry>(candidates.Count);
            lock (session.Sync)
                foreach (var candidate in candidates)
                {
                    var row = session.ById[candidate.Entry.Id];
                    row.AdmissionPending = true;
                    row.Revision++;
                    intent.Add(row.Copy());
                }
            // The canonical ID is durable before admission can notify the scheduler.
            // A crash with no surviving queue/history evidence requires a review.
            await store.SaveEntriesAsync(session, intent, token, durable: true).ConfigureAwait(false);
            var result = queue.AddRangeSkippingDuplicates(candidates.Select(value => value.Item).ToArray());
            added += result.Added;
            var queueIds = queue.Snapshot().Select(item => item.Id).ToHashSet();
            var updates = new List<BatchImportEntry>();
            foreach (var candidate in candidates)
            {
                BatchImportEntry updated;
                lock (session.Sync)
                { updated = session.ById[candidate.Entry.Id]; updated.EstimatedSizeBytes = candidate.Item.EstimatedSizeBytes; if (queueIds.Contains(candidate.Item.Id)) { updated.QueueItemId = candidate.Item.Id; updated.Status = BatchEntryStatus.AddedToQueue; } else updated.Status = BatchEntryStatus.Duplicate; updated.Revision++; updated = updated.Copy(); }
                updates.Add(updated);
            }
            // Preserve runtime links even when the checkpoint pauses storage. In
            // that case the durable intent still prevents a repeat on restart.
            await queue.CheckpointBeforeStartAsync(CancellationToken.None).ConfigureAwait(false);
            foreach (var update in updates) update.AdmissionPending = false;
            await store.SaveEntriesAsync(session, updates, CancellationToken.None, durable: true).ConfigureAwait(false);
            lock (session.Sync)
                foreach (var update in updates) session.ById[update.Id].AdmissionPending = false;
            NotifySession(session);
            processed += chunk.Length; progress?.Report(new("Add", processed, entries.Length));
        }
        return added;
        }
        finally
        {
            var resets = new List<BatchImportEntry>();
            foreach (var entry in entries)
            {
                BatchImportEntry? reset = null;
                lock (session.Sync) { var row = session.ById[entry.Id]; if (row.Status == BatchEntryStatus.Validating) { row.Status = BatchEntryStatus.Ready; row.Revision++; reset = row.Copy(); } }
                if (reset is not null) resets.Add(reset);
            }
            if (resets.Count > 0) { await store.SaveEntriesAsync(session, resets).ConfigureAwait(false); NotifySession(session); }
        }
    }
    public Task RefreshQueueAsync(BatchImportSession session, CancellationToken token = default)
        => Task.Run(() => RefreshQueueCoreAsync(session, token), token);
    private async Task RefreshQueueCoreAsync(BatchImportSession session, CancellationToken token)
    {
        await session.ReconciliationGate.WaitAsync(token).ConfigureAwait(false);
        try { await ReconcileQueueCoreAsync(session, token).ConfigureAwait(false); }
        finally { session.ReconciliationGate.Release(); }
    }
    private async Task ReconcileQueueCoreAsync(BatchImportSession session, CancellationToken token)
    {
        // An unreadable canonical store must never be interpreted as an empty queue.
        if (queue.LoadFailed) return;
        var updates = new List<BatchImportEntry>();
        BatchImportEntry[] entries;
        lock (session.Sync)
            entries = session.Entries.Where(value => value.QueueItemId is not null ||
                !value.Removed && (value.AdmissionPending || value.Status == BatchEntryStatus.Ready)).Select(value => value.Copy()).ToArray();
        if (entries.Length > 0)
        {
            // Only the stable operation ID or an already persisted explicit link
            // can establish ownership. URL/destination equality can only deduplicate.
            var requested = entries.Select(row => row.QueueItemId ?? row.Id).ToHashSet();
            var jobs = queue.ProgressSnapshot(requested).ToDictionary(item => item.Id);
            IReadOnlySet<Guid>? completedHistory = null;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                var id = entry.QueueItemId ?? entry.Id;
                var linkedId = entry.QueueItemId;
                var status = entry.Status;
                var error = entry.ErrorKey;
                var uncertain = entry.AdmissionPending;
                if (jobs.TryGetValue(id, out var item))
                {
                    linkedId = id;
                    uncertain = false;
                    status = item.Status switch
                    {
                        DownloadStatus.Completed => BatchEntryStatus.Completed,
                        DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial or DownloadStatus.Interrupted => BatchEntryStatus.Failed,
                        DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing => BatchEntryStatus.Downloading,
                        _ => BatchEntryStatus.AddedToQueue
                    };
                    if (error == "Batch.Error.QueueMissing" || status == BatchEntryStatus.Completed) error = null;
                }
                else if (status != BatchEntryStatus.Completed && (linkedId is not null || uncertain || status == BatchEntryStatus.Ready))
                {
                    completedHistory ??= completedHistoryIds?.Invoke();
                    if (ObservedCompleted(id) || completedHistory?.Contains(id) == true)
                    {
                        linkedId = id;
                        status = BatchEntryStatus.Completed;
                        error = null;
                        uncertain = false;
                    }
                    else if (linkedId is not null || uncertain)
                    {
                        status = BatchEntryStatus.Failed;
                        error = "Batch.Error.QueueMissing";
                        uncertain = true;
                    }
                }
                if (status == entry.Status && linkedId == entry.QueueItemId && error == entry.ErrorKey && uncertain == entry.AdmissionPending) continue;
                lock (session.Sync)
                {
                    var current = session.ById[entry.Id];
                    if (current.Revision != entry.Revision || current.Status != entry.Status) continue;
                    var row = current.Copy();
                    row.QueueItemId = linkedId;
                    row.Status = status;
                    row.ErrorKey = error;
                    row.AdmissionPending = uncertain;
                    row.Revision = ++current.Revision;
                    updates.Add(row);
                }
            }
        }
        if (updates.Count > 0)
        {
            // Publish status only after the journal is durable. A failed append must
            // remain retryable rather than letting a terminal manifest outrun its rows.
            if (updates.Any(value => value.QueueItemId is not null && !value.AdmissionPending) && queue.Storage.State.IsBlocked)
                await queue.CheckpointBeforeStartAsync(token).ConfigureAwait(false);
            await store.SaveEntriesAsync(session, updates, token).ConfigureAwait(false);
            lock (session.Sync)
                foreach (var updated in updates)
                    if (session.ById[updated.Id].Revision == updated.Revision)
                    { session.ById[updated.Id] = updated; session.Entries[updated.Ordinal - 1] = updated; }
            NotifySession(session);
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Match, DiagnosticOutcome.Completed, OperationId: Guid.NewGuid(),
                Counts: new(Items: updates.Count, Queue: updates.Count(row => row.QueueItemId is not null),
                    Missing: updates.Count(row => row.AdmissionPending), Context: 2)));
        }
        var phase = CurrentWorkflowPhase(session);
        if (phase != session.WorkflowPhase || session.PendingPhaseCommit) await PersistPhaseAsync(session, phase).ConfigureAwait(false);
    }
    public Task ExportAsync(BatchImportSession session, string file, CancellationToken token = default)
        => Task.Run(() => ExportCoreAsync(session, file, token), token);
    private async Task ExportCoreAsync(BatchImportSession session, string file, CancellationToken token)
    {
        var json = Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase);
        if (!json && !Path.GetExtension(file).Equals(".csv", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Batch.Error.Format");
        file = Path.GetFullPath(file);
        var temporary = Path.Combine(Path.GetDirectoryName(file)!, ".mtd-export-" + Guid.NewGuid().ToString("N") + ".tmp");
        var owned = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                owned = true;
                await WriteExportAsync(session, stream, json, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, file, overwrite: false);
            owned = false;
        }
        finally
        {
            if (owned)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { logger.Error("Could not remove the temporary Batch export.", error); }
            }
        }
    }

    private static async Task WriteExportAsync(BatchImportSession session, Stream stream, bool json, CancellationToken token)
    {
        if (json)
        {
            await using var writer = new Utf8JsonWriter(stream, new() { Indented = true }); writer.WriteStartArray();
            foreach (var entry in session.Snapshot())
            {
                token.ThrowIfCancellationRequested(); writer.WriteStartObject(); writer.WriteString("url", BatchImportParser.ExportUrl(entry.Url));
                writer.WriteString("quality", entry.Quality); writer.WriteString("container", entry.Container.ToString());
                writer.WriteString("title", entry.Title); writer.WriteString("status", entry.Status.ToString()); writer.WriteString("source", entry.Source); writer.WriteString("errorCode", entry.ErrorKey);
                if (entry.Range.Start is { } start) writer.WriteNumber("start", start.TotalSeconds); if (entry.Range.End is { } end) writer.WriteNumber("end", end.TotalSeconds);
                writer.WriteEndObject();
                if (writer.BytesPending > 81920) await writer.FlushAsync(token);
            }
            writer.WriteEndArray(); await writer.FlushAsync(token);
        }
        else
        {
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteLineAsync("url,quality,container,start,end,status,title,errorCode,source".AsMemory(), token);
            foreach (var entry in session.Snapshot())
            {
                token.ThrowIfCancellationRequested();
                var fields = new[] { BatchImportParser.ExportUrl(entry.Url), entry.Quality, entry.Container.ToString(), entry.Range.Start?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", entry.Range.End?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", entry.Status.ToString(), entry.Title, entry.ErrorKey ?? "", entry.Source };
                await writer.WriteLineAsync(string.Join(',', fields.Select(Csv)).AsMemory(), token);
            }
        }
        static string Csv(string value) => "\"" + (value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" : "") + value.Replace("\"", "\"\"") + "\"";
    }
    public Task StopAsync()
    { lock (sync) return stopping ??= StopCoreAsync(); }
    private async Task StopCoreAsync()
    {
        StopObservingQueue();
        await CancelAsync();
        Task[] pending; BatchImportSession[] sessions;
        lock (sync) { pending = handoffs.ToArray(); sessions = loaded.Values.ToArray(); }
        try { await Task.WhenAll(pending.Append(reconciliation)).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* Cancelled handoffs have finished their admitted chunk's checkpoint. */ }
        foreach (var session in sessions) await RefreshQueueAsync(session).ConfigureAwait(false);
    }
    public void Dispose() { StopObservingQueue(); lock (sync) { automaticCancellation?.Cancel(); analysisCancellation?.Cancel(); } }
}
