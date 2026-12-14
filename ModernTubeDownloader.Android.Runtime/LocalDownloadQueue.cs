using Android.Content;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

public enum QueueCheckpoint { Claimed, Transfer, Verified, Journaled, Published }

public sealed record QueueProgress(DownloadAttempt Owner, RuntimeStage Phase, DownloadTransfer? Transfer);

public sealed record LocalQueueSnapshot(bool Ready, bool Paused, string? Error, long Revision,
    IReadOnlyList<LocalDownloadJob> Jobs, QueueProgress? Progress);

public sealed class LocalDownloadQueue
{
    private readonly RuntimeSession runtime;
    private readonly LocalQueuePublisher publisher;
    private readonly Lazy<Task> opening;
    private readonly SemaphoreSlim runtimeSlot = new(1, 1);
    private readonly object stateGate = new();
    private readonly object updateGate = new();
    private readonly Action<QueueCheckpoint, DownloadAttempt>? checkpoint;
    private LocalQueueStore? store;
    private LocalQueueSnapshot snapshot = new(false, true, null, 0, [], null);
    private CancellationTokenSource? activeCancellation;
    private DownloadAttempt? active;
    private bool foreground, pumpRunning;

    public LocalDownloadQueue(Context context, RuntimeSession runtime,
        Action<QueueCheckpoint, DownloadAttempt>? checkpoint = null, bool qualification = false)
    {
        this.runtime = runtime;
        this.checkpoint = checkpoint;
        var files = context.ApplicationContext!.FilesDir!.AbsolutePath;
        if (qualification) files = Path.Combine(files, "queue-qualification");
        publisher = new LocalQueuePublisher(files);
        opening = new Lazy<Task>(() => Task.Run(() => Open(files)));
        runtime.Changed += OnRuntimeChanged;
    }

    public event Action? Changed;
    public LocalQueueSnapshot Snapshot => Volatile.Read(ref snapshot);

    public Task OpenAsync() => opening.Value;

    public void SetForeground(bool visible)
    {
        lock (stateGate) foreground = visible;
        if (visible) Schedule();
    }

    public Task WarmRuntimeAsync() => WithRuntimeAsync(runtime.InitializeAsync);

    public Task AnalyzeAsync(string source, string? fixture = null) =>
        WithRuntimeAsync(() => fixture is null ? runtime.AnalyzeAsync(source) : runtime.AnalyzeFixtureForQueueAsync(fixture));

    private async Task WithRuntimeAsync(Func<Task> action)
    {
        if (!await runtimeSlot.WaitAsync(0).ConfigureAwait(false)) throw new InvalidOperationException("QUEUE_RUNTIME_BUSY");
        try { await action().ConfigureAwait(false); }
        finally
        {
            runtimeSlot.Release();
            Schedule();
        }
    }

    public Task EnqueueAsync(Guid jobId, string source, VideoMetadata metadata, bool audio, string selection,
        bool subtitles, string? fixture = null)
    {
        var request = runtime.PrepareJob(jobId, source, metadata, audio, selection, subtitles, fixture);
        return ChangeAsync(db => db.Add(request));
    }

    public Task MoveAsync(Guid id, bool earlier) => ChangeAsync(db => db.Move(id, earlier));

    public Task RemoveAsync(Guid id) => ChangeAsync(db => db.Remove(id));

    public Task RetryAsync(Guid id) => ChangeAsync(db => db.Retry(id), enable: true);

    public async Task ResumeAsync()
    {
        await OpenAsync().ConfigureAwait(false);
        var db = store ?? throw new InvalidOperationException(Snapshot.Error ?? "QUEUE_OPEN_FAILED");
        await Task.Run(() =>
        {
            lock (updateGate)
            {
                bool reconcile;
                lock (stateGate) reconcile = Snapshot.Error is not null && active is null;
                // Read the database even when a write failure prevented the UI from seeing a durable claim.
                if (reconcile) Recover(db);
                Refresh(db, state => state with { Paused = false, Error = null });
            }
        }).ConfigureAwait(false);
        Schedule();
    }

    public async Task CancelAsync(Guid id, Guid? attempt)
    {
        await OpenAsync().ConfigureAwait(false);
        var db = store ?? throw new InvalidOperationException(Snapshot.Error ?? "QUEUE_OPEN_FAILED");
        await Task.Run(() =>
        {
            lock (updateGate)
            {
                if (!db.RequestCancel(id, attempt)) return;
                lock (stateGate)
                    if (active == new DownloadAttempt(id, attempt ?? Guid.Empty)) activeCancellation?.Cancel();
                Refresh(db);
            }
        }).ConfigureAwait(false);
        Schedule();
    }

