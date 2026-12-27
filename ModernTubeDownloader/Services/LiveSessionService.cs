using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class LiveSessionService(LiveSessionPersistenceService persistence,
    SettingsService settings, IAppLogger logger, Func<bool>? dependencyAvailability = null)
{
    private readonly object sync = new();
    private readonly List<LiveSession> sessions = [];
    private readonly SemaphoreSlim saveGate = new(1, 1);
    private ILiveSessionCommands? commands;
    public event EventHandler? Changed;
    public bool LoadFailed => persistence.LoadFailed;
    internal int Count { get { lock (sync) return sessions.Count; } }
    public bool IsReadOnly => LoadFailed || dependencyAvailability?.Invoke() == false;
    internal HistoryService? History { get; init; }

    // The service is the UI/API boundary; only the scheduler owns worker tasks/processes.
    internal void AttachScheduler(ILiveSessionCommands scheduler)
    {
        if (commands is not null) throw new InvalidOperationException("A LIVE scheduler is already attached.");
        commands = scheduler;
    }
    public bool StopAndSave(Guid id) => commands?.StopAndSave(id) == true;
    public bool Cancel(Guid id) => commands?.Cancel(id) ?? CancelPending(id);

    internal bool HasActiveSessions { get { lock (sync) return sessions.Any(session => session.IsActive); } }

    internal LiveSession? FindNextDueCheck(DateTimeOffset now, out DateTimeOffset? nextCheck)
    {
        lock (sync)
        {
            LiveSession? earliest = null;
            foreach (var session in sessions)
            {
                if (session.State != LiveSessionState.WaitingForLive) continue;
                if (earliest is null || Nullable.Compare(session.NextCheckAt, earliest.NextCheckAt) < 0)
                    earliest = session;
            }

            nextCheck = earliest?.NextCheckAt;
            return nextCheck is null || nextCheck <= now ? earliest?.Copy() : null;
        }
    }

    public IReadOnlyList<LiveSession> Snapshot() { lock (sync) return sessions.Select(item => item.Copy()).ToArray(); }
    internal (IReadOnlyList<LiveSession> Items, int Total) ReadPage(int offset, int limit,
        Func<LiveSession, bool> matches, CancellationToken token)
    {
        lock (sync)
        {
            var result = new List<LiveSession>(limit);
            var total = 0;
            foreach (var session in sessions)
            {
                token.ThrowIfCancellationRequested();
                if (!matches(session)) continue;
                if (total++ >= offset && result.Count < limit) result.Add(session.Copy());
            }
            return (result, total);
        }
    }
    public LiveSession? Find(Guid id) { lock (sync) return sessions.Find(item => item.Id == id)?.Copy(); }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var loaded = await persistence.LoadAsync(token).ConfigureAwait(false);
        if (!IsReadOnly && History is { } history)
        {
            foreach (var session in loaded)
                if (session.State == LiveSessionState.Finalizing || session.StatusMessageKey == LivePartPublication.Publishing)
                    await LivePartPublication.RecoverAsync(session, history, logger, token).ConfigureAwait(false);
        }
        lock (sync)
        {
            sessions.Clear();
            sessions.AddRange(loaded);
            if (!IsReadOnly)
            {
                var reserved = new HashSet<(string Source, string Quality)>();
                foreach (var session in sessions)
                {
                    if (session.State is not (LiveSessionState.Pending or LiveSessionState.WaitingForLive)) continue;
                    if (!reserved.Add(RecordingKey(session.SourceUrl, session.QualityPresetId)))
                    {
                        session.State = LiveSessionState.Interrupted;
                        session.RecoveryWarningKey ??= DuplicateRecording;
                        session.NextCheckAt = null;
                    }
                    else if (session.State == LiveSessionState.WaitingForLive)
                        session.NextCheckAt = DateTimeOffset.UtcNow;
                }

                foreach (var session in sessions)
                {
                    if (!session.IsActive && session.State != LiveSessionState.Interrupted) continue;
                    session.Interrupted = true;
                    session.StopRequested = false;
                    session.State = LiveSessionState.Interrupted;
                    var key = RecordingKey(session.SourceUrl, session.QualityPresetId);
                    if (settings.Current.AutoResumeLiveAfterRestart && reserved.Add(key))
                    {
                        session.State = LiveSessionState.Pending;
                        session.ResumeCount++;
                        if (session.RecoveryWarningKey == DuplicateRecording) session.RecoveryWarningKey = null;
                    }
                    else if (reserved.Contains(key)) session.RecoveryWarningKey ??= DuplicateRecording;
                    session.CurrentSpeed = null;
                    session.AttemptCount = 0;
                    session.RetryAt = null;
                }
            }
        }
        if (!IsReadOnly) await SaveAsync(token).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public LiveSession Add(string sourceUrl, VideoMetadata? metadata, string qualityPresetId,
        LiveStartPolicy policy, bool waiting = false)
    {
        if (IsReadOnly) throw new IOException("LIVE storage or its canonical dependencies could not be loaded; preserve original files and reopen after recovery.");
        if (!YtDlpMetadataService.TryValidateSourceUrl(sourceUrl, out var url, out _))
            throw new ArgumentException("Invalid LIVE source.", nameof(sourceUrl));
        if (metadata is not null && MediaAvailabilityPolicy.Classify(metadata) is not
            (MediaAvailabilityKind.ActiveLive or MediaAvailabilityKind.Upcoming))
            throw new ArgumentException("VOD belongs to the normal download queue.", nameof(metadata));
        var session = new LiveSession
        {
            SourceUrl = url, MediaId = metadata?.Id ?? string.Empty,
            Title = metadata?.Title ?? url, Channel = metadata?.DisplayChannel ?? string.Empty,
            ThumbnailUrl = metadata?.ThumbnailUrl, SourceLiveStatus = metadata?.LiveStatus,
            QualityPresetId = QualityPreset.Find(qualityPresetId).Id, StartPolicy = policy,
            State = waiting ? LiveSessionState.WaitingForLive : LiveSessionState.Pending,
            WaitForScheduledStart = waiting, NextCheckAt = waiting ? DateTimeOffset.UtcNow : null,
            MonitoringStartedAt = waiting ? DateTimeOffset.UtcNow : null,
            ScheduledStartAt = metadata?.ReleaseTimestamp is > 0
                ? DateTimeOffset.FromUnixTimeSeconds(metadata.ReleaseTimestamp.Value) : null,
            PreservePartial = settings.Current.PreservePartialLiveOnFailure,
            ResumeEnabled = settings.Current.ResumeLiveOnFailure,
            PreservePartialOnCancel = settings.Current.PreservePartialLiveOnCancel
        };
        lock (sync)
        {
            if (HasRecordingConflict(session, session.QualityPresetId))
                throw new InvalidOperationException("A LIVE session for this source already exists.");
            sessions.Add(session);
        }
        Notify(true);
        logger.Info($"LIVE added LiveSessionId={session.Id} LiveState={session.State} LiveStartPolicy={policy}");
        return session.Copy();
    }

    internal LiveSession? TakePending()
    {
        if (IsReadOnly) return null;
        LiveSession? session;
        lock (sync)
        {
            session = sessions.Find(item => item.State == LiveSessionState.Pending);
            if (session is not null) session.State = LiveSessionState.Starting;
        }
        if (session is not null) Notify(true);
        return session;
    }

    internal void Update(Guid id, Action<LiveSession> update, bool persist = true)
    {
        LiveSession? logged = null;
        lock (sync)
        {
            var session = sessions.Find(item => item.Id == id);
            if (session is null) return;
            update(session);
            if (persist) logged = session.Copy();
        }
        if (logged is not null)
            logger.Info($"LIVE state LiveSessionId={logged.Id} LiveState={logged.State} " +
                $"LiveStartPolicy={logged.StartPolicy} ScheduledStart={logged.ScheduledStartAt:O} " +
                $"RecordingStartedAt={logged.RecordingStartedAt:O} RecordedDuration={logged.RecordedDuration} " +
                $"RecordedBytes={logged.BytesWritten} ReconnectAttempt={logged.ResumeCount} " +
                $"ResumePossible={logged.CanResume} PartIndex={logged.PartIndex} NextLiveCheckAt={logged.NextCheckAt:O}");
        Notify(persist);
    }

    public bool Resume(Guid id)
    {
        if (IsReadOnly) return false;
        bool duplicate;
        lock (sync)
        {
            var session = sessions.Find(item => item.Id == id);
            if (session?.CanResume != true) return false;
            duplicate = HasRecordingConflict(session, session.QualityPresetId);
            if (duplicate) session.RecoveryWarningKey ??= DuplicateRecording;
            else
            {
                session.State = LiveSessionState.Pending;
                session.StopRequested = false;
                session.CancelRequested = false;
                session.Interrupted = false;
                session.ResumeCount++;
                session.AttemptCount = 0;
                session.FailureCategory = null;
                session.FailureMessageKey = null;
                if (session.RecoveryWarningKey == DuplicateRecording) session.RecoveryWarningKey = null;
                session.RecordingEndedAt = null;
            }
        }
        Notify(true);
        return !duplicate;
    }

    public bool EditWaiting(Guid id, string qualityPresetId, LiveStartPolicy policy)
    {
        if (IsReadOnly) return false;
        lock (sync)
        {
            var session = sessions.Find(item => item.Id == id);
            if (session?.State != LiveSessionState.WaitingForLive) return false;
            var quality = QualityPreset.Find(qualityPresetId).Id;
            if (HasRecordingConflict(session, quality)) return false;
            session.QualityPresetId = quality;
            session.StartPolicy = policy;
        }
        Notify(true);
        return true;
    }

    private const string DuplicateRecording = "Downloads.AlreadyQueued";

    private bool HasRecordingConflict(LiveSession subject, string quality)
    {
        var key = RecordingKey(subject.SourceUrl, quality);
        return sessions.Any(item => item.Id != subject.Id &&
            (item.IsActive || item.State is LiveSessionState.Pending or LiveSessionState.WaitingForLive) &&
            RecordingKey(item.SourceUrl, item.QualityPresetId) == key);
    }

    private static (string Source, string Quality) RecordingKey(string source, string quality) =>
        (YtDlpMetadataService.TryValidateSourceUrl(source, out var url, out _) ? url : source,
            QualityPreset.Find(quality).Id);

    internal bool CancelPending(Guid id)
    {
        if (IsReadOnly) return false;
        lock (sync)
        {
            var session = sessions.Find(item => item.Id == id);
            if (session?.State is not (LiveSessionState.Pending or LiveSessionState.WaitingForLive)) return false;
            session.State = LiveSessionState.Cancelled;
            session.NextCheckAt = null;
        }
        Notify(true);
        return true;
    }

    public async Task SaveAsync(CancellationToken token = default)
    {
        await saveGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (IsReadOnly) throw new IOException("LIVE storage or its canonical dependencies could not be loaded; preserve original files and reopen after recovery.");
            await persistence.SaveAsync(Snapshot(), token).ConfigureAwait(false);
        }
        finally { saveGate.Release(); }
    }

    private void Notify(bool persist)
    {
        Changed?.Invoke(this, EventArgs.Empty);
        if (persist) _ = SaveSafelyAsync();
    }
    private async Task SaveSafelyAsync()
    {
        try { await SaveAsync().ConfigureAwait(false); }
        catch (Exception ex) { logger.Error("Could not persist LIVE sessions.", ex); }
    }
}
