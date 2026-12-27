using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

/// <summary>Captures one LIVE segment. Every retry extracts fresh metadata and
/// starts a new segment; an ffmpeg LIVE capture cannot safely append to its old
/// muxed output, so verified segments are kept as separately playable parts.</summary>
public sealed class LiveRecordingExecutor(
    SettingsService settings,
    YtDlpProcessRunner runner,
    YtDlpMetadataService metadataService,
    FfmpegService ffmpeg,
    HistoryService history,
    IAppLogger logger,
    QueueStorageSafety? storage = null) : ILiveRecordingExecutor
{
    private readonly YtDlpDownloadService downloader = new(runner, settings, logger);
    internal Func<CancellationToken, Task>? SaveSession { get; init; }

    public async Task ExecuteAsync(LiveSession live,
        Action<Action<LiveSession>, bool> update, CancellationToken cancellationToken)
    {
        ThrowIfStorageExhausted();
        if (live.StatusMessageKey == LivePartPublication.Publishing)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        try
        {
            await runner.ExecuteAuthenticationAttemptAsync(live.SourceUrl,
                () => ExecutePartAsync(live, update, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) { storage?.Report(error); throw; }
    }

    private void ThrowIfStorageExhausted()
    {
        // VOD persistence degradation alone must not stop the independent LIVE subsystem.
        if (storage?.State.Kind is StorageFailureKind.DiskFull or StorageFailureKind.InsufficientSpace)
            throw new StoragePausedException();
    }

    private async Task ExecutePartAsync(LiveSession live,
        Action<Action<LiveSession>, bool> update, CancellationToken cancellationToken)
    {
        // Auth retry wraps this entire boundary: finalize/preserve raw data before opening
        // a new part and re-extracting metadata. Never retry ffmpeg into the failed part.
        // Never reuse an expired manifest or direct media URL after a reconnect.
        var metadata = await metadataService.AnalyzeLiveAsync(live.SourceUrl, cancellationToken).ConfigureAwait(false);
        var availability = MediaAvailabilityPolicy.Classify(metadata);
        if (availability != MediaAvailabilityKind.ActiveLive)
            throw new MediaAvailabilityException(availability);
        var selection = FormatSelector.SelectLive(metadata, QualityPreset.Find(live.QualityPresetId), live.Container);
        var effectivePolicy = LiveCapturePolicy.EffectiveStartPolicy(metadata, live.StartPolicy);
        if (effectivePolicy != live.StartPolicy)
        {
            logger.Warning($"LIVE from-start unsupported; using from-now LiveSessionId={live.SessionId} MediaId={live.MediaId}");
            update(current => current.RecoveryWarningKey = "Live.FromStartUnavailable", true);
        }

        var format = selection.AudioOnly ? selection.AudioFormatId! : selection.RequiresMerge
            ? $"{selection.VideoFormatId}+{selection.AudioFormatId}" : selection.VideoFormatId!;
        var sessionRoot = OrganizerPathSafety.LocalPath(live.WorkspacePath ??
            Path.Combine(settings.Current.TemporaryDirectory, "LiveSessions", live.Id.ToString("N")));
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(sessionRoot)) != live.Id.ToString("N"))
            throw new InvalidDataException("LIVE workspace identity does not match its session.");
        update(current => current.WorkspacePath = sessionRoot, true);
        // An interrupted ffmpeg capture cannot append safely to its old muxed
        // output. Recover the previous part first, or retain its raw data in a
        // separate directory when it is not yet playable.
        var interruptedPartIndex = live.PartIndex;
        var interruptedPartDirectory = Path.Combine(sessionRoot, $"part-{interruptedPartIndex:D4}");
        if (HasRawData(interruptedPartDirectory))
        {
            var recoveryOperation = Guid.NewGuid();
            var recoveryParent = ProcessLogContext.ParentOperationId;
            using var recoveryCorrelation = ProcessLogContext.Begin(recoveryOperation, live.AttemptCount, "live-part-recovery");
            var recovered = await FinalizePartAsync(live, interruptedPartDirectory, selection)
                .ConfigureAwait(false);
            if (recovered is not null)
            {
                await RecordPartAsync(live, recovered, interruptedPartIndex, "Partial", update)
                    .ConfigureAwait(false);
                logger.Info($"LIVE interrupted part recovered LiveSessionId={live.SessionId} " +
                    $"PartIndex={interruptedPartIndex} ResumePossible=false ResumeReason=SeparateVerifiedPart");
            }
            else
            {
                var evidence = FailureEvidence.Record(logger, DiagnosticModule.Live, DiagnosticStage.Verify,
                    recoveryOperation, recoveryParent, key: "Live.RawDataPreserved", part: interruptedPartIndex);
                update(current =>
                {
                    current.RecordPartFailure(interruptedPartIndex, evidence);
                    current.PartIndex = interruptedPartIndex + 1;
                    current.RecoveryWarningKey = "Live.RawDataPreserved";
                }, true);
                logger.Warning($"LIVE interrupted raw part preserved LiveSessionId={live.SessionId} " +
                    $"PartIndex={interruptedPartIndex} ResumePossible=false ResumeReason=UnverifiedRawPart");
            }
        }
        var partIndex = live.PartIndex;
        var partDirectory = Path.Combine(sessionRoot, $"part-{partIndex:D4}");
        Directory.CreateDirectory(partDirectory);
        logger.Info($"LIVE workspace LiveSessionId={live.SessionId} ResumePossible=false " +
            $"ResumeReason=NewFfmpegCapturePart PartIndex={partIndex} ExistingParts={live.Parts.Count}");
        FileSystemUtilities.EnsureWritableDirectory(settings.Current.FinalOutputDirectory);
        var partStartedAt = DateTimeOffset.UtcNow;
        var previousDuration = live.RecordedDuration;
        update(current =>
        {
            current.State = LiveSessionState.Recording;
            current.StatusMessageKey = "Queue.Detail.RecordingLive";
            current.MediaId = metadata.Id;
            current.Title = metadata.Title;
            current.Channel = metadata.DisplayChannel;
            current.ThumbnailUrl = metadata.ThumbnailUrl;
            current.SourceLiveStatus = metadata.LiveStatus;
            current.RecordingStartedAt ??= partStartedAt;
            current.NextCheckAt = null;
        }, true);
        logger.Info($"LIVE capture started LiveSessionId={live.SessionId} LiveState=RecordingLive StartPolicy={effectivePolicy} " +
            $"ResumeAttempt={live.ResumeCount} PartIndex={partIndex} MediaId={live.MediaId} QualityPreset={live.QualityPresetId} CookieFileEnabled={settings.Current.UseCookieFile}");

        var progress = new Progress<DownloadProgress>(value => update(current =>
        {
            if (current.State != LiveSessionState.Recording) return;
            current.StatusMessageKey = "Queue.Detail.RecordingLive";
            current.BytesWritten = value.DownloadedBytes ?? current.BytesWritten;
            current.CurrentSpeed = value.SpeedBytesPerSecond;
            current.RecordedDuration = previousDuration + (DateTimeOffset.UtcNow - partStartedAt);
        }, false));
        using var sampling = new CancellationTokenSource();
        var sampleTask = SampleCaptureAsync(live, partDirectory, previousDuration, partStartedAt, update, sampling.Token);
        var partOperation = Guid.NewGuid();
        var parent = ProcessLogContext.ParentOperationId;
        using var partCorrelation = ProcessLogContext.Begin(partOperation, live.AttemptCount, "live-part");
        try
        {
            ThrowIfStorageExhausted();
            var output = await downloader.DownloadFormatAsync(live.SourceUrl, format, partDirectory, progress,
                cancellationToken, mergeOutputFormat: "mkv", liveStartPolicy: effectivePolicy,
                outputTemplate: "capture.%(ext)s").ConfigureAwait(false);
            live.RecordedDuration = previousDuration + (DateTimeOffset.UtcNow - partStartedAt);
            update(current => { current.State = LiveSessionState.Finalizing; current.StatusMessageKey = "Queue.Detail.Finalizing"; }, true);
            var finalized = await FinalizePartAsync(live, partDirectory, selection, output).ConfigureAwait(false);
            if (finalized is null)
                throw new InvalidDataException("LIVE ended without a verified playable recording; raw data remains in the session workspace.");
            await RecordPartAsync(live, finalized, partIndex, live.CancelRequested ? "Partial" : "Completed", update).ConfigureAwait(false);
            update(current =>
            {
                current.State = live.CancelRequested ? LiveSessionState.Partial : LiveSessionState.Completed;
                current.StatusMessageKey = "Queue.Detail.Completed";
                current.RecordingEndedAt = DateTimeOffset.Now;
                current.CurrentSpeed = null;
            }, true);
        }
        catch (OperationCanceledException) when (live.StopRequested || live.CancelRequested && live.PreservePartialOnCancel)
        {
            live.RecordedDuration = previousDuration + (DateTimeOffset.UtcNow - partStartedAt);
            update(current => { current.State = LiveSessionState.Finalizing; current.StatusMessageKey = "Queue.Detail.Finalizing"; }, true);
            var finalized = await FinalizePartAsync(live, partDirectory, selection).ConfigureAwait(false);
            if (finalized is not null)
            {
                await RecordPartAsync(live, finalized, partIndex, live.CancelRequested ? "Partial" : "Completed", update).ConfigureAwait(false);
                update(current =>
                {
                    current.State = live.CancelRequested ? LiveSessionState.Partial : LiveSessionState.Completed;
                    current.StatusMessageKey = "Live.StoppedAndSaved";
                    current.RecordingEndedAt = DateTimeOffset.Now;
                    current.CurrentSpeed = null;
                }, true);
            }
            else
            {
                var evidence = FailureEvidence.Record(logger, DiagnosticModule.Live, DiagnosticStage.Verify, partOperation, parent,
                    key: "Live.NoDataToSave", part: partIndex);
                update(current =>
                {
                    current.RecordPartFailure(partIndex, evidence);
                    current.State = HasRawData(partDirectory) ? LiveSessionState.Partial : LiveSessionState.Failed;
                    current.StatusMessageKey = HasRawData(partDirectory) ? "Queue.Detail.Partial" : "Live.NoDataToSave";
                    current.RecordingEndedAt = DateTimeOffset.Now;
                    current.CurrentSpeed = null;
                    current.RecoveryWarningKey = "Live.RawDataPreserved";
                }, true);
            }
        }
        catch (OperationCanceledException)
        {
            // A shutdown is not a user stop. Keep the raw workspace for the next
            // launch; LiveRecordingScheduler marks the session Interrupted.
            throw;
        }
        catch (Exception error) when (live.StatusMessageKey != LivePartPublication.Publishing)
        {
            var failure = DownloadFailureClassifier.Classify(error, isLiveCapture: true);
            var evidence = FailureEvidence.Record(logger, DiagnosticModule.Live, DiagnosticStage.Run, partOperation, parent,
                error, failure, attempt: live.AttemptCount, max: live.MaximumAttempts, part: partIndex);
            update(current => current.RecordPartFailure(partIndex, evidence), true);
            var storageFailure = error is StoragePausedException || StorageFailureClassifier.Classify(error) != StorageFailureKind.None;
            storage?.Report(error);
            live.RecordedDuration = previousDuration + (DateTimeOffset.UtcNow - partStartedAt);
            update(current => { current.State = LiveSessionState.Finalizing; current.StatusMessageKey = "Queue.Detail.Finalizing"; }, true);
            // Do not start a fresh remux on the same exhausted volume. Keep raw
            // fragments for the existing explicit recovery path after space is freed.
            var finalized = storageFailure ? null : await FinalizePartAsync(live, partDirectory, selection).ConfigureAwait(false);
            if (finalized is not null)
                await RecordPartAsync(live, finalized, partIndex, "Partial", update).ConfigureAwait(false);
            if (finalized is not null || HasRawData(partDirectory))
            {
                update(current =>
                {
                    current.PartIndex = partIndex + 1;
                    current.RecoveryWarningKey = finalized is null ? "Live.RawDataPreserved" : null;
                }, true);
            }
            if (!storageFailure && !live.PreservePartial &&
                live.AttemptCount >= live.MaximumAttempts)
            {
                RemoveRawWorkspace(live, logger);
                update(current => current.RecoveryWarningKey = null, true);
            }
            throw;
        }
        finally
        {
            sampling.Cancel();
            await sampleTask.ConfigureAwait(false);
        }
    }

    private static async Task SampleCaptureAsync(LiveSession live, string directory, TimeSpan previousDuration,
        DateTimeOffset started, Action<Action<LiveSession>, bool> update, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var last = 0L;
        var verifiedBytes = live.Parts.Where(File.Exists).Sum(path => new FileInfo(path).Length);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lastSample = TimeSpan.Zero;
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                long bytes;
                try { bytes = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                    .Where(IsMediaCandidate).Sum(path => new FileInfo(path).Length); }
                catch (IOException) { continue; }
                var elapsed = clock.Elapsed;
                var speed = Math.Max(0, bytes - last) / Math.Max(.01, (elapsed - lastSample).TotalSeconds);
                last = bytes; lastSample = elapsed;
                update(current =>
                {
                    if (current.State != LiveSessionState.Recording) return;
                    current.BytesWritten = verifiedBytes + bytes;
                    current.CurrentSpeed = speed;
                    current.RecordedDuration = previousDuration + (DateTimeOffset.UtcNow - started);
                }, false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task<ArtifactInput?> FinalizePartAsync(LiveSession live,
        string partDirectory, FormatSelection selection, string? preferredFile = null)
    {
        ThrowIfStorageExhausted();
        var candidates = Directory.EnumerateFiles(partDirectory, "capture.*", SearchOption.TopDirectoryOnly)
            .Where(IsMediaCandidate)
            .OrderByDescending(path => path == preferredFile)
            .ThenByDescending(path => new FileInfo(path).Length)
            .ToArray();
        foreach (var candidate in candidates)
        {
            if (new FileInfo(candidate).Length == 0) continue;
            var probe = await ffmpeg.TryProbeMediaAsync(candidate).ConfigureAwait(false);
            if (probe is null || !probe.HasAudio || !selection.AudioOnly && !probe.HasVideo)
                continue;
            var recovered = Path.Combine(partDirectory, $"recovered.{Guid.NewGuid():N}.mkv");
            try
            {
                ThrowIfStorageExhausted();
                await ffmpeg.RemuxAsync(candidate, recovered, probe.DurationSeconds, null, CancellationToken.None)
                    .ConfigureAwait(false);
                if (await VerifyPartAsync(recovered, selection).ConfigureAwait(false) is { } saved)
                    return saved;
            }
            catch (Exception ex)
            {
                if (ex is StoragePausedException || StorageFailureClassifier.Classify(ex) != StorageFailureKind.None) throw;
                logger.Warning($"LIVE part could not be remuxed LiveSessionId={live.SessionId} PartIndex={live.PartIndex} Error={ex.GetType().Name}");
            }
        }
        if (selection.RequiresMerge)
        {
            // Only pair known format IDs inside this exact part; never combine attempts/sessions.
            var video = candidates.FirstOrDefault(path => Path.GetFileName(path).Contains($".f{selection.VideoFormatId}.", StringComparison.Ordinal));
            var audio = candidates.FirstOrDefault(path => Path.GetFileName(path).Contains($".f{selection.AudioFormatId}.", StringComparison.Ordinal));
            if (video is not null && audio is not null &&
                TryCommonDuration(await ffmpeg.TryProbeMediaAsync(video).ConfigureAwait(false),
                    await ffmpeg.TryProbeMediaAsync(audio).ConfigureAwait(false), out var commonDuration))
            {
                try
                {
                    var recovered = Path.Combine(partDirectory, $"recovered.{Guid.NewGuid():N}.mkv");
                    ThrowIfStorageExhausted();
                    await ffmpeg.MergeAsync(video, audio, recovered, commonDuration, null, CancellationToken.None,
                        maximumDurationSeconds: commonDuration).ConfigureAwait(false);
                    return await VerifyPartAsync(recovered, selection, commonDuration).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (ex is StoragePausedException || StorageFailureClassifier.Classify(ex) != StorageFailureKind.None) throw;
                    logger.Warning($"LIVE split-stream recovery failed LiveSessionId={live.Id} Error={ex.GetType().Name}");
                }
            }
        }
        return null;
    }

    internal static bool TryCommonDuration(MediaProbeResult? video, MediaProbeResult? audio, out double duration)
    {
        duration = 0;
        if (video is not { HasVideo: true, HasAudio: false, DurationSeconds: > 0, StartTimeSeconds: not null } ||
            audio is not { HasAudio: true, HasVideo: false, DurationSeconds: > 0, StartTimeSeconds: not null } ||
            !double.IsFinite(video.DurationSeconds.Value) || !double.IsFinite(audio.DurationSeconds.Value) ||
            !double.IsFinite(video.StartTimeSeconds.Value) || !double.IsFinite(audio.StartTimeSeconds.Value) ||
            Math.Abs(video.StartTimeSeconds.Value - audio.StartTimeSeconds.Value) > .1) return false;
        duration = Math.Min(video.DurationSeconds.Value, audio.DurationSeconds.Value);
        return double.IsFinite(duration);
    }

    private async Task<ArtifactInput?> VerifyPartAsync(string recovered, FormatSelection selection,
        double? maximumDuration = null)
    {
        using var held = ToolCleanupFile.Open(recovered, false, false);
        if (!ToolCleanupFile.HasSingleLink(held)) return null;
        var verified = await ffmpeg.TryProbeMediaAsync(recovered, localArtifact: true).ConfigureAwait(false);
        if (verified is null || verified.DurationSeconds is not > 0 || !verified.HasAudio ||
            !selection.AudioOnly && !verified.HasVideo ||
            maximumDuration is { } cap && verified.DurationSeconds > cap + .1) return null;
        var stamp = await DownloadArtifactPublisher.InspectAsync(recovered, CancellationToken.None).ConfigureAwait(false);
        return new(DownloadArtifactKind.PrimaryMedia, "mkv", recovered, Required: true,
            MediaProbe: new(verified.FormatName, verified.VideoCodec ?? "", verified.AudioCodecs.FirstOrDefault() ?? "",
                verified.DurationSeconds.Value), ExpectedSha256: stamp.Hash);
    }

    private async Task RecordPartAsync(LiveSession live, ArtifactInput input,
        int partIndex, string historyStatus, Action<Action<LiveSession>, bool> update)
    {
        ThrowIfStorageExhausted();
        var partial = historyStatus == "Partial";
        var output = OrganizerPathSafety.LocalPath(settings.Current.FinalOutputDirectory);
        var finalPath = FileSystemUtilities.ResolveFinalPath(output,
            $"{SafeTitle(live.Title)} [{FileSystemUtilities.SafeIdentifier(live.MediaId)}] [Part {partIndex}]",
            "mkv", Settings.FileConflictBehavior.Rename, overwrite: false);
        if (live.State != LiveSessionState.Finalizing)
            update(current => current.State = LiveSessionState.Finalizing, true);
        if (SaveSession is not null) await SaveSession(CancellationToken.None).ConfigureAwait(false);
        // A degraded VOD store does not own this recording. Keep the free-space
        // check for a cross-volume copy, even while the VOD queue is read-only.
        ThrowIfStorageExhausted();
        var publisher = new DownloadArtifactPublisher(history.Profile,
            storage is { State.IsBlocked: true } ? new QueueStorageSafety() : storage)
        {
            OnJournalSaved = async () =>
            {
                update(current => current.StatusMessageKey = LivePartPublication.Publishing, true);
                if (SaveSession is not null) await SaveSession(CancellationToken.None).ConfigureAwait(false);
            }
        };
        try
        {
            if (history.Find(live.Id, partIndex) is not null) throw new InvalidDataException("OutputOptions.InvalidJournal");
            var published = (await publisher.PublishAsync(LivePartPublication.Job(live), Path.GetDirectoryName(input.Source!)!,
                output, Path.GetFileName(finalPath), [input], false, Settings.FileConflictBehavior.Rename, CancellationToken.None,
                partial: partial, ordinary: true).ConfigureAwait(false)).Single();
            logger.Info($"LIVE part verified LiveSessionId={live.Id} PartIndex={partIndex} " +
                $"RecoveredBytes={published.Bytes} RecordedDuration={published.MediaProbe!.DurationSeconds:F1}");
            await LivePartPublication.RecordAsync(live, publisher, published, partial, history, ffmpeg, update, SaveSession,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (live.StatusMessageKey == LivePartPublication.Publishing)
                update(current => current.RecoveryWarningKey = "OutputOptions.InvalidJournal", true);
            logger.Error($"LIVE publication failed LiveSessionId={live.SessionId} PartIndex={partIndex}.", ex);
            throw;
        }
    }

    internal static bool HasRawData(string? directory) => directory is not null && Directory.Exists(directory) &&
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Any(path => IsMediaCandidate(path) && new FileInfo(path).Length > 0);

    internal static void RemoveRawWorkspace(LiveSession session, IAppLogger logger)
    {
        var root = session.WorkspacePath;
        if (root is null || Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) != session.Id.ToString("N")) return;
        try
        {
            if (Directory.Exists(root) && !File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) { logger.Warning($"LIVE raw cleanup failed LiveSessionId={session.Id} Error={ex.GetType().Name}"); }
    }

    internal static bool IsMediaCandidate(string path) =>
        !path.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".log", StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFileName(path).StartsWith(".synthetic-", StringComparison.OrdinalIgnoreCase);

    private static string SafeTitle(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string((title ?? string.Empty).Where(character => !invalid.Contains(character)).ToArray())
            .Trim(' ', '.');
        return string.IsNullOrWhiteSpace(safe) ? "LIVE" : safe[..Math.Min(safe.Length, 100)];
    }
}