    public string? FindPublished(Guid jobId, string? expectedName = null, bool checkHash = false)
    {
        var job = store?.Read(jobId);
        if (job?.State != DownloadJobState.Completed || job.Artifact is not { } artifact ||
            (expectedName is not null && expectedName != artifact.Path)) return null;
        return publisher.Find(artifact, checkHash);
    }

    private async Task ChangeAsync(Func<LocalQueueStore, bool> change, bool enable = false)
    {
        await OpenAsync().ConfigureAwait(false);
        var db = store ?? throw new InvalidOperationException(Snapshot.Error ?? "QUEUE_OPEN_FAILED");
        await Task.Run(() =>
        {
            lock (updateGate)
            {
                if (change(db)) Refresh(db, state => enable ? state with { Paused = false } : state);
            }
        }).ConfigureAwait(false);
        Schedule();
    }

    private void Open(string files)
    {
        LocalQueueStore? opened = null;
        try
        {
            opened = new LocalQueueStore(Path.Combine(files, "local-queue.db"));
            lock (updateGate)
            {
                Recover(opened);
                var jobs = opened.ReadAll();
                store = opened;
                Update(state => state with
                {
                    Ready = true, Paused = jobs.Any(job => job.State == DownloadJobState.Queued), Jobs = jobs,
                    Revision = state.Revision + 1
                });
            }
        }
        catch (Exception error)
        {
            opened?.Dispose();
            store = null;
            Update(state => state with { Error = StoreError(error), Paused = true });
        }
    }

    private void Recover(LocalQueueStore db)
    {
        foreach (var job in db.ReadActive())
        {
            var owner = new DownloadAttempt(job.Request.JobId, job.AttemptId ?? throw new InvalidDataException("QUEUE_ATTEMPT_MISSING"));
            if (job.State == DownloadJobState.Running)
            {
                db.End(owner, DownloadJobState.Interrupted, DownloadFailure.Interrupted, "PREVIOUS_PROCESS_ENDED");
                continue;
            }

            try
            {
                var receipt = db.ReadPublication(owner) ?? throw new InvalidDataException("QUEUE_PUBLICATION_MISSING");
                if (!db.Complete(owner, publisher.Publish(owner, receipt))) throw new InvalidDataException("QUEUE_COMPLETION_LOST");
            }
            catch (InvalidDataException error)
            {
                db.End(owner, DownloadJobState.Interrupted, DownloadFailure.Output, WorkerProcess.SafeCode(error.Message));
            }
        }
    }

    private void Schedule()
    {
        lock (stateGate)
        {
            if (pumpRunning || !foreground || !Snapshot.Ready || Snapshot.Paused || Snapshot.Error is not null ||
                !Snapshot.Jobs.Any(job => job.State == DownloadJobState.Queued)) return;
            pumpRunning = true;
        }
        _ = Task.Run(PumpAsync);
    }

    private async Task PumpAsync()
    {
        var db = store!;
        await runtimeSlot.WaitAsync().ConfigureAwait(false);
        try
        {
            while (true)
            {
                lock (stateGate)
                    if (!foreground || Snapshot.Paused || Snapshot.Error is not null) return;
                if (runtime.Lease is null) await runtime.InitializeAsync().ConfigureAwait(false);
                var lease = runtime.Lease ?? throw new InvalidOperationException(runtime.Snapshot.Error ?? "QUEUE_RUNTIME_UNAVAILABLE");
                using var token = new CancellationTokenSource();
                LocalDownloadJob? job;
                DownloadAttempt owner = default;
                lock (updateGate)
                {
                    lock (stateGate)
                    {
                        if (!foreground || Snapshot.Paused) return;
                        job = db.Claim(lease);
                        if (job is not null)
                        {
                            owner = new(job.Request.JobId, job.AttemptId!.Value);
                            active = owner;
                            activeCancellation = token;
                        }
                    }
                    if (job is null)
                    {
                        Refresh(db);
                        return;
                    }
                    Refresh(db, state => state with { Progress = new(owner, RuntimeStage.Preparing, null) });
                }
                try { await ExecuteAsync(db, job, owner, token.Token).ConfigureAwait(false); }
                finally
                {
                    lock (stateGate)
                    {
                        activeCancellation = null;
                        active = null;
                    }
                }
            }
        }
        catch (Exception error)
        {
            Update(state => state with { Error = StoreError(error), Paused = true, Progress = null });
        }
        finally
        {
            runtimeSlot.Release();
            lock (stateGate) pumpRunning = false;
            Schedule();
        }
    }

