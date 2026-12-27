using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

public interface IDownloadJobExecutor
{
    Task ExecuteAsync(
        DownloadQueueItem item,
        Action<Action<DownloadQueueItem>, bool> update,
        CancellationToken cancellationToken);
}

public sealed class DownloadJobExecutor(
    AppPaths paths,
    SettingsService settings,
    YtDlpProcessRunner ytDlpRunner,
    YtDlpMetadataService metadataService,
    FfmpegService ffmpeg,
    HistoryService history,
    IAppLogger logger,
    QueueStorageSafety? storage = null, IQueuePersistence? queuePersistence = null,
    Func<string, CancellationToken, Task<ProcessRunResult?>>? readComments = null) : IDownloadJobExecutor
{
    private readonly YtDlpDownloadService downloader = new(ytDlpRunner, settings, logger);
    private readonly SubtitleDownloadService subtitles = new(ytDlpRunner, settings, logger);
    private readonly DownloadArchiveService archives = new(paths);
    private readonly IQueuePersistence queuePersistence = queuePersistence ?? new QueuePersistenceService(paths, logger);
    private readonly PlaylistMetadataPublication playlistPublications = new(paths, storage);
    private readonly LocalVideoComments comments = new((request, token) => readComments is not null && request.Options is null
        ? readComments(request.Source, token) : ytDlpRunner.ReadLocalCommentsAsync(request, token));
    private readonly WorkingAudioPreparation workingAudio = new(paths, ffmpeg, storage);
    internal SponsorApi SponsorApi { get; set; } = new();
    internal PlaylistJoinService? PlaylistJoin { get; set; }

    internal static string? PublishedSponsorStatus(DownloadQueueItem item, DownloadArtifact primary) =>
        item.LocalSponsor is not null && primary.MediaProbe?.SponsorResult is
            "SponsorServer.Marked" or "SponsorServer.Removed" or "SponsorServer.Empty" or "SponsorCut.Kept404" or "SponsorCut.KeptTimeout" or "SponsorServer.KeptInvalid" or "SponsorServer.KeptUnavailable"
            ? primary.MediaProbe.SponsorResult : null;

    internal async Task<DownloadArtifact[]> RetryCommentExportAsync(DownloadQueueItem item, CancellationToken token,
        DownloadQueueService? queue = null)
    {
        using var references = await DownloadArtifactPublisher.LockReferencesAsync(paths, token).ConfigureAwait(false);
        using var edit = queue?.HoldCompleted(item);
        if (OrganizerPathSafety.CheckAncestors(Path.Combine(paths.RootDirectory, "JsonRefresh", $"{item.Id:N}.pending")) is not null)
            throw new InvalidDataException("Refresh.Pending");
        if (item.Status != DownloadStatus.Completed || YtDlpJobOptions.Read(item, settings.Current.LegacyArguments)?.Media?.Output?.Comments != true)
            throw new InvalidOperationException("Comments.RetryUnavailable");
        var publisher = new DownloadArtifactPublisher(paths, storage);
        var artifacts = await publisher.RetryMetadataAsync(item, async (path, cancellation) =>
        {
            var result = await comments.FetchAsync(item, cancellation, settings.Current.LegacyArguments).ConfigureAwait(false);
            if (LocalVideoComments.RequiresRetry(result)) throw new IOException("Comments.ExportFailed");
            await AtomicJsonFile.WriteRawJsonAsync(path, DownloadOutputArtifacts.PublicJson(item, null, result), cancellation)
                .ConfigureAwait(false);
        }, token).ConfigureAwait(false);
        if (history.Find(item.Id) is { } row && row.Artifacts?.SequenceEqual(artifacts) != true)
            await history.AddAsync(row with { Artifacts = [.. artifacts] }, token).ConfigureAwait(false);
        queue?.Update(item.Id, current =>
        {
            current.Artifacts = [.. artifacts];
            if (current.StatusMessageKey == "Comments.ExportFailed" &&
                artifacts.Any(a => a.Kind == DownloadArtifactKind.Metadata && a.State == DownloadArtifactState.Published))
                current.StatusMessageKey = PublishedSponsorStatus(current,
                    artifacts.Single(a => a.Kind == DownloadArtifactKind.PrimaryMedia)) ?? "Comments.Exported";
        }, persist: true);
        return artifacts;
    }

    public async Task ExecuteAsync(
        DownloadQueueItem item,
        Action<Action<DownloadQueueItem>, bool> update,
        CancellationToken cancellationToken)
    {
        storage?.ThrowIfBlocked();
        if (item.PlaylistJoin is not null)
        {
            await (PlaylistJoin ?? throw new PlaylistJoinException("Join.Invalid"))
                .ExecuteAsync(item, update, cancellationToken).ConfigureAwait(false);
            return;
        }
        var publisher = new DownloadArtifactPublisher(paths, storage);
        var directOriginal = item.QualityPresetId == QualityPreset.Original.Id;
        var saved = item.YtDlpOptionSnapshot ?? default;
        var mediaJournal = saved.ValueKind == JsonValueKind.Object &&
            saved.TryGetProperty("schemaVersion", out var schema) && schema.ValueKind == JsonValueKind.Number &&
            schema.TryGetInt32(out var version) && (version is >= 4 and <= YtDlpJobOptions.CurrentSchema ||
                version is 2 or 3 && MediaPackaging.Applies(YtDlpJobOptions.MediaForEditing(item)));
        var listDestination = !string.IsNullOrEmpty(item.OutputDirectory);
        // Plain VOD had no publication journal before this route was added.
        // Never allow an unbound receipt to claim an existing file for such a job.
        var legacyJournalRoute = directOriginal || mediaJournal || listDestination || item.PlaylistPublicationId.HasValue ||
            item.SelectionSequence.HasValue || item.VerifyForPlaylistJoin;
        if (await publisher.ResumePublicationAsync(item, cancellationToken, mediaJournal &&
                saved.TryGetProperty("media", out var mediaSnapshot) && mediaSnapshot.ValueKind == JsonValueKind.Object &&
                mediaSnapshot.TryGetProperty("keepVideo", out var originalChoice) && originalChoice.ValueKind == JsonValueKind.True,
                requireBinding: !legacyJournalRoute)
                .ConfigureAwait(false) is { } recovered)
        {
            var resumed = recovered.Artifacts;
            var primary = resumed.Single(artifact => artifact.Kind == DownloadArtifactKind.PrimaryMedia);
            var recoveredWarnings = resumed.Where(artifact => artifact.State == DownloadArtifactState.OptionalMissing)
                .Select(artifact => $"could not save {artifact.Kind}").ToList();
            var resultKey = PublishedSponsorStatus(item, primary);
            if (resultKey is "SponsorCut.Kept404" or "SponsorCut.KeptTimeout" or "SponsorServer.KeptInvalid" or "SponsorServer.KeptUnavailable") recoveredWarnings.Add(resultKey);
            var recoveredDuration = primary.MediaProbe?.DurationSeconds ??
                await ffmpeg.TryProbeDurationAsync(primary.Path!).ConfigureAwait(false);
            var recoveredArchive = recovered.Archive;
            using var archiveClaim = recoveredArchive is null ? null : await archives.ClaimAsync(recoveredArchive.Name,
                recoveredArchive.Identity, cancellationToken).ConfigureAwait(false);
            await RecordCompletionAsync(item, update, primary.Path!, recoveredDuration, item.RequestedRange ?? MediaTimeRange.Full,
                recoveredWarnings, resumed, recoveredArchive,
                recovered.Partial, replay: true, sponsorStatus: resultKey).ConfigureAwait(false);
            if (item.LocalSponsor is not null && !settings.Current.KeepTemporaryFilesAfterSuccessfulMerge)
            {
                var source = new SponsorSource(Path.Combine(settings.Current.TemporaryDirectory, "sessions", item.JobSessionId.ToString("N")), item);
                await source.CleanRecoveredAsync().ConfigureAwait(false);
            }
            return;
        }
        // A missing receipt is not a fresh download when another durable store witnessed publication.
        if (item.FailureMessageKey == "OutputOptions.InvalidJournal" || history.Find(item.Id) is { WasPartial: false } ||
            item.Artifacts is { } previous && previous.Any(a => a.Kind == DownloadArtifactKind.PrimaryMedia &&
                a.State == DownloadArtifactState.Published))
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        var rawMetadata = item.LocalRouteApproval is not null ? "" : YtDlpMetadataReader.ExcludeComments(
            await queuePersistence.ReadRawMetadataAsync(item, cancellationToken).ConfigureAwait(false));
        var legacy = settings.Current.LegacyArguments;
        var optionSnapshot = YtDlpJobOptions.Read(item, legacy);
        var savedMedia = optionSnapshot?.Media;
        var approval = item.SponsorApproval;
        async Task<SponsorServer> RecheckAsync()
        {
            if (approval is null || item.SponsorApproval != approval) throw new InvalidDataException("SponsorServer.Changed");
            approval.Verify(item, savedMedia, settings.Current.LegacyArguments.Value);
            return await new SponsorServers(paths).ResolveAsync(approval, cancellationToken).ConfigureAwait(false);
        }
        if (approval is not null) await RecheckAsync().ConfigureAwait(false);
        YtDlpJobOptions.ValidateKeepVideoJob(item, savedMedia, legacy.Value);
        YtDlpJobOptions.ValidateWorkingAudioJob(item, savedMedia, legacy.Value);
        var transfer = savedMedia?.Workflow?.Transfer;
        YtDlpMediaIntent ForFreshTransfer(YtDlpMediaIntent intent) => transfer is null ? intent : intent with
        {
            Workflow = intent.Workflow! with { Transfer = transfer with
            {
                Continue = false, HttpRetries = 0, FragmentRetries = 0, HttpChunkBytes = null
            } }
        };
        var controlled = optionSnapshot?.MediaPolicyId == VerifiedHttpTransfer.OptionsPolicy;
        var controlledHls = controlled && transfer!.FragmentRetries.HasValue;
        if (controlledHls && (settings.Current is not { UseCookieFile: false, CookieSource: null or Authentication.AuthenticationSource.None,
                FilenameTemplate: "%(title).160s [%(id)s].%(ext)s" } || string.IsNullOrEmpty(item.VideoId)))
            throw new InvalidDataException("Transfer.ControlledScope");
        // A queue reopened with different authentication settings must not
        // acquire cookies, including during format discovery before the GETs.
        var network = controlledHls ? new YtDlpNetworkIntent(WithoutCredentials: true) : savedMedia?.Workflow?.Network;
        var media = savedMedia is not null && transfer is null && network is null && savedMedia.Workflow?.Streams is null &&
            savedMedia.Workflow?.ScopedMedia is null &&
            savedMedia with { Workflow = null } == YtDlpMediaIntent.Default
            ? null : savedMedia;
        var typedOutput = media?.Output;
        var archiveIntent = savedMedia?.Workflow?.Archive is { Mode: not DownloadArchiveMode.Disabled } savedArchive ? savedArchive : null;
        var partial = transfer?.SkipMissingFragments ?? CommandLineArgumentTokenizer.AllowsMissingFragments(legacy.Value);
        if (partial && archiveIntent is not null) throw new InvalidDataException("Transfer.PartialArchive");
        var subtitleOptions = optionSnapshot?.Subtitles.ToOptions() ?? item.SubtitleOptions ?? new();
        // A list owns its accepted destination for every retry/restart. Legacy jobs
        // still use the global folder, captured once for this execution attempt.
        var outputDirectory = item.OutputDirectory is { Length: > 0 } destination
            ? DownloadOutputPolicy.NormalizeDirectory(destination) : settings.Current.FinalOutputDirectory;
        using var authenticationSession = YtDlpNetworkPolicy.UsesCredentials(network) ? ytDlpRunner.BeginAuthenticationSession(item.SourceUrl) : null;
        if (item.LiveSession is not null)
            throw new InvalidOperationException("LIVE sessions must use the independent LIVE subsystem.");
        var requestedRange = item.RequestedRange ?? MediaTimeRange.Full;
        if (requestedRange.Validate(item.DurationSeconds) is { } initialRangeError)
            throw new ArgumentException(initialRangeError, nameof(item));
        var sponsorBlock = YtDlpPostprocessPolicy.ResolveSponsorBlock(media, item.SponsorBlockOptions) ?? new();
        subtitleOptions.Validate();
        sponsorBlock.ToYtDlpCategories();
        DownloadOptionCompatibilityValidator.CheckNativeSponsor(sponsorBlock, media, legacy.Value);
        DownloadOptionCompatibilityValidator.EnsureSupported(requestedRange, subtitleOptions,
            sponsorBlock, item.PreferredVideoContainer);
        YtDlpPostprocessPolicy.ValidateJob(media, requestedRange, subtitleOptions, sponsorBlock);
        if (media?.Audio is not null && (subtitleOptions.Embed || sponsorBlock.Mode != SponsorBlockMode.Off))
            throw new InvalidOperationException("MediaOptions.AudioConflict");
        // A transient stream URL may have expired. Resolve formats again on every retry.
        var selection = network?.RequiresRouteReview == true ? null :
            !directOriginal && media is { Mode: not YtDlpFormatMode.Mtd }
            ? new FormatSelection(null, null, "", null, false, false)
            : item.AttemptCount > 1 || network is not null ? null : item.SelectedFormats;
        VideoMetadata? preflightMetadata = null;
        if ((item.ExpectedYoutubeMediaId ?? (typedOutput?.CommentOptions is not null || approval is not null ? item.VideoId : null)) is { } expectedYoutubeId)
        {
            preflightMetadata = await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
            LocalVodSearch.RequireYoutubeIdentity(expectedYoutubeId, item.SourceUrl, preflightMetadata);
            MediaAvailabilityPolicy.EnsureDownloadable(preflightMetadata);
            if ((typedOutput?.CommentOptions is not null || approval is not null) && !LocalVideoComments.IsPublicVideo(preflightMetadata, expectedYoutubeId))
                throw new InvalidDataException(approval is null ? "CommentOptions.Scope" : "SponsorServer.Scope");
            if (item.LocalSponsor?.Processor == SponsorProcessor.Isolated) SponsorSelection.RequireSource(preflightMetadata);
        }
        if (item.VerifyForPlaylistJoin)
        {
            preflightMetadata ??= await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
            if (preflightMetadata.Id != item.VideoId || preflightMetadata.MediaType is "playlist" or "multi_video" ||
                !YtDlpMetadataService.TryValidateSourceUrl(preflightMetadata.WebpageUrl, out var actual, out _) ||
                !YtDlpMetadataService.TryValidateSourceUrl(item.SourceUrl, out var approved, out _) || approved != actual)
                throw new PlaylistJoinException("Join.Changed", item.PlaylistIndex);
            MediaAvailabilityPolicy.EnsureDownloadable(preflightMetadata);
        }
        if (selection is null)
        {
            var metadata = preflightMetadata ?? await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
            if (controlledHls && (metadata.Id != item.VideoId || metadata.IsLive == true ||
                metadata.MediaType is "playlist" or "multi_video"))
                throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
            preflightMetadata = metadata;
            rawMetadata = metadata.RawJson;
            if (requestedRange.Validate(metadata.DurationSeconds, metadata.IsLive == true ||
                    string.Equals(metadata.LiveStatus, "is_live", StringComparison.OrdinalIgnoreCase)) is { } rangeError)
                throw new ArgumentException(rangeError, nameof(item));
            if (network?.RequiresRouteReview == true)
            {
                if (metadata.Id != item.VideoId || metadata.IsLive == true || metadata.MediaType is "playlist" or "multi_video")
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                MediaAvailabilityPolicy.EnsureDownloadable(metadata);
            }
            selection = network?.RequiresRouteReview == true && media?.Mode == YtDlpFormatMode.Native
                ? new FormatSelection(null, null, "", null, false, false)
                : directOriginal ? RequireApprovedOriginal(item, metadata) :
                FormatSelector.Select(metadata, QualityPreset.Find(item.QualityPresetId), item.PreferredVideoContainer);
            update(queueItem =>
            {
                queueItem.SelectedFormats = selection;
                queueItem.VideoId = metadata.Id;
                queueItem.Title = metadata.Title;
                queueItem.Channel = metadata.DisplayChannel;
                queueItem.DurationSeconds = metadata.DurationSeconds;
                queueItem.ThumbnailUrl = queueItem.OutputOptions?.IncludeThumbnail == false ? null : metadata.ThumbnailUrl;
                queueItem.RawMetadataJson = metadata.RawJson;
            }, true);
        }
        else
        {
            if (preflightMetadata is null && !string.IsNullOrWhiteSpace(rawMetadata))
            {
                // Reuse already analyzed metadata. Only a pinned original requires this evidence.
                try { preflightMetadata = JsonSerializer.Deserialize<VideoMetadata>(rawMetadata, JsonDefaults.Options); }
                catch (JsonException) { /* Missing evidence is handled below. */ }
            }
            if (directOriginal) selection = RequireApprovedOriginal(item, preflightMetadata);
        }
        if (directOriginal)
            DownloadPreparation.ValidateOriginalOptions(media, selection.VideoFormatId!);
        var videoSelector = directOriginal ? YtDlpMediaPolicy.ExactFormatSelector(selection.VideoFormatId!) : selection.VideoFormatId;
        var proposedSession = Path.Combine(settings.Current.TemporaryDirectory, "sessions", item.JobSessionId.ToString("N"));
        var audioReceipt = media?.WorkingAudio is not null
            ? await workingAudio.ReadAsync(item, proposedSession, cancellationToken).ConfigureAwait(false) : null;
        DownloadArchiveReceipt? archiveReceipt = null;
        if (archiveIntent is not null)
        {
            var identity = audioReceipt?.ArchiveIdentity;
            if (identity is null)
            {
                preflightMetadata ??= await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
                identity = YtDlpArchivePolicy.Identify(preflightMetadata) ?? throw new InvalidDataException("Archive.IdentityUnknown");
            }
            archiveReceipt = new(archiveIntent.Name, identity, item.Id);
        }
        using var claimedArchive = archiveReceipt is null ? null : await archives.ClaimAsync(archiveReceipt.Name, archiveReceipt.Identity,
            cancellationToken).ConfigureAwait(false);
        if (archiveIntent?.Mode == DownloadArchiveMode.SkipExisting && archiveReceipt is { } candidate &&
            await archives.ContainsAsync(candidate.Name, candidate.Identity, cancellationToken).ConfigureAwait(false))
        {
            update(current =>
            {
                current.Status = DownloadStatus.Cancelled;
                current.StatusMessageKey = "Archive.Existing";
                current.StatusMessage = "Archive already contains this media";
            }, true);
            return;
        }
        using var localSource = item.LocalSponsor is null ? null : new SponsorSource(proposedSession, item);
        if (item.LocalSponsor is not null)
        {
            var profile = await RecheckAsync().ConfigureAwait(false);
            SponsorServer.CheckRoute(profile.Origin, network);
            await ffmpeg.RequireSponsorToolsAsync(cancellationToken).ConfigureAwait(false);
        }
        string? sponsorStatus = null;
        using var transferSpace = storage?.OpenReservation();
        var estimatedTransfer = false;
        if (preflightMetadata is not null)
        {
            var sizes = selection.FormatIds.Select(id => preflightMetadata.Formats.FirstOrDefault(format => format.Id == id))
                .Select(format => format?.FileSize ?? format?.ApproximateFileSize).ToArray();
            if (sizes.Length > 0 && sizes.All(size => size is > 0) && sizes.Sum(size => (decimal)size!.Value) < long.MaxValue / 2)
            {
                var expected = (long)sizes.Sum(size => (decimal)size!.Value);
                transferSpace?.Refresh(new StorageAllocation(settings.Current.TemporaryDirectory, expected * 2),
                    new StorageAllocation(outputDirectory, expected));
                estimatedTransfer = transferSpace is not null;
            }
        }
        FileSystemUtilities.EnsureWritableDirectory(settings.Current.TemporaryDirectory);
        FileSystemUtilities.EnsureWritableDirectory(outputDirectory);

        var formatKey = $"{selection.VideoFormatId}|{selection.AudioFormatId}|{selection.AudioOnly}";
        if (media is not null) formatKey += "|" + JsonSerializer.Serialize(media, JsonDefaults.Options);
        if (transfer is not null)
            formatKey += "|" + JsonSerializer.Serialize(new { item.SourceUrl, item.VideoId, item.YtDlpOptionSnapshot, item.RequestedRange },
                JsonDefaults.Options);
        var formatHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(formatKey)))[..32];
        var sessionRoot = audioReceipt?.Session ?? proposedSession;
        var attemptDirectory = Path.Combine(sessionRoot, $"attempt-{item.AttemptCount:D2}-{Guid.NewGuid():N}");
        void CheckTransferSpace(long size, bool inputWritten)
        {
            if (!estimatedTransfer)
            {
                storage?.Preflight(attemptDirectory, size);
                return;
            }
            // Replace this job's estimate under the existing reservation lock. The
            // volume's current free count already excludes an input written to disk.
            transferSpace!.Refresh(new StorageAllocation(attemptDirectory, inputWritten ? size : checked(size * 2)),
                new StorageAllocation(outputDirectory, size));
        }
        var route = controlled ? VerifiedHttpTransfer.RoutingIntent(savedMedia!) : savedMedia;
        var verifiedSource = route is null || directOriginal ? null : VerifiedHttpTransfer.SelectSource(item.SourceUrl, route, requestedRange,
            subtitleOptions, sponsorBlock, legacy.Value);
        logger.Info($"VOD workspace QueueItemId={item.Id} JobSessionId={item.JobSessionId} " +
            $"VerifiedHttp={verifiedSource is not null} FormatKey={formatHash} Attempt={item.AttemptCount}");
        Directory.CreateDirectory(attemptDirectory);
        var container = FfmpegService.ChooseContainer(selection, item.PreferredVideoContainer);
        var combinedDownload = media is not null || sponsorBlock.Mode != SponsorBlockMode.Off;
        logger.Info($"Download selection QueueItemId={item.Id} MediaId={item.VideoId} Attempt={item.AttemptCount} QualityPreset={item.QualityPresetId} Container={item.PreferredVideoContainer} VideoFormatId={selection.VideoFormatId ?? "none"} AudioFormatId={selection.AudioFormatId ?? "none"} Range={requestedRange.DisplayText} SubtitleSource={subtitleOptions.Source} SubtitleEmbed={subtitleOptions.Embed} SponsorBlockMode={sponsorBlock.Mode} SponsorBlockCategories={string.Join(',', sponsorBlock.Categories)} CookieFileEnabled={settings.Current.UseCookieFile}");

        string? videoFile = null;
        string? audioFile = null;
        string? wrappedAudio = null;
        ArtifactInput? originalVideo = null;
        var completionWarnings = new List<string>();
        WorkingAudioPreparation.Prepared? preparedAudio = null;
        var publishing = false;
        try
        {
            storage?.ThrowIfBlocked();
            VerifiedHttpTransfer.SpanPlan? slices = null;
            if (Uri.TryCreate(item.SourceUrl, UriKind.Absolute, out var playlist) &&
                VerifiedHttpTransfer.CanInspectPlaylist(playlist, selection, route) &&
                requestedRange.Mode == MediaRangeMode.Full && !subtitleOptions.Enabled && sponsorBlock.Mode == SponsorBlockMode.Off &&
                settings.Current is { UseCookieFile: false, CookieSource: null or Authentication.AuthenticationSource.None,
                    FilenameTemplate: "%(title).160s [%(id)s].%(ext)s" } && legacy.Value.Length == 0)
            {
                if (media is not null)
                {
                    // Keep the reviewed runtime, tool availability and effective format checks
                    // that also apply when yt-dlp owns the actual media transfer.
                    var workspace = Directory.CreateDirectory(Path.Combine(attemptDirectory, "managed")).FullName;
                    var invocation = new YtDlpMediaInvocation(ForFreshTransfer(media),
                        optionSnapshot!.MediaProvenance!.Value, selection.VideoFormatId, workspace);
                    preflightMetadata = await ytDlpRunner.ResolveHlsAsync(item.SourceUrl, invocation, cancellationToken,
                        controlledHls ? network : null).ConfigureAwait(false);
                }
                else if (string.IsNullOrEmpty(preflightMetadata?.RawJson))
                    preflightMetadata = await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
                if (item.VideoId is { Length: > 0 } approvedId && approvedId != preflightMetadata.Id)
                    throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
                slices = await VerifiedHttpTransfer.InspectPlaylistAsync(playlist, preflightMetadata, selection.VideoFormatId!,
                    transfer?.ConcurrentFragments ?? 1, cancellationToken).ConfigureAwait(false);
            }
            if (controlled && slices is null && verifiedSource is null)
                throw new InvalidDataException("Transfer.ControlledScope");
            if (slices is not null)
            {
                var title = preflightMetadata!.Title;
                var name = $"{title[..Math.Min(title.Length, 160)]} [{preflightMetadata.Id}].mp4";
                OrganizerPathSafety.ValidateName(name);
                videoFile = Path.Combine(attemptDirectory, name);
                update(row => { row.Status = DownloadStatus.DownloadingVideo; row.StatusMessageKey = "Queue.Detail.DownloadingVideo"; }, true);
                var input = await new VerifiedHttpTransfer(storage).DownloadSlicesAsync(slices, attemptDirectory,
                    CreateDownloadProgress(update, DownloadStatus.DownloadingVideo, "Downloading video"),
                    reason => logger.Warning($"HLS range verification failed QueueItemId={item.Id} Reason={reason}"),
                    size => CheckTransferSpace(size, inputWritten: false),
                    cancellationToken, controlled ? transfer!.FragmentRetries ?? 0 : 0).ConfigureAwait(false);
                CheckTransferSpace(new FileInfo(input).Length, inputWritten: true);
                update(row => { row.Status = DownloadStatus.Merging; row.StatusMessageKey = "Queue.Detail.Merging"; }, true);
                await ffmpeg.RemuxAsync(input, videoFile, item.DurationSeconds, CreateMergeProgress(update), cancellationToken,
                    transportStream: true).ConfigureAwait(false);
                if (await ffmpeg.TryProbeMediaAsync(videoFile, cancellationToken, localArtifact: true).ConfigureAwait(false) is not
                    { HasVideo: true, HasAudio: true, DurationSeconds: > 0 }) throw new InvalidDataException("Transfer.UnverifiedHttpResponse");
                if (media is not null) container = "mp4";
                update(row => row.TemporaryFiles.Add(videoFile), true);
            }
            else if (audioReceipt is not null && media?.WorkingAudio is { } audioMode)
            {
                preparedAudio = await workingAudio.PrepareAsync(audioReceipt, attemptDirectory, audioMode, archiveReceipt?.Identity, DownloadOriginalAsync,
                    key => update(row => { row.Status = DownloadStatus.Merging; row.StatusMessageKey = key; }, true),
                    cancellationToken).ConfigureAwait(false);
                videoFile = preparedAudio.AudioPath;
                originalVideo = preparedAudio.Original;
                container = "m4a";

                async Task<string> DownloadOriginalAsync(CancellationToken token)
                {
                    update(row => { row.Status = DownloadStatus.DownloadingVideo; row.StatusMessageKey = "Queue.Detail.DownloadingVideo"; }, true);
                    var request = new YtDlpMediaInvocation(YtDlpMediaPolicy.WorkingAudioInput(media),
                        optionSnapshot!.MediaProvenance!.Value, null, null);
                    var result = await downloader.DownloadMediaAsync(item.SourceUrl, request, Path.Combine(attemptDirectory, "managed"),
                        CreateDownloadProgress(update, DownloadStatus.DownloadingVideo, "Downloading media"),
                        token, requestedRange, sponsorBlock, legacy.Value).ConfigureAwait(false);
                    return result.Primary;
                }
            }
            else if (media is not null)
            {
                var extracting = media.Audio is not null;
                var status = extracting ? DownloadStatus.DownloadingAudio : DownloadStatus.DownloadingVideo;
                update(queueItem =>
                {
                    queueItem.Status = status;
                    queueItem.StatusMessageKey = extracting ? "Queue.Detail.DownloadingAudio" : "Queue.Detail.DownloadingVideo";
                }, true);
                var mtdFormat = media.Mode != YtDlpFormatMode.Mtd ? null : directOriginal ? videoSelector : extracting && selection.AudioFormatId is not null
                    ? selection.AudioFormatId : string.Join('+', selection.FormatIds);
                if (mtdFormat == "") throw new InvalidDataException("MediaOptions.InvalidFormat");
                var workspace = Path.Combine(attemptDirectory, "managed");
                var invocationIntent = ForFreshTransfer(media);
                if (item.LocalSponsor is not null)
                    invocationIntent = invocationIntent with { Postprocess = new(DisableSponsorBlock: true) };
                if (item.NativeSponsorCut is not null) await RecheckAsync().ConfigureAwait(false);
                var request = new YtDlpMediaInvocation(invocationIntent, optionSnapshot!.MediaProvenance!.Value, mtdFormat,
                    transfer is not null ? workspace : null);
                var progress = CreateDownloadProgress(update, status, "Downloading media");
                var retained = localSource is null ? null : await localSource.FindAsync(cancellationToken).ConfigureAwait(false);
                var downloaded = retained is not null ? new YtDlpDownloadedMedia(retained) : verifiedSource is not null
                    ? new YtDlpDownloadedMedia(await new VerifiedHttpTransfer(storage).DownloadAsync(verifiedSource,
                        Path.Combine(sessionRoot, $"origin-{formatHash}"), attemptDirectory, progress, cancellationToken,
                        controlled ? transfer!.HttpRetries ?? 0 : 0, controlled ? transfer!.HttpChunkBytes : null,
                        estimatedTransfer ? (total, remaining) => transferSpace!.Refresh(
                            new StorageAllocation(attemptDirectory, checked(total + remaining)),
                            new StorageAllocation(outputDirectory, total)) : null).ConfigureAwait(false))
                    : await downloader.DownloadMediaAsync(item.SourceUrl, request, workspace, progress,
                        cancellationToken, requestedRange, sponsorBlock, legacy.Value, directOriginal).ConfigureAwait(false);
                videoFile = downloaded.Primary;
                container = await VerifyTypedMediaAsync(videoFile, media, cancellationToken).ConfigureAwait(false);
                if (container == "aac" && media.Audio == YtDlpAudioFormat.M4a)
                {
                    CheckTransferSpace(new FileInfo(videoFile).Length, inputWritten: true);
                    wrappedAudio = await ffmpeg.WrapAdtsAsync(videoFile, attemptDirectory, media, cancellationToken).ConfigureAwait(false);
                    container = "m4a";
                }
                if (downloaded.OriginalVideo is { } original)
                {
                    var probe = await ffmpeg.TryProbeMediaAsync(original, cancellationToken, localArtifact: true).ConfigureAwait(false);
                    if (probe is not { HasVideo: true, HasAudio: true, DurationSeconds: > 0, VideoCodec.Length: > 0 } ||
                        !probe.FormatName.Split(',').Contains("mp4") || probe.AudioCodecs.Count == 0)
                        throw new InvalidDataException("MediaOptions.KeepVideoMissing");
                    if (directOriginal) MediaPackaging.VerifyDirectVideo(original, probe, "mp4", cancellationToken);
                    else originalVideo = new(DownloadArtifactKind.AdditionalMedia, "mp4", original, Required: true, Qualifier: "original",
                        MediaProbe: new(probe.FormatName, probe.VideoCodec, probe.AudioCodecs[0], probe.DurationSeconds.Value));
                }
                update(queueItem => queueItem.TemporaryFiles.Add(videoFile), true);
            }
            else if (combinedDownload)
            {
                update(queueItem =>
                {
                    queueItem.Status = DownloadStatus.DownloadingVideo;
                    queueItem.StatusMessageKey = "Queue.Detail.DownloadingVideo";
                }, true);
                var format = selection.AudioOnly ? selection.AudioFormatId! : selection.RequiresMerge
                    ? $"{selection.VideoFormatId}+{selection.AudioFormatId}" : videoSelector!;
                storage?.ThrowIfBlocked();
                videoFile = await downloader.DownloadFormatAsync(item.SourceUrl, format,
                    Path.Combine(attemptDirectory, "combined"),
                    CreateDownloadProgress(update, DownloadStatus.DownloadingVideo, "Downloading video"),
                    cancellationToken, requestedRange, sponsorBlock,
                    selection.RequiresMerge ? container : null, legacyArguments: legacy.Value, directOriginal: directOriginal).ConfigureAwait(false);
                update(queueItem => queueItem.TemporaryFiles.Add(videoFile), true);
            }
            else if (!selection.AudioOnly)
            {
                update(queueItem =>
                {
                    queueItem.Status = DownloadStatus.DownloadingVideo;
                    queueItem.StatusMessage = "Downloading video";
                    queueItem.StatusMessageKey = "Queue.Detail.DownloadingVideo";
                }, true);
                storage?.ThrowIfBlocked();
                videoFile = await downloader.DownloadFormatAsync(
                    item.SourceUrl,
                    videoSelector!,
                    Path.Combine(attemptDirectory, "video"),
                    CreateDownloadProgress(update, DownloadStatus.DownloadingVideo, "Downloading video"),
                    cancellationToken, requestedRange, legacyArguments: legacy.Value, directOriginal: directOriginal).ConfigureAwait(false);
                update(queueItem => queueItem.TemporaryFiles.Add(videoFile), true);
            }

            if (!combinedDownload && (selection.AudioOnly || selection.RequiresMerge))
            {
                storage?.ThrowIfBlocked();
                update(queueItem =>
                {
                    queueItem.Status = DownloadStatus.DownloadingAudio;
                    queueItem.StatusMessage = "Downloading audio";
                    queueItem.StatusMessageKey = "Queue.Detail.DownloadingAudio";
                    queueItem.ProgressPercent = 0;
                }, true);
                storage?.ThrowIfBlocked();
                audioFile = await downloader.DownloadFormatAsync(
                    item.SourceUrl,
                    selection.AudioFormatId!,
                    Path.Combine(attemptDirectory, "audio"),
                    CreateDownloadProgress(update, DownloadStatus.DownloadingAudio, "Downloading audio"),
                    cancellationToken, requestedRange, legacyArguments: legacy.Value).ConfigureAwait(false);
                update(queueItem => queueItem.TemporaryFiles.Add(audioFile), true);
            }

            transferSpace?.Dispose();
            var sourceForName = videoFile ?? audioFile ?? throw new InvalidOperationException("No downloaded source file is available.");
            if (media is null && selection.RequiresStreamProbe || LocalRouteApproval.NeedsCombinedProbe(preflightMetadata, media) ||
                network?.RequiresRouteReview == true && media?.Mode == YtDlpFormatMode.Native)
            {
                var probe = await ffmpeg.TryProbeMediaAsync(sourceForName, cancellationToken, localArtifact: directOriginal).ConfigureAwait(false);
                if (directOriginal) MediaPackaging.VerifyDirectVideo(sourceForName, probe, "mp4", cancellationToken);
                if (probe is null || !probe.HasVideo || !probe.HasAudio || probe.DurationSeconds is not > 0 ||
                    string.IsNullOrWhiteSpace(probe.FormatName))
                    throw new InvalidOperationException("No downloadable audio/video format could be verified in the downloaded direct media file.");
                logger.Info($"Direct media validated QueueItemId={item.Id} HasVideo={probe.HasVideo} HasAudio={probe.HasAudio} DurationSeconds={probe.DurationSeconds.Value.ToString(CultureInfo.InvariantCulture)}");
            }
            var baseName = Path.GetFileNameWithoutExtension(sourceForName);

            string preparedFile;
            // A combined format may already contain both tracks, so --merge-output-format alone
            // cannot guarantee the MKV container selected for native chapter marking.
            var markedRemux = sponsorBlock.Mode == SponsorBlockMode.Mark &&
                item.PreferredVideoContainer == PreferredVideoContainer.Mkv &&
                !Path.GetExtension(sourceForName).Equals(".mkv", StringComparison.OrdinalIgnoreCase);
            if (markedRemux) container = "mkv";
            if (markedRemux || media is null && (!combinedDownload && selection.RequiresMerge || FfmpegService.RequiresRemux(selection, item.PreferredVideoContainer)))
            {
                storage?.ThrowIfBlocked();
                var allocation = new[] { videoFile, audioFile }.Where(file => file is not null).Sum(file => new FileInfo(file!).Length);
                using var mergeSpace = storage?.OpenReservation();
                mergeSpace?.Refresh(new StorageAllocation(settings.Current.TemporaryDirectory, allocation));
                update(queueItem =>
                {
                    queueItem.Status = DownloadStatus.Merging;
                    queueItem.StatusMessage = "Merging video and audio";
                    queueItem.StatusMessageKey = "Queue.Detail.Merging";
                    queueItem.ProgressPercent = 0;
                    queueItem.SpeedBytesPerSecond = null;
                    queueItem.Eta = null;
                }, true);
                var partialFile = Path.Combine(attemptDirectory, $"final.partial.{container}");
                var mergeProgress = CreateMergeProgress(update);
                storage?.ThrowIfBlocked();
                if (!markedRemux && selection.RequiresMerge)
                    await ffmpeg.MergeAsync(videoFile!, audioFile!, partialFile, RequestedDuration(item.DurationSeconds, requestedRange), mergeProgress, cancellationToken).ConfigureAwait(false);
                else
                    await ffmpeg.RemuxAsync(sourceForName, partialFile, RequestedDuration(item.DurationSeconds, requestedRange), mergeProgress, cancellationToken, markedRemux).ConfigureAwait(false);
                preparedFile = partialFile;
            }
            else
            {
                preparedFile = wrappedAudio ?? sourceForName;
            }

            if (!directOriginal && media is null && selection.RequiresStreamProbe && preparedFile != sourceForName)
            {
                var preparedProbe = await ffmpeg.TryProbeMediaAsync(preparedFile, cancellationToken).ConfigureAwait(false);
                if (preparedProbe is null || !preparedProbe.HasVideo || !preparedProbe.HasAudio ||
                    preparedProbe.DurationSeconds is not > 0 || string.IsNullOrWhiteSpace(preparedProbe.FormatName))
                    throw new InvalidOperationException("No downloadable audio/video format could be verified after direct media remux.");
            }

            IReadOnlyList<string> subtitleFiles = [];
            var subtitlesEmbedded = false;
            if (subtitleOptions.Enabled)
            {
                try
                {
                    storage?.ThrowIfBlocked();
                    var subtitleMetadata = await metadataService.AnalyzeJobAsync(item.SourceUrl, legacy.Value, cancellationToken, network).ConfigureAwait(false);
                    var subtitleDirectory = Path.Combine(attemptDirectory, "subtitles");
                    if (optionSnapshot is not null && Directory.Exists(subtitleDirectory))
                        subtitleDirectory = Path.Combine(attemptDirectory, $"subtitles-{Guid.NewGuid():N}");
                    subtitleFiles = await subtitles.DownloadAsync(subtitleMetadata, subtitleOptions,
                        subtitleDirectory, container, optionSnapshot, legacy.Value, cancellationToken).ConfigureAwait(false);
                    if (subtitleFiles.Count == 0)
                        completionWarnings.Add("requested subtitles were unavailable");
                    else if (subtitleOptions.Embed && !selection.AudioOnly && media?.Audio is null &&
                        container is "mp4" or "mkv" or "webm" or "mov")
                    {
                        var embeddedFile = Path.Combine(attemptDirectory, $"with-subtitles.partial.{container}");
                        storage?.ThrowIfBlocked();
                        await ffmpeg.EmbedSubtitlesAsync(preparedFile, subtitleFiles, embeddedFile, cancellationToken).ConfigureAwait(false);
                        preparedFile = embeddedFile;
                        subtitlesEmbedded = true;
                    }
                    else if (subtitleOptions.Embed)
                        completionWarnings.Add("subtitles cannot be embedded in audio-only output");
                }
                catch (OperationCanceledException) { throw; }
                catch (StoragePausedException) { throw; }
                catch (YtDlpJobOptionException) { throw; }
                catch (Exception error) when (StorageFailureClassifier.Classify(error) != StorageFailureKind.None) { throw; }
                catch (Exception ex)
                {
                    completionWarnings.Add("subtitles could not be processed");
                    logger.Error($"Subtitle processing failed QueueItemId={item.Id}.", ex);
                }
            }

            if (item.LocalSponsor is { } grant)
            {
                update(row => { row.Status = DownloadStatus.Merging; row.StatusMessageKey = "Settings.SponsorBlock"; }, true);
                var duration = await ffmpeg.VerifySponsorMediaAsync(preparedFile, preflightMetadata?.DurationSeconds, null, cancellationToken)
                    .ConfigureAwait(false);
                preparedFile = await localSource!.RetainAsync(preparedFile, cancellationToken).ConfigureAwait(false);
                using var input = File.OpenRead(preparedFile);
                var server = await RecheckAsync().ConfigureAwait(false);
                SponsorInterval[] segments;
                try
                {
                    segments = await SponsorApi.ReadAsync(server, grant, item.VideoId, duration, network, cancellationToken).ConfigureAwait(false);
                    sponsorStatus = "SponsorServer.Empty";
                }
                catch (Exception error) when (grant.KeepFull && error.Message is "SponsorServer.Invalid" or "SponsorServer.Unavailable" or "SponsorCut.Bad404" or "SponsorCut.Timeout")
                {
                    segments = [];
                    sponsorStatus = error.Message switch
                    {
                        "SponsorServer.Invalid" => "SponsorServer.KeptInvalid",
                        "SponsorCut.Bad404" => "SponsorCut.Kept404",
                        "SponsorCut.Timeout" => "SponsorCut.KeptTimeout",
                        _ => "SponsorServer.KeptUnavailable"
                    };
                    completionWarnings.Add(sponsorStatus);
                }
                cancellationToken.ThrowIfCancellationRequested();
                await RecheckAsync().ConfigureAwait(false);
                if (segments.Length != 0)
                {
                    storage?.Preflight(attemptDirectory, input.Length);
                    preparedFile = await ffmpeg.ApplySponsorAsync(preparedFile, attemptDirectory, item, duration, segments, cancellationToken)
                        .ConfigureAwait(false);
                    sponsorStatus = grant.Mode == SponsorBlockMode.Mark ? "SponsorServer.Marked" : "SponsorServer.Removed";
                }
            }

            IReadOnlyList<ArtifactInput> chapterFiles = [];
            if (media?.Postprocess is { } advanced)
            {
                storage?.ThrowIfBlocked();
                preparedFile = await ffmpeg.RemoveIntervalsAsync(preparedFile, attemptDirectory, advanced, cancellationToken).ConfigureAwait(false);
                preparedFile = await ffmpeg.ApplyAdvancedAsync(preparedFile, attemptDirectory, preflightMetadata, item,
                    advanced, cancellationToken).ConfigureAwait(false);
                chapterFiles = await ffmpeg.SplitChaptersAsync(preparedFile, attemptDirectory, preflightMetadata,
                    advanced, cancellationToken).ConfigureAwait(false);
            }

            if (media?.Workflow?.Streams?.Multiple == true && media.Format is { } streamSelection)
            {
                var languages = YtDlpStreamIntent.SelectedAudioLanguages(streamSelection);
                if (languages.Any(language => language is not null))
                {
                    storage?.Preflight(attemptDirectory, new FileInfo(preparedFile).Length);
                    preparedFile = await ffmpeg.PreserveSelectedLanguagesAsync(preparedFile, attemptDirectory, languages, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            update(queueItem =>
            {
                queueItem.Status = DownloadStatus.Finalizing;
                queueItem.StatusMessage = "Finalizing output file";
                queueItem.StatusMessageKey = "Queue.Detail.Finalizing";
                queueItem.ProgressPercent = 99;
            }, true);

            var keepSubtitleSidecars = subtitleFiles.Count > 0 &&
                (subtitleOptions.KeepFiles || !subtitlesEmbedded);
            if (media?.Workflow?.Streams?.Multiple == true && preparedFile != sourceForName)
                await VerifyTypedMediaAsync(preparedFile, media, cancellationToken).ConfigureAwait(false);
            var verifyPackage = MediaPackaging.Applies(media);
            if (approval is not null) await RecheckAsync().ConfigureAwait(false);
            // Public JSON omits arbitrary source URLs. Bind the sidecar to the list job by
            // publishing it with the media and retaining both digests for the Organizer.
            var writeSidecar = item.OutputOptions?.WriteSidecar ?? settings.Current.SaveMetadataJsonSidecar;
            var listSidecar = listDestination && writeSidecar && !string.IsNullOrWhiteSpace(rawMetadata);
            var needsMediaProbe = listSidecar || approval is not null || directOriginal || (verifyPackage && mediaJournal) || item.PlaylistPublicationId.HasValue ||
                item.SelectionSequence.HasValue || item.VerifyForPlaylistJoin ||
                verifiedSource is not null || typedOutput is not null || archiveReceipt is not null ||
                media?.KeepVideo is not null || media?.Workflow?.Streams?.Multiple == true ||
                partial && optionSnapshot is { SchemaVersion: >= 6 and <= YtDlpJobOptions.CurrentSchema };
            if (listDestination) DownloadOutputPolicy.NormalizeDirectory(outputDirectory);
            if ((listSidecar || !needsMediaProbe && writeSidecar) && preflightMetadata is null && !string.IsNullOrWhiteSpace(rawMetadata))
            {
                try { preflightMetadata = YtDlpMetadataReader.ReadVideo([rawMetadata], item.SourceUrl); }
                catch (InvalidDataException) { }
            }
            string? renderedName = null;
            DownloadArtifactMediaProbe? facts = null;
            if (typedOutput?.PreserveMtime == true)
                File.SetLastWriteTimeUtc(preparedFile, File.GetLastWriteTimeUtc(preparedAudio?.Original.Source ?? sourceForName));
            // Keep the probed bytes stable through planning, hashing and publication.
            using var packageLease = verifyPackage || directOriginal || localSource is not null ? File.OpenRead(preparedFile) : null;
            if (needsMediaProbe)
            {
                var finalProbe = await ffmpeg.TryProbeMediaAsync(preparedFile, cancellationToken, localArtifact: true).ConfigureAwait(false)
                    ?? throw new InvalidDataException("OutputOptions.InvalidArtifact");
                if (!finalProbe.HasVideo && !finalProbe.HasAudio) throw new InvalidDataException("OutputOptions.InvalidArtifact");
                if (directOriginal)
                {
                    if (media?.Audio is null && (media?.Remux ?? media?.Recode) is null)
                        MediaPackaging.VerifyDirectVideo(preparedFile, finalProbe, container, cancellationToken);
                    else if (finalProbe.HasProbeErrors || finalProbe.DurationSeconds is not > 0 ||
                             (media?.Audio is null ? !finalProbe.HasVideo || !finalProbe.HasAudio : finalProbe.HasVideo || !finalProbe.HasAudio))
                        throw new InvalidDataException(MediaPackaging.Invalid);
                }
                if (verifyPackage || directOriginal || localSource is not null)
                {
                    if (verifyPackage) container = MediaPackaging.Resolve(preparedFile, media!, finalProbe, cancellationToken);
                    var packaging = container switch { "aac" => "ADTS", "m4a" => "M4A (MP4)", _ => container.ToUpperInvariant() };
                    facts = new(packaging, finalProbe.VideoCodec ?? "",
                        string.Join(", ", finalProbe.AudioCodecs), finalProbe.DurationSeconds!.Value) { SponsorResult = sponsorStatus };
                }
                var namePolicy = typedOutput ?? (preparedAudio is null && localSource is null ? null : new YtDlpOutputIntent());
                if (namePolicy is not null)
                    renderedName = YtDlpOutputPolicy.Render(namePolicy, DownloadOutputArtifacts.Fields(preflightMetadata, item, finalProbe), container);
            }
            var commentResult = typedOutput?.Comments == true && item.PlaylistId is null && !partial
                ? await comments.FetchAsync(item, cancellationToken, legacy).ConfigureAwait(false) : null;
            var inputs = await DownloadOutputArtifacts.PrepareAsync(item, typedOutput ?? new(),
                writeSidecar && (needsMediaProbe || !string.IsNullOrWhiteSpace(rawMetadata)),
                preflightMetadata, attemptDirectory, preparedFile, keepSubtitleSidecars ? subtitleFiles : [],
                cancellationToken, commentResult).ConfigureAwait(false);
            if (!needsMediaProbe || facts is not null || preparedAudio is not null)
                inputs = [.. inputs.Select(input => input.Kind == DownloadArtifactKind.PrimaryMedia
                    ? input with { Format = container, MediaProbe = facts, ExpectedSha256 = preparedAudio?.AudioSha256 } : input)];
            if (originalVideo is { Source: { } source })
            {
                storage?.Preflight(outputDirectory, checked(new FileInfo(source).Length + new FileInfo(preparedFile).Length));
                inputs = [.. inputs, originalVideo];
            }
            if (approval is not null) await RecheckAsync().ConfigureAwait(false);
            publishing = true;
            var artifacts = await publisher.PublishAsync(item, preparedAudio is null && localSource is null ? attemptDirectory : sessionRoot, outputDirectory,
                renderedName ?? $"{baseName}.{container}", [.. inputs, .. chapterFiles], typedOutput?.PreserveMtime == true,
                settings.Current.ConflictBehavior, cancellationToken, archiveReceipt, partial,
                bindToJob: !legacyJournalRoute || archiveReceipt is not null, ordinary: !needsMediaProbe).ConfigureAwait(false);
            packageLease?.Dispose();
            var primary = artifacts.Single(artifact => artifact.Kind == DownloadArtifactKind.PrimaryMedia);
            var finalPath = primary.Path!;
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ArtifactsPublished);
            completionWarnings.AddRange(artifacts.Where(artifact => artifact.State == DownloadArtifactState.OptionalMissing)
                .Select(artifact => artifact.Kind == DownloadArtifactKind.Metadata && !needsMediaProbe
                    ? "metadata sidecar could not be saved" : $"could not save {artifact.Kind}"));
            var finalDuration = primary.MediaProbe?.DurationSeconds ??
                await ffmpeg.TryProbeDurationAsync(finalPath).ConfigureAwait(false);
            if (requestedRange.Mode == MediaRangeMode.Custom)
            {
                logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Validate, DiagnosticOutcome.Completed, OperationId: item.Id,
                    Counts: new(MediaSeconds: finalDuration is { } seconds && double.IsFinite(seconds) ? seconds : null)));
            }

            if ((item.OutputOptions?.StoreMetadata ?? settings.Current.StoreMetadataJson) && !string.IsNullOrWhiteSpace(rawMetadata))
            {
                try
                {
                    Directory.CreateDirectory(paths.MetadataDirectory);
                    var metadataPath = Path.Combine(paths.MetadataDirectory, $"{FileSystemUtilities.SafeIdentifier(item.VideoId)}.json");
                    var json = typedOutput is null ? rawMetadata : JsonSerializer.Serialize(
                        DownloadOutputArtifacts.Fields(preflightMetadata, item), JsonDefaults.Options);
                    await AtomicJsonFile.WriteRawJsonAsync(metadataPath, json, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    storage?.Report(ex);
                    completionWarnings.Add("internal metadata could not be saved");
                    logger.Error($"Could not save internal metadata for queue item {item.Id}.", ex);
                }
            }

            var postProcessing = await DownloadPostProcessor.ProcessAsync(finalPath, item, settings.Current, logger,
                error => storage?.Report(error), metadataAlreadyOwned: true, rawMetadata).ConfigureAwait(false);
            completionWarnings.AddRange(postProcessing.Warnings);

            await RecordCompletionAsync(item, update, finalPath, finalDuration, requestedRange, completionWarnings, artifacts, archiveReceipt, partial, sponsorStatus: sponsorStatus)
                .ConfigureAwait(false);

            if (!settings.Current.KeepTemporaryFilesAfterSuccessfulMerge && transfer?.KeepFragments != true && storage?.State.IsBlocked != true &&
                !(typedOutput?.Comments == true && artifacts.Any(a => a.Kind == DownloadArtifactKind.Metadata &&
                    a.State == DownloadArtifactState.OptionalMissing)))
            {
                TryDeleteAttemptDirectory(attemptDirectory);
                if (localSource is not null) await localSource.CleanAsync().ConfigureAwait(false);
                if (preparedAudio is not null) await workingAudio.CleanPublishedAsync(preparedAudio).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            // Storage exhaustion must never destroy the very media/recovery files
            // needed after space is restored, even with ordinary failure cleanup off.
            if (!publishing && media is null && archiveReceipt is null && error is not StoragePausedException && StorageFailureClassifier.Classify(error) == StorageFailureKind.None &&
                !settings.Current.PreservePartialDownloadsOnFailure &&
                item.AttemptCount >= item.MaximumAttempts)
                TryDeleteAttemptDirectory(attemptDirectory);
            throw;
        }
    }

    private async Task RecordCompletionAsync(DownloadQueueItem item, Action<Action<DownloadQueueItem>, bool> update,
        string finalPath, double? finalDuration, MediaTimeRange requestedRange, List<string> completionWarnings,
        DownloadArtifact[] artifacts, DownloadArchiveReceipt? archiveReceipt, bool partial, bool replay = false, string? sponsorStatus = null)
    {
        if (!partial && item.PlaylistPublicationId is { } playlistId)
            await playlistPublications.PublishAsync(playlistId, CancellationToken.None).ConfigureAwait(false);
        var prior = replay ? history.Find(item.Id) : null;
        var alreadyRecorded = prior is { Artifacts: { } priorArtifacts } &&
            prior.WasPartial == partial && string.Equals(prior.FinalPath, finalPath, StringComparison.OrdinalIgnoreCase) &&
            priorArtifacts.SequenceEqual(artifacts);
        var completedAt = alreadyRecorded ? prior!.CompletedAt : DateTimeOffset.Now;
        if (!alreadyRecorded)
        {
            try
            {
                // The Organizer also reads FileSha256 for flat playlist imports. Reuse the
                // digest already verified during publication without reopening a mutable path.
                var primaryHash = !partial && item.PlaylistImportId.HasValue &&
                    Path.GetExtension(finalPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                    ? artifacts.Single(a => a.Kind == DownloadArtifactKind.PrimaryMedia).Sha256 : null;
                await history.AddAsync(new DownloadHistoryEntry(
                    item.Id,
                    item.Title,
                    item.SourceUrl,
                    item.VideoId,
                    item.Channel,
                    QualityPreset.Find(item.QualityPresetId).DisplayName,
                    finalPath,
                    completedAt,
                    partial ? "Partial" : "Completed",
                    item.ThumbnailUrl,
                    item.QualityPresetId,
                    item.PlaylistId,
                    item.PlaylistTitle,
                    item.PlaylistIndex,
                    requestedRange, DurationSeconds: finalDuration, WasPartial: partial,
                    FileSizeBytes: HistoryOutputFacts.TryFileSize(finalPath, logger))
                { Artifacts = [.. artifacts], PlaylistImportId = item.PlaylistImportId, FileSha256 = primaryHash },
                    CancellationToken.None).ConfigureAwait(false);
                DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.HistorySaved);
            }
            catch (Exception ex)
            {
                storage?.Report(ex);
                logger.Error($"The download completed but history could not be saved for queue item {item.Id}.", ex);
                throw;
            }
        }
        if (archiveReceipt is not null)
        {
            await archives.RecordAsync(archiveReceipt, CancellationToken.None).ConfigureAwait(false);
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ArchiveSaved);
        }

        if (item.LocalSponsor is null && item.SponsorBlockOptions.Mode == SponsorBlockMode.Remove &&
            YtDlpJobOptions.MediaForEditing(item)?.Postprocess?.DisableSponsorBlock != true)
        {
            sponsorStatus = "SponsorBlock.RemoveExperimentalWarning";
            completionWarnings.Add("native SponsorBlock cut accuracy unverified");
        }

        // VOD and LIVE share History: terminal observers must see the saved output record.
        var commentExportMissing = YtDlpJobOptions.MediaForEditing(item)?.Output?.Comments == true &&
            artifacts.Any(artifact => artifact.Kind == DownloadArtifactKind.Metadata &&
                artifact.State == DownloadArtifactState.OptionalMissing);
        update(queueItem =>
        {
            queueItem.Status = partial ? DownloadStatus.Partial : DownloadStatus.Completed;
            queueItem.StatusMessage = partial ? "Potentially incomplete: missing fragments were allowed" :
                completionWarnings.Count == 0 ? "Completed" : $"Completed ({string.Join(", ", completionWarnings)})";
            queueItem.StatusMessageKey = partial ? "Transfer.PotentiallyIncomplete" : commentExportMissing ? "Comments.ExportFailed" :
                sponsorStatus ?? (completionWarnings.Count == 0 ? "Queue.Detail.Completed" : "Queue.Detail.CompletedWarnings");
            queueItem.HasPostProcessingWarnings = completionWarnings.Count != 0;
            queueItem.ProgressPercent = 100;
            queueItem.FinalFile = finalPath;
            queueItem.Artifacts = [.. artifacts];
            queueItem.CompletedAt = completedAt;
            queueItem.SpeedBytesPerSecond = null;
            queueItem.Eta = null;
            queueItem.ErrorMessage = null;
        }, true);

    }

    private static FormatSelection RequireApprovedOriginal(DownloadQueueItem item, VideoMetadata? metadata)
    {
        if (metadata is null || metadata.Id != item.VideoId || metadata.WebpageUrl != item.SourceUrl ||
            !FormatSelector.OffersOriginal(metadata, item.PreferredVideoContainer) ||
            item.SelectedFormats != FormatSelector.Select(metadata, QualityPreset.Original, item.PreferredVideoContainer))
            throw new InvalidDataException("MediaOptions.OriginalChanged");
        return item.SelectedFormats!;
    }

    private async Task<string> VerifyTypedMediaAsync(string path, YtDlpMediaIntent intent, CancellationToken token)
    {
        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var probe = await ffmpeg.TryProbeMediaAsync(path, token, localArtifact: true).ConfigureAwait(false);
        if (extension is not { Length: > 0 and <= 12 } || !extension.All(char.IsAsciiLetterOrDigit) ||
            probe is null || string.IsNullOrWhiteSpace(probe.FormatName) || (!probe.HasVideo && !probe.HasAudio) ||
            intent.Audio is not null && (!probe.HasAudio || probe.HasVideo))
            throw new InvalidDataException("MediaOptions.InvalidArtifact");
        if ((intent.Remux ?? intent.Recode) is { } target)
        {
            var format = target switch
            {
                YtDlpMediaContainer.Mkv or YtDlpMediaContainer.Webm => "matroska",
                YtDlpMediaContainer.Mp4 or YtDlpMediaContainer.Mov => "mov",
                _ => YtDlpMediaPolicy.Name(target)
            };
            if (extension != YtDlpMediaPolicy.Name(target) || !probe.FormatName.Split(',').Contains(format))
                throw new InvalidDataException("MediaOptions.ContainerMismatch");
        }
        if (intent.Recode is not null && !probe.HasVideo)
            throw new InvalidDataException("MediaOptions.InvalidArtifact");
        if (intent.Workflow?.Streams?.Multiple == true)
        {
            var (video, audioCount) = YtDlpStreamIntent.Expected(intent.Format!);
            if (extension != "mkv" || !probe.FormatName.Split(',').Contains("matroska") ||
                probe.Topology.Count(stream => stream.Kind == MediaStreamKind.Video) != video ||
                probe.Topology.Count(stream => stream.Kind == MediaStreamKind.Audio) != audioCount)
                throw new InvalidDataException("MediaOptions.StreamTopology");
        }
        if (MediaPackaging.Applies(intent))
            return MediaPackaging.Resolve(path, intent, probe, token, allowRawInput: true);
        if (intent.Audio is { } audio && !MatchesAudioFormat(audio, extension, probe))
            throw new InvalidDataException("MediaOptions.InvalidArtifact");
        return extension;
    }

    private static bool MatchesAudioFormat(YtDlpAudioFormat audio, string extension, MediaProbeResult probe)
    {
        if (audio == YtDlpAudioFormat.Best) return true;
        var (suffix, demuxers) = audio switch
        {
            YtDlpAudioFormat.Alac => ("m4a", new[] { "mov" }),
            YtDlpAudioFormat.Vorbis => ("ogg", ["ogg"]),
            YtDlpAudioFormat.Opus => ("opus", ["ogg"]),
            _ => (YtDlpMediaPolicy.Name(audio), [YtDlpMediaPolicy.Name(audio)])
        };
        var codec = audio switch
        {
            YtDlpAudioFormat.Wav => "pcm_s16le",
            _ => YtDlpMediaPolicy.Name(audio)
        };
        return extension == suffix && probe.FormatName.Split(',').Intersect(demuxers).Any() &&
            probe.AudioCodecs.Count == 1 && probe.AudioCodecs[0] == codec;
    }

    private static double? RequestedDuration(double? mediaDuration, MediaTimeRange range)
    {
        if (range.Mode == MediaRangeMode.Full) return mediaDuration;
        var end = range.End?.TotalSeconds ?? mediaDuration;
        return end is null ? null : Math.Max(0, end.Value - (range.Start?.TotalSeconds ?? 0));
    }

    internal static IProgress<DownloadProgress> CreateDownloadProgress(
        Action<Action<DownloadQueueItem>, bool> update,
        DownloadStatus status,
        string message)
    {
        var telemetry = ProcessLogContext.Vod;
        return new InlineProgress<DownloadProgress>(progress =>
        {
            telemetry?.Observe(progress);
            update(queueItem =>
            {
                queueItem.Status = status;
                queueItem.StatusMessage = message;
                queueItem.StatusMessageKey = status switch
                {
                    DownloadStatus.DownloadingVideo => "Queue.Detail.DownloadingVideo",
                    DownloadStatus.DownloadingAudio => "Queue.Detail.DownloadingAudio",
                    _ => queueItem.StatusMessageKey
                };
                queueItem.ProgressPercent = progress.Percent;
                queueItem.DownloadedBytes = progress.DownloadedBytes;
                queueItem.TotalBytes = progress.TotalBytes;
                var downloading = progress.Status.Equals("downloading", StringComparison.OrdinalIgnoreCase);
                queueItem.SpeedBytesPerSecond = downloading ? progress.SpeedBytesPerSecond : null;
                queueItem.Eta = downloading ? progress.Eta : null;
                if (progress.ObservedBytesDelta > 0)
                    queueItem.ObservedTransferBytes += Math.Min(progress.ObservedBytesDelta, long.MaxValue - queueItem.ObservedTransferBytes);
            }, false);
        });
    }

    internal static IProgress<double> CreateMergeProgress(Action<Action<DownloadQueueItem>, bool> update) =>
        new InlineProgress<double>(percent => update(queueItem => queueItem.ProgressPercent = percent, false));

    // These callbacks mutate canonical queue state, not UI controls. The process
    // runner drains stdout before returning; apply each report before the next
    // phase/terminal transition instead of leaving Progress<T> work queued behind it.
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private static void TryDeleteAttemptDirectory(string attemptDirectory)
    {
        try { Directory.Delete(attemptDirectory, recursive: true); } catch { }
    }
}
