using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class QueueProcessor : IDisposable
{
    private readonly DownloadQueueService queue;
    private readonly IDownloadJobExecutor executor;
    private readonly SettingsService settings;
    private readonly IAppLogger logger;
    private readonly IDownloadTiming timing;
    private readonly TimeProvider pacingClock;
    private readonly SemaphoreSlim signal = new(0, int.MaxValue);
    private readonly CancellationTokenSource shutdown = new();
    private readonly object activeSync = new();
    private readonly object pacingSync = new();
    private readonly Dictionary<Guid, ActiveDownload> activeDownloads = [];
    private readonly HashSet<Guid> cancellationsBeforeRegistration = [];
    private Task? loopTask;
    private (long Started, TimeSpan Delay)? pacing;
    private bool hasAdmittedItem;
    private bool wasPaused;
    private bool pacingWasEnabled;
    private int previousMinimumDelay = -1;
    private int previousMaximumDelay = -1;

    public QueueProcessor(DownloadQueueService queue, IDownloadJobExecutor executor, SettingsService settings,
        IAppLogger logger, IDownloadTiming? timing = null)
        : this(queue, executor, settings, logger, timing, TimeProvider.System)
    { }

    internal QueueProcessor(DownloadQueueService queue, IDownloadJobExecutor executor, SettingsService settings,
        IAppLogger logger, IDownloadTiming? timing, TimeProvider pacingClock)
    {
        this.queue = queue;
        this.executor = executor;
        this.settings = settings;
        this.logger = logger;
        this.timing = timing ?? new DownloadTiming();
        this.pacingClock = pacingClock;
        queue.Changed += QueueChanged;
        settings.Changed += SettingsChanged;
    }

    public Guid? ActiveItemId
    {
        get { lock (activeSync) return activeDownloads.Count == 0 ? null : activeDownloads.Keys.First(); }
    }

    public IReadOnlyCollection<Guid> ActiveItemIds
    {
        get { lock (activeSync) return activeDownloads.Keys.ToArray(); }
    }

    internal int ActiveCount { get { lock (activeSync) return activeDownloads.Count; } }

    /// <summary>The scheduler's transient next admission time, only while pacing is the actual gate.</summary>
    public DateTimeOffset? NextAdmissionAt => RemainingAdmissionDelay is { } remaining ? timing.UtcNow + remaining : null;

    public TimeSpan? RemainingAdmissionDelay
    {
        get
        {
            if (queue.IsPaused || !settings.Current.EnableInterDownloadDelay ||
                !queue.Snapshot().Any(item => item.Status == DownloadStatus.Queued)) return null;
            lock (activeSync)
                if (activeDownloads.Count >= Math.Clamp(settings.Current.MaxSimultaneousDownloads, 1, 3)) return null;
            return ReadPacingDelay();
        }
    }

    public void Start()
    {
        if (loopTask is not null)
            return;
        loopTask = Task.Run(ProcessLoopAsync);
        Wake();
    }

    public bool CancelActive(Guid id)
    {
        lock (activeSync)
        {
            if (activeDownloads.TryGetValue(id, out var active))
            {
                active.Cancellation.Cancel();
                return true;
            }

            // TryTakeNext publishes Waiting before the scheduler can register the
            // linked CTS. Remember a cancellation made in that tiny hand-off so
            // an enabled Cancel action can never silently lose the race.
            if (queue.Find(id)?.Status == DownloadStatus.Waiting)
                return cancellationsBeforeRegistration.Add(id);

            return false;
        }
    }

    public async Task StopAsync()
    {
        shutdown.Cancel();
        lock (activeSync)
            foreach (var active in activeDownloads.Values)
                active.Cancellation.Cancel();
        Wake();
        if (loopTask is not null)
        {
            try { await loopTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logger.Error("The queue scheduler ended unexpectedly during shutdown.", ex); }
        }
    }

    private async Task ProcessLoopAsync()
    {
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                if (queue.IsPaused)
                {
                    wasPaused = true;
                    SetPacingDelay(null);
                    await signal.WaitAsync(shutdown.Token).ConfigureAwait(false);
                    continue;
                }
                var pacingEnabled = settings.Current.EnableInterDownloadDelay;
                var minimumDelay = settings.Current.MinimumInterDownloadDelaySeconds;
                var maximumDelay = settings.Current.MaximumInterDownloadDelaySeconds;
                if (wasPaused || pacingWasEnabled != pacingEnabled ||
                    previousMinimumDelay != minimumDelay || previousMaximumDelay != maximumDelay)
                {
                    SetPacingDelay(pacingEnabled && hasAdmittedItem
                        ? timing.NextAdmissionDelay(minimumDelay, maximumDelay)
                        : null);
                    wasPaused = false;
                    pacingWasEnabled = pacingEnabled;
                    previousMinimumDelay = minimumDelay;
                    previousMaximumDelay = maximumDelay;
                }
                var (wait, scheduled) = ScheduleAvailableDownloads();
                if (scheduled && wait is { } scheduledDelay)
                    await WaitForScheduledAdmissionAsync(scheduledDelay).ConfigureAwait(false);
                else if (wait is { } delay && delay > TimeSpan.Zero)
                    await signal.WaitAsync(delay, shutdown.Token).ConfigureAwait(false);
                else
                    await signal.WaitAsync(shutdown.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
        finally
        {
            Task[] remaining;
            lock (activeSync)
            {
                foreach (var active in activeDownloads.Values)
                    active.Cancellation.Cancel();
                remaining = activeDownloads.Values.Select(active => active.Task).ToArray();
            }
            await Task.WhenAll(remaining).ConfigureAwait(false);
        }
    }

    private async Task WaitForScheduledAdmissionAsync(TimeSpan delay)
    {
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
        var wake = signal.WaitAsync(owner.Token);
        // Re-evaluate long waits after clock adjustments without materializing queue pages.
        var timer = timing.DelayAsync(delay <= TimeSpan.FromSeconds(30) ? delay : TimeSpan.FromSeconds(30), owner.Token);
        try { await await Task.WhenAny(wake, timer).ConfigureAwait(false); }
        finally
        {
            owner.Cancel();
            try { await Task.WhenAll(wake, timer).ConfigureAwait(false); }
            catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        }
    }

    private (TimeSpan? Wait, bool Scheduled) ScheduleAvailableDownloads()
    {
        while (!shutdown.IsCancellationRequested && !queue.IsPaused)
        {
            var limit = Math.Clamp(settings.Current.MaxSimultaneousDownloads, 1, 3);
            lock (activeSync)
            {
                // Lowering the setting never kills existing jobs; it only closes
                // the admission gate until the active count drops below the limit.
                if (activeDownloads.Count >= limit)
                    return (null, false);
            }

            if (settings.Current.EnableInterDownloadDelay && ReadPacingDelay() is { } remaining)
                return (remaining, false);

            var now = timing.UtcNow;
            var item = queue.TryTakeNext(now, out var nextScheduledStart);
            if (item is null)
                return nextScheduledStart is { } scheduledStart ? (scheduledStart - now, true) : (null, false);

            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            var active = new ActiveDownload(cancellation);
            lock (activeSync)
            {
                activeDownloads.Add(item.Id, active);
                if (cancellationsBeforeRegistration.Remove(item.Id))
                    cancellation.Cancel();
                active.Task = Task.Run(() => ProcessItemAsync(item, active));
            }
            hasAdmittedItem = true;
            if (settings.Current.EnableInterDownloadDelay)
            {
                var delay = timing.NextAdmissionDelay(settings.Current.MinimumInterDownloadDelaySeconds,
                    settings.Current.MaximumInterDownloadDelaySeconds);
                SetPacingDelay(delay);
                logger.Info($"Admission paced QueueItemId={item.Id} DelayMs={delay.TotalMilliseconds:F0} Concurrency={limit}");
            }
            else SetPacingDelay(null);
        }
        return (null, false);
    }

    private async Task ProcessItemAsync(DownloadQueueItem item, ActiveDownload active)
    {
        var executionStarted = false;
        try
        {
            var workflow = YtDlpJobOptions.MediaForEditing(item)?.Workflow;
            var transfer = workflow?.Transfer;
            var maxAttempts = item.PlaylistJoin is null && settings.Current.RetryFailedDownloads && !YtDlpTransferPolicy.ControlsRetries(transfer) &&
                workflow?.Network?.ExtractorRetries is null && workflow?.Network?.RequiresRouteReview != true
                ? 1 + settings.Current.AdditionalRetryAttempts : 1;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                active.Cancellation.Token.ThrowIfCancellationRequested();
                queue.Storage.ThrowIfBlocked();
                queue.Update(item.Id, current =>
                {
                    current.AttemptCount = attempt;
                    current.MaximumAttempts = maxAttempts;
                    current.RetryDelaySeconds = 0;
                    if (transfer?.Part == false || !(transfer?.Continue ?? settings.Current.ResumeInterruptedDownloads))
                        current.TemporaryFiles.Clear();
                    current.FinalFile = null;
                    current.ProgressPercent = 0;
                }, true, saveInBackground: false);
                await queue.CheckpointBeforeStartAsync(active.Cancellation.Token).ConfigureAwait(false);
                var started = timing.UtcNow;
                var sampleVod = logger.IsEnabled(DiagnosticLevel.Debug) ||
                    logger is FileAppLogger file && file.IsSupportEnabled(DiagnosticModule.Downloads);
                using var telemetry = sampleVod ? new VodAttemptDiagnostics(logger, item.Id, attempt, pacingClock) : null;
                logger.Info($"Download started QueueItemId={item.Id} MediaId={item.VideoId} Attempt={attempt} MaxAttempts={maxAttempts} QualityPreset={item.QualityPresetId} Container={item.PreferredVideoContainer} VideoFormatId={item.SelectedFormats?.VideoFormatId ?? "unresolved"} AudioFormatId={item.SelectedFormats?.AudioFormatId ?? "none"}");
                try
                {
                    using var correlation = ProcessLogContext.Begin(item.Id, attempt, "download", telemetry);
                    queue.Storage.ThrowIfBlocked();
                    executionStarted = true;
                    await executor.ExecuteAsync(item, (update, persist) =>
                    {
                        queue.Update(item.Id, update, persist);
                        telemetry?.SetPhase(item.Status);
                    }, active.Cancellation.Token).ConfigureAwait(false);
                    if (item.FailureMessageKey is not null || item.FailureTechnicalSummary is not null ||
                        item.FailureCategory is not null || item.FailureHttpStatus is not null) queue.Update(item.Id, current =>
                    {
                        current.FailureMessageKey = null;
                        current.FailureTechnicalSummary = null;
                        current.FailureCategory = null;
                        current.FailureHttpStatus = null;
                    }, true);
                    telemetry?.Finish(item.Status == DownloadStatus.Cancelled ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Completed);
                    logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Run, DiagnosticOutcome.Completed,
                        OperationId: item.Id, DurationMs: (long)(timing.UtcNow - started).TotalMilliseconds,
                        Counts: new(Items: attempt, Code: (int)item.Status)));
                    return;
                }
                catch (OperationCanceledException) { telemetry?.Finish(DiagnosticOutcome.Cancelled); throw; }
                catch (StoragePausedException) { throw; }
                catch (Exception ex)
                {
                    telemetry?.Finish(DiagnosticOutcome.Failed);
                    queue.ReportStorageFailure(ex);
                    var stage = item.Status;
                    var failure = DownloadFailureClassifier.Classify(ex, stage);
                    // The native diagnostic carries the status but not a trusted Retry-After.
                    // Leave a rate-limited VOD stopped for explicit retry.
                    var retry = failure.Retryable && failure.HttpStatus != 429 && attempt < maxAttempts;
                    logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                        item.Id, DurationMs: (long)(timing.UtcNow - started).TotalMilliseconds, Exception: ex,
                        Counts: new(Items: attempt, Total: maxAttempts, Code: (int)failure.Category, HttpStatus: failure.HttpStatus,
                            ExitCode: failure.ExitCode, Context: (int)stage, Quality: QualityPreset.Find(item.QualityPresetId).MaximumHeight,
                            Container: (int)item.PreferredVideoContainer)));
                    if (!retry)
                    {
                        queue.Update(item.Id, current =>
                        {
                            current.Status = DownloadStatus.Failed;
                            current.StatusMessage = "Failed";
                            current.StatusMessageKey = "Queue.Detail.Failed";
                            current.ErrorMessage = failure.Category.ToString();
                            current.FailureMessageKey = failure.UserMessageKey;
                            current.FailureTechnicalSummary = failure.TechnicalSummary;
                            current.FailureCategory = failure.Category.ToString();
                            current.FailureHttpStatus = failure.HttpStatus;
                            current.SpeedBytesPerSecond = null;
                            current.Eta = null;
                            current.CompletedAt = DateTimeOffset.Now;
                        }, true);
                        logger.Warning($"Download exhausted QueueItemId={item.Id} Attempt={attempt} MaxAttempts={maxAttempts} FailureCategory={failure.Category}");
                        return;
                    }
                    var delay = timing.RetryDelay(attempt, failure.Category);
                    queue.Update(item.Id, current =>
                    {
                        current.Status = DownloadStatus.Waiting;
                        current.StatusMessage = "Waiting to retry";
                        current.StatusMessageKey = "Queue.Detail.RetryWaiting";
                        current.RetryDelaySeconds = (int)Math.Ceiling(delay.TotalSeconds);
                        current.FailureMessageKey = failure.UserMessageKey;
                        current.FailureTechnicalSummary = failure.TechnicalSummary;
                        current.FailureCategory = failure.Category.ToString();
                        current.FailureHttpStatus = failure.HttpStatus;
                        current.SpeedBytesPerSecond = null;
                        current.Eta = null;
                    }, true);
                    logger.Warning($"Retry scheduled QueueItemId={item.Id} Attempt={attempt} MaxAttempts={maxAttempts} FailureCategory={failure.Category} DelayMs={delay.TotalMilliseconds:F0}");
                    await timing.DelayAsync(delay, active.Cancellation.Token).ConfigureAwait(false);
                    logger.Info($"Retry starting QueueItemId={item.Id} Attempt={attempt + 1} MaxAttempts={maxAttempts}");
                }
            }
        }
        catch (Exception error) when (error is StoragePausedException || !executionStarted && queue.Storage.State.IsBlocked)
        {
            queue.Update(item.Id, current =>
            {
                current.Status = executionStarted ? DownloadStatus.Interrupted : DownloadStatus.Queued;
                current.StatusMessageKey = "Queue.Detail.StoragePaused";
                current.SpeedBytesPerSecond = null;
                current.Eta = null;
            }, true);
        }
        catch (OperationCanceledException)
        {
            queue.Update(item.Id, queueItem =>
            {
                queueItem.Status = shutdown.IsCancellationRequested ? DownloadStatus.Interrupted : DownloadStatus.Cancelled;
                queueItem.StatusMessage = queueItem.Status.ToString();
                queueItem.StatusMessageKey = shutdown.IsCancellationRequested ? "Queue.Detail.Interrupted" : "Queue.Detail.Cancelled";
                queueItem.ErrorMessage = null;
                queueItem.FailureMessageKey = null;
                queueItem.FailureTechnicalSummary = null;
                queueItem.FailureCategory = null;
                queueItem.FailureHttpStatus = null;
                queueItem.RetryDelaySeconds = 0;
                queueItem.SpeedBytesPerSecond = null;
                queueItem.Eta = null;
                queueItem.CompletedAt = shutdown.IsCancellationRequested ? null : DateTimeOffset.Now;
            }, true);
            logger.Info($"Queue processing cancelled: {item.Id}.");
        }
        catch (Exception ex)
        {
            queue.ReportStorageFailure(ex);
            var stage = item.Status;
            var failure = DownloadFailureClassifier.Classify(ex, stage);
            queue.Update(item.Id, current =>
            {
                current.Status = DownloadStatus.Failed;
                current.StatusMessageKey = "Queue.Detail.Failed";
                current.ErrorMessage = failure.Category.ToString();
                current.FailureMessageKey = failure.UserMessageKey;
                current.FailureTechnicalSummary = failure.TechnicalSummary;
                current.FailureCategory = failure.Category.ToString();
                current.FailureHttpStatus = failure.HttpStatus;
                current.CompletedAt = DateTimeOffset.Now;
            }, true);
            logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Run, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                item.Id, Exception: ex, Counts: new(Items: item.AttemptCount, Total: item.MaximumAttempts,
                    Code: (int)failure.Category, HttpStatus: failure.HttpStatus, ExitCode: failure.ExitCode, Context: (int)stage)));
        }
        finally
        {
            try { await queue.SaveSafelyAsync().ConfigureAwait(false); }
            finally
            {
                // StopAsync must own the task until its final durable save has finished.
                lock (activeSync) activeDownloads.Remove(item.Id);
                queue.ReleaseAdmission(item.Id);
                active.Cancellation.Dispose();
                Wake();
            }
        }
    }

    private void QueueChanged(object? sender, QueueChangedEventArgs e)
    {
        if (e.Kind is QueueChangeKind.Collection or QueueChangeKind.Pause or QueueChangeKind.Order ||
            e.Kind == QueueChangeKind.Item && e.ItemId is { } id &&
            queue.Find(id)?.Status == DownloadStatus.Queued)
            Wake();
    }

    private void SettingsChanged(object? sender, EventArgs e) => Wake();

    private void Wake()
    {
        try { signal.Release(); } catch (SemaphoreFullException) { }
    }

    private TimeSpan? ReadPacingDelay()
    {
        lock (pacingSync)
        {
            if (pacing is not { } window) return null;
            var remaining = window.Delay - pacingClock.GetElapsedTime(window.Started);
            return remaining > TimeSpan.Zero ? remaining : null;
        }
    }

    private void SetPacingDelay(TimeSpan? delay)
    {
        lock (pacingSync) pacing = delay is { } duration ? (pacingClock.GetTimestamp(), duration) : null;
    }

    public void Dispose()
    {
        queue.Changed -= QueueChanged;
        settings.Changed -= SettingsChanged;
        shutdown.Dispose();
        signal.Dispose();
        lock (activeSync)
            foreach (var active in activeDownloads.Values)
                active.Cancellation.Dispose();
    }

    private sealed class ActiveDownload(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task Task { get; set; } = Task.CompletedTask;
    }
}