    private async Task ExecuteAsync(LocalQueueStore db, LocalDownloadJob job, DownloadAttempt owner, CancellationToken token)
    {
        QueuePublication publication;
        try
        {
            checkpoint?.Invoke(QueueCheckpoint.Claimed, owner);
            token.ThrowIfCancellationRequested();
            await runtime.ExecuteJobAsync(job.Request, owner, publisher.Workspace(owner), token).ConfigureAwait(false);
            var outcome = runtime.Snapshot;
            if (outcome.Attempt != owner) throw new InvalidOperationException("QUEUE_RUNTIME_OWNERSHIP");
            if (outcome.Stage == RuntimeStage.Cancelled) throw new OperationCanceledException(token);
            if (outcome.Stage == RuntimeStage.TimedOut) throw new TimeoutException(outcome.Error ?? "WORKER_TIMEOUT");
            if (outcome.Output is not { } output || outcome.Stage != RuntimeStage.Complete)
                throw new InvalidOperationException(outcome.Error ?? "QUEUE_RUNTIME_FAILED");

            Update(state => state with { Progress = new(owner, RuntimeStage.Verifying, null) });
            checkpoint?.Invoke(QueueCheckpoint.Verified, owner);
            publication = await publisher.VerifyAsync(owner, job.Request.Plan, output, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Finish(DownloadJobState.Cancelled, DownloadFailure.Cancelled, "USER_CANCELLED");
            return;
        }
        catch (Exception error)
        {
            var code = WorkerProcess.SafeCode(error.Message);
            var kind = error switch
            {
                TimeoutException => DownloadFailure.Timeout,
                IOException or UnauthorizedAccessException or Java.IO.IOException or global::Android.Systems.ErrnoException => DownloadFailure.Storage,
                _ when code is "QUEUE_FORMAT_CHANGED" or "QUEUE_SOURCE_CHANGED" or "QUEUE_RUNTIME_CHANGED" => DownloadFailure.Incompatible,
                _ => DownloadFailure.Download
            };
            Finish(DownloadJobState.Failed, kind, code == "INVALID_CODE" ? "QUEUE_EXECUTION_FAILED" : code);
            return;
        }

        lock (updateGate)
        {
            if (!db.BeginPublication(owner, publication))
            {
                if (!token.IsCancellationRequested) throw new InvalidOperationException("QUEUE_ATTEMPT_LOST");
                Finish(DownloadJobState.Cancelled, DownloadFailure.Cancelled, "USER_CANCELLED");
                return;
            }
            Refresh(db, state => state with { Progress = null });
        }
        checkpoint?.Invoke(QueueCheckpoint.Journaled, owner);
        DownloadArtifact artifact;
        try { artifact = publisher.Publish(owner, publication); }
        catch (InvalidDataException error)
        {
            Finish(DownloadJobState.Interrupted, DownloadFailure.Output, WorkerProcess.SafeCode(error.Message));
            return;
        }
        checkpoint?.Invoke(QueueCheckpoint.Published, owner);
        lock (updateGate)
        {
            if (!db.Complete(owner, artifact)) throw new InvalidOperationException("QUEUE_COMPLETION_LOST");
            Refresh(db);
        }

        void Finish(DownloadJobState state, DownloadFailure failure, string error)
        {
            lock (updateGate)
            {
                if (!db.End(owner, state, failure, error)) throw new InvalidOperationException("QUEUE_ATTEMPT_LOST");
                Refresh(db, current => current with { Progress = null });
            }
        }
    }

    private void Refresh(LocalQueueStore db, Func<LocalQueueSnapshot, LocalQueueSnapshot>? change = null)
    {
        var jobs = db.ReadAll();
        Update(state => (change?.Invoke(state) ?? state) with { Jobs = jobs, Revision = state.Revision + 1 });
    }

    private void OnRuntimeChanged()
    {
        var update = runtime.Snapshot;
        if (update.Attempt is not { } owner || !update.Busy) return;
        Update(state => active == owner && state.Progress?.Owner == owner
            ? state with { Progress = new(owner, update.Stage, update.Transfer) }
            : state);
        if (update.Stage == RuntimeStage.Downloading && update.Transfer?.Bytes > 0)
            checkpoint?.Invoke(QueueCheckpoint.Transfer, owner);
    }

    private void Update(Func<LocalQueueSnapshot, LocalQueueSnapshot> change)
    {
        lock (stateGate)
        {
            var next = change(Snapshot);
            if (ReferenceEquals(next, Snapshot)) return;
            Volatile.Write(ref snapshot, next);
        }
        Changed?.Invoke();
    }

    private static string StoreError(Exception error)
    {
        var code = WorkerProcess.SafeCode(error.Message);
        return code.StartsWith("QUEUE_", StringComparison.Ordinal) || code.StartsWith("WORKER_", StringComparison.Ordinal)
            ? code : "QUEUE_STORAGE_FAILED";
    }
}
