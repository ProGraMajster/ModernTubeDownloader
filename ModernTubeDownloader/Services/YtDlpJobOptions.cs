using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal enum YtDlpJobOptionError { SnapshotUnsupported, LegacyChanged, RuntimeUnsupported, ComponentsUnavailable, MediaConflict }

internal sealed class YtDlpJobOptionException(YtDlpJobOptionError reason) : InvalidOperationException(reason.ToString())
{
    internal YtDlpJobOptionError Reason { get; } = reason;
    internal string MessageKey => "YtDlp.Job." + Reason;
}

internal static class YtDlpJobOptions
{
    internal const int CurrentSchema = 15;
    private static readonly JsonSerializerOptions SnapshotOptions = new(JsonDefaults.Options) { AllowDuplicateProperties = false };
    internal static JsonElement Capture(SubtitleOptions options, YtDlpConfigurationLevel level,
        LegacyYtDlpConfiguration legacy, YtDlpMediaIntent? media = null, YtDlpConfigurationLevel? mediaLevel = null,
        DownloadQueueItem? target = null)
    {
        if (target is not null && target.NativeSponsorCut is null && media?.Postprocess?.ForceKeyframes == true &&
            YtDlpPostprocessPolicy.ResolveSponsorBlock(media, target.SponsorBlockOptions)?.Mode == SponsorBlockMode.Remove)
            throw new ArgumentException("SponsorServer.ConsentRequired");
        target?.SponsorApproval?.Verify(target, media, legacy.Value);
        LocalRouteApproval.Verify(target, media, legacy.Value);
        if (target is not null)
            DownloadOptionCompatibilityValidator.CheckNativeSponsor(
                YtDlpPostprocessPolicy.ResolveSponsorBlock(media, target.SponsorBlockOptions), media, legacy.Value);
        var snapshot = YtDlpSubtitlePolicy.Capture(options, level, legacy.Revision, legacy.IsActive);
        if (YtDlpMediaPolicy.Freeze(media) is { } frozen)
        {
            var controlled = target is { LocalVerifiedTransfer: true } &&
                (mediaLevel ?? YtDlpConfigurationLevel.Job) == YtDlpConfigurationLevel.Job &&
                VerifiedHttpTransfer.HasOptions(frozen);
            if (controlled && !VerifiedHttpTransfer.AcceptsOptions(frozen, target!, options, legacy.Value))
                throw new ArgumentException("Transfer.ControlledScope");
            if (frozen.Workflow?.Archive is { Mode: not DownloadArchiveMode.Disabled } &&
                (frozen.Workflow.Transfer?.SkipMissingFragments ?? Utilities.CommandLineArgumentTokenizer.AllowsMissingFragments(legacy.Value)))
                throw new ArgumentException("Transfer.PartialArchive");
            if (Utilities.CommandLineArgumentTokenizer.UsesMediaOptions(legacy.Value,
                frozen.Output is not null || frozen.Postprocess?.EmbedCover == true, frozen.Postprocess is not null, frozen.Workflow))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);
            var customComments = frozen.Output?.CommentOptions is not null;
            if (customComments && (target is null || !LocalVideoComments.CanApplyOptions(target) ||
                !LocalVideoComments.SupportsRoute(frozen.Workflow?.Network)))
                throw new ArgumentException("CommentOptions.Scope");
            snapshot = snapshot with { CommentVideoId = customComments ? target!.VideoId : null,
                SponsorRevision = target?.SponsorApproval?.Revision,
                SchemaVersion = frozen.Workflow?.Network?.RequiresRouteReview == true ? 15 :
                target?.SponsorApproval is { } approval ? (approval.Processor is null ? 13 : 14) : customComments ? 12 : frozen.WorkingAudio is not null ? 11 :
                frozen.Output?.Comments is not null ? 10 : frozen.KeepVideo is not null ? 9 : frozen.Output?.ThumbnailFormat is not null ? 8 :
                NeedsStage3DPolicy(frozen) ? 7 : frozen.Workflow is not null ? 6 :
                frozen.Postprocess is not null ? 5 : frozen.Output is not null ? 4 :
                frozen.Recode is null && !UsesExpandedContainer(frozen) ? 2 : 3,
                Media = frozen, MediaPolicyId = controlled ? VerifiedHttpTransfer.OptionsPolicy : YtDlpMediaPolicy.Id,
                MediaProvenance = mediaLevel ?? YtDlpConfigurationLevel.Job };
        }
        return JsonSerializer.SerializeToElement(snapshot, JsonDefaults.Options);
    }

    internal static JsonElement Capture(DownloadQueueItem item, LegacyYtDlpConfiguration legacy)
    {
        if (item.QualityPresetId == QualityPreset.Original.Id && Utilities.CommandLineArgumentTokenizer.UsesMatchFilters(legacy.Value))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);
        ValidateKeepVideoJob(item, item.MediaIntent, legacy.Value);
        ValidateWorkingAudioJob(item, item.MediaIntent, legacy.Value);
        YtDlpPostprocessPolicy.ValidateJob(item.MediaIntent, item.RequestedRange, item.SubtitleOptions,
            YtDlpPostprocessPolicy.ResolveSponsorBlock(item.MediaIntent, item.SponsorBlockOptions));
        return Capture(item.SubtitleOptions, item.SubtitleProvenance, legacy, item.MediaIntent, item.MediaProvenance, item);
    }

    internal static void CaptureQueueEdit(DownloadQueueItem item, DownloadQueueItem draft, VideoMetadata metadata,
        LegacyYtDlpConfiguration legacy)
    {
        // The admission flag is transient. A reopened job gets its transfer policy
        // from the saved snapshot, never from the presence of legacy values alone.
        draft.LocalVerifiedTransfer = false;
        if (VerifiedHttpTransfer.HasOptions(draft.MediaIntent))
        {
            var previous = Read(item, legacy);
            var before = (previous?.Media ?? item.MediaIntent)?.Workflow?.Transfer;
            var next = draft.MediaIntent!.Workflow!.Transfer!;
            draft.LocalVerifiedTransfer = previous?.MediaPolicyId == VerifiedHttpTransfer.OptionsPolicy ||
                previous is null && item.LocalVerifiedTransfer ||
                next.HttpRetries is not null && next.HttpRetries != before?.HttpRetries ||
                next.FragmentRetries is not null && next.FragmentRetries != before?.FragmentRetries ||
                next.HttpChunkBytes is not null && next.HttpChunkBytes != before?.HttpChunkBytes;
            if (draft.LocalVerifiedTransfer && (metadata.IsLive == true || metadata.MetadataOnly ||
                metadata.MediaType is "playlist" or "multi_video"))
                throw new ArgumentException("Transfer.ControlledScope");
        }
        draft.MediaProvenance = draft.SubtitleProvenance = YtDlpConfigurationLevel.Job;
        draft.YtDlpOptionSnapshot = Capture(draft, legacy);
    }

    internal static YtDlpMediaIntent? MediaForEditing(DownloadQueueItem item)
    {
        if (item.MediaIntent is { } prepared) return prepared;
        try
        {
            return item.YtDlpOptionSnapshot?.Deserialize<YtDlpJobSnapshot>(JsonDefaults.Options) is
                { SchemaVersion: >= 2 and <= CurrentSchema, MediaPolicyId: YtDlpMediaPolicy.Id or VerifiedHttpTransfer.OptionsPolicy } snapshot ? snapshot.Media : null;
        }
        catch (JsonException) { return null; }
    }

    internal static YtDlpJobSnapshot? Read(DownloadQueueItem item, LegacyYtDlpConfiguration legacy)
    {
        if (item.YtDlpOptionSnapshot is not { } json)
            return item.SponsorApproval is null && item.LocalRouteApproval is null ? null :
                throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
        YtDlpJobSnapshot? snapshot;
        try { snapshot = json.Deserialize<YtDlpJobSnapshot>(SnapshotOptions); }
        catch (JsonException) { throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported); }

        if (snapshot is not { SchemaVersion: >= 1 and <= CurrentSchema, PolicyId: YtDlpSubtitlePolicy.Id,
                PairedHostId: null, Context: YtDlpOperation.Subtitles, Subtitles: { } intent } ||
            snapshot.Catalog != YtDlpSubtitlePolicy.Catalog.Identity || !Enum.IsDefined(snapshot.SubtitleProvenance) ||
            intent.Languages.IsDefault || snapshot.ExpectedArtifacts.IsDefault ||
            (snapshot.SchemaVersion is 13 or 14) != (item.SponsorApproval is not null) ||
            (snapshot.SchemaVersion == 15) != (snapshot.Media?.Workflow?.Network?.RequiresRouteReview == true) ||
            (snapshot.SchemaVersion == 15) != (item.LocalRouteApproval is not null) ||
            (snapshot.SchemaVersion == 14) != (item.SponsorApproval?.Processor is not null) ||
            snapshot.SponsorRevision != item.SponsorApproval?.Revision ||
            snapshot.SchemaVersion < 13 && (snapshot.SchemaVersion == 12) != (snapshot.CommentVideoId is not null) ||
            snapshot.CommentVideoId is not null && (snapshot.CommentVideoId != item.VideoId || !LocalVideoComments.CanApplyOptions(item)))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);

        YtDlpJobSnapshot normalized;
        try
        {
            normalized = YtDlpSubtitlePolicy.Capture(intent.ToOptions(), snapshot.SubtitleProvenance,
                snapshot.LegacyRevision, snapshot.UsesLegacyOptions);
            if (snapshot.SchemaVersion >= 2)
            {
                if (snapshot.MediaPolicyId is not (YtDlpMediaPolicy.Id or VerifiedHttpTransfer.OptionsPolicy) || snapshot.MediaProvenance is not { } source ||
                    !Enum.IsDefined(source) || YtDlpMediaPolicy.Freeze(snapshot.Media) is not { } media)
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                if (snapshot.MediaPolicyId == VerifiedHttpTransfer.OptionsPolicy &&
                    (source != YtDlpConfigurationLevel.Job || !VerifiedHttpTransfer.AcceptsOptions(media, item, intent.ToOptions(), legacy.Value)))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                if (snapshot.SchemaVersion == 2 && (media.Recode is not null || UsesExpandedContainer(media)))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                if (snapshot.SchemaVersion < 5 && (snapshot.SchemaVersion == 4) != (media.Output is not null) ||
                    snapshot.SchemaVersion < 6 && (snapshot.SchemaVersion == 5) != (media.Postprocess is not null) ||
                    snapshot.SchemaVersion <= 7 && (snapshot.SchemaVersion >= 6) != (media.Workflow is not null) ||
                    snapshot.SchemaVersion <= 7 && (snapshot.SchemaVersion == 7) != NeedsStage3DPolicy(media) ||
                    snapshot.SchemaVersion <= 8 && (snapshot.SchemaVersion == 8) != (media.Output?.ThumbnailFormat is not null) ||
                    snapshot.SchemaVersion <= 9 && (snapshot.SchemaVersion == 9) != (media.KeepVideo is not null) ||
                    snapshot.SchemaVersion <= 10 && (snapshot.SchemaVersion == 10) != (media.Output?.Comments is not null) ||
                    (snapshot.SchemaVersion == 11) != (media.WorkingAudio is not null) ||
                    (snapshot.CommentVideoId is not null) != (media.Output?.CommentOptions is not null) ||
                    snapshot.CommentVideoId is not null && !LocalVideoComments.SupportsRoute(media.Workflow?.Network))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                normalized = normalized with { SchemaVersion = snapshot.SchemaVersion, MediaPolicyId = snapshot.MediaPolicyId,
                    MediaProvenance = source, Media = media, CommentVideoId = snapshot.CommentVideoId,
                    SponsorRevision = snapshot.SponsorRevision };
                if ((item.LocalSponsor is not null || item.LocalRouteApproval is not null) && intent.ToOptions().Enabled)
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
                item.SponsorApproval?.Verify(item, media, legacy.Value);
                LocalRouteApproval.Verify(item, media, legacy.Value);
            }
            else if (snapshot.Media is not null || snapshot.MediaPolicyId is not null || snapshot.MediaProvenance is not null)
                throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
        }
        catch (ArgumentException) { throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported); }
        if (normalized.RequiredTools != snapshot.RequiredTools ||
            !normalized.ExpectedArtifacts.SequenceEqual(snapshot.ExpectedArtifacts))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
        if (snapshot.UsesLegacyOptions != legacy.IsActive ||
            snapshot.UsesLegacyOptions && snapshot.LegacyRevision != legacy.Revision)
            throw new YtDlpJobOptionException(YtDlpJobOptionError.LegacyChanged);
        if (normalized.Media is { } intentMedia && Utilities.CommandLineArgumentTokenizer.UsesMediaOptions(legacy.Value,
            intentMedia.Output is not null || intentMedia.Postprocess?.EmbedCover == true, intentMedia.Postprocess is not null, intentMedia.Workflow))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);

        return normalized;
    }

    internal static void ValidateWorkingAudioJob(DownloadQueueItem item, YtDlpMediaIntent? media, string legacyArguments)
    {
        if (media?.WorkingAudio is not null && (!item.LocalWorkingAudioApproved || item.PlaylistId is not null ||
            item.LiveSession is not null || item.VerifyForPlaylistJoin || item.ExpectedYoutubeMediaId is not null ||
            item.RequestedRange?.Mode == MediaRangeMode.Custom || item.SubtitleOptions.Enabled || item.SponsorBlockOptions.Mode != SponsorBlockMode.Off ||
            !string.IsNullOrWhiteSpace(legacyArguments)))
            throw new ArgumentException("MediaOptions.WorkingAudioScope");
    }

    internal static void ValidateKeepVideoJob(DownloadQueueItem item, YtDlpMediaIntent? media, string legacyArguments)
    {
        if (media?.KeepVideo is not null && (item.PlaylistId is not null || item.LiveSession is not null ||
            Utilities.CommandLineArgumentTokenizer.AllowsMissingFragments(legacyArguments)))
            throw new ArgumentException("MediaOptions.KeepVideoScope");
    }

    private static bool UsesExpandedContainer(YtDlpMediaIntent intent) =>
        intent.Merge is YtDlpMediaContainer.Avi or YtDlpMediaContainer.Flv ||
        intent.Remux is YtDlpMediaContainer.Avi or YtDlpMediaContainer.Flv;

    private static bool NeedsStage3DPolicy(YtDlpMediaIntent media) =>
        media.Workflow is { Streams: not null } or { ScopedMedia: not null };
}
