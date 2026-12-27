using ModernTubeDownloader.Models;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

internal static class DownloadPreparation
{
    internal static DownloadQueueItem PrepareVideo(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, MediaTimeRange? range = null, SubtitleOptions? subtitles = null,
        SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null, YtDlpMediaIntent? media = null, bool hasExplicitMedia = false,
        bool allowLocalWorkingAudio = false, SponsorSelection? localSponsor = null, bool localDownloads = false)
    {
        var effectiveMedia = YtDlpMediaPolicy.Freeze(hasExplicitMedia ? media : preset?.Media);
        if (effectiveMedia?.Workflow?.Network?.RequiresRouteReview == true &&
            (!localDownloads || !hasExplicitMedia || localSponsor is not null || metadata.IsLive == true ||
             metadata.MediaType is "playlist" or "multi_video" || metadata.MetadataOnly))
            throw new ArgumentException("Network.RouteJob");
        if (effectiveMedia?.Output?.CommentOptions is not null && !LocalVideoComments.IsPublicVideo(metadata, metadata.Id))
            throw new ArgumentException("CommentOptions.Scope");
        if (effectiveMedia?.Workflow?.Selection is { } selectionPolicy &&
            YtDlpSelectionPolicy.EvaluateVideo(metadata, selectionPolicy) is var verdict && verdict != SelectionDisposition.Accepted)
            throw new ArgumentException("Selection." + verdict);
        sponsorBlock = YtDlpPostprocessPolicy.ResolveSponsorBlock(effectiveMedia, sponsorBlock);
        var approved = sponsorBlock;
        var title = effectiveMedia?.Postprocess?.SponsorChapterTitle;
        if (localSponsor is not null && approved is { Mode: not SponsorBlockMode.Off })
        {
            if (!hasExplicitMedia || quality == QualityPreset.Original) throw new ArgumentException("SponsorServer.Scope");
            effectiveMedia = localSponsor.Plan(metadata, container, range, subtitles, approved, effectiveMedia);
            if (localSponsor.Processor != SponsorProcessor.NativeKeyframes) sponsorBlock = new();
        }
        else localSponsor = null;
        YtDlpPostprocessPolicy.ValidateJob(effectiveMedia, range, subtitles, sponsorBlock);
        var formats = SelectFormats(metadata, quality, container, effectiveMedia);
        if (range?.Validate(metadata.DurationSeconds) is { } rangeError)
            throw new ArgumentException(rangeError, nameof(range));
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        var item = DownloadQueueItem.FromMetadata(metadata, quality, formats, container, range, subtitles, sponsorBlock);
        item.LocalJsonSource = localDownloads && effectiveMedia?.Output?.Metadata == true &&
            LocalVideoComments.IsPublicVideo(metadata, metadata.Id) && LocalVideoComments.CanApplyOptions(item);
        item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
            (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
        preset?.ApplyOutput(item);
        if (hasExplicitMedia) item.MediaIntent = effectiveMedia;
        if (hasExplicitMedia) item.MediaProvenance = YtDlpConfigurationLevel.Job;
        item.LocalVerifiedTransfer = localDownloads && hasExplicitMedia && VerifiedHttpTransfer.HasOptions(effectiveMedia);
        if (item.LocalVerifiedTransfer && (metadata.IsLive == true || metadata.MetadataOnly ||
            metadata.MediaType is "playlist" or "multi_video" ||
            !VerifiedHttpTransfer.AcceptsOptions(effectiveMedia!, item, item.SubtitleOptions, "")))
            throw new ArgumentException("Transfer.ControlledScope");
        if (effectiveMedia?.Workflow?.Network?.RequiresRouteReview == true)
        {
            item.LocalRouteApproval = LocalRouteApproval.Create(item, effectiveMedia);
            // Even a reviewed analysis is ephemeral. Always resolve again for the approved job.
            item.RawMetadataJson = string.Empty;
            item.ThumbnailUrl = null;
            item.SelectedFormats = null;
        }
        if (localSponsor is not null)
        {
            var grant = SponsorGrant.Create(item, localSponsor, approved!, title);
            if (localSponsor.Processor == SponsorProcessor.NativeKeyframes) item.NativeSponsorCut = grant;
            else item.LocalSponsor = grant;
        }
        if (effectiveMedia?.WorkingAudio is not null)
        {
            item.LocalWorkingAudioApproved = allowLocalWorkingAudio && hasExplicitMedia;
            YtDlpJobOptions.ValidateWorkingAudioJob(item, effectiveMedia, "");
        }
        return item;
    }

    internal static IReadOnlyList<DownloadQueueItem> PreparePlaylist(PlaylistSelection selection,
        QualityPreset quality, PreferredVideoContainer container, MediaTimeRange? range = null,
        SubtitleOptions? subtitles = null, SponsorBlockOptions? sponsorBlock = null, EffectiveDownloadPreset? preset = null,
        YtDlpConfigurationLevel? subtitleLevel = null, YtDlpMediaIntent? media = null, bool hasExplicitMedia = false,
        YtDlpSelectionIntent? selectionOverride = null)
    {
        var effectiveMedia = YtDlpMediaPolicy.Freeze(hasExplicitMedia ? media : preset?.Media);
        if (effectiveMedia?.Workflow?.Network?.RequiresRouteReview == true) throw new ArgumentException("Network.RouteJob");
        if (effectiveMedia?.KeepVideo is not null) throw new ArgumentException("MediaOptions.KeepVideoScope");
        if ((!selection.IsSearch && effectiveMedia?.Output?.Comments == true) || effectiveMedia?.Output?.CommentOptions is not null)
            throw new ArgumentException("Comments.SingleVideo");
        sponsorBlock = YtDlpPostprocessPolicy.ResolveSponsorBlock(effectiveMedia, sponsorBlock);
        YtDlpPostprocessPolicy.ValidateJob(effectiveMedia, range, subtitles, sponsorBlock);
        var items = selection.CreateQueueItems(quality, container, range, subtitles, sponsorBlock, selectionOverride ?? effectiveMedia?.Workflow?.Selection,
            stopOnArchive: effectiveMedia?.Workflow?.Archive?.StopOnExisting == true);
        DownloadOptionCompatibilityValidator.EnsureSupported(range, subtitles, sponsorBlock, container);
        if (subtitles is not null) YtDlpSubtitleIntent.Freeze(subtitles);
        foreach (var item in items)
        {
            item.SubtitleProvenance = subtitleLevel ?? preset?.SubtitleLevel ??
                (subtitles is null ? YtDlpConfigurationLevel.Defaults : YtDlpConfigurationLevel.Job);
            preset?.ApplyOutput(item);
            if (hasExplicitMedia)
            {
                item.MediaIntent = effectiveMedia;
                item.MediaProvenance = YtDlpConfigurationLevel.Job;
            }
        }
        return items;
    }

    internal static FormatSelection SelectFormats(VideoMetadata metadata, QualityPreset quality,
        PreferredVideoContainer container, YtDlpMediaIntent? media)
    {
        MediaAvailabilityPolicy.EnsureDownloadable(metadata);
        if (metadata.RawJson.Length > 0 && metadata.Formats.Count == 0)
            throw new MediaAvailabilityException(MediaAvailabilityKind.Incomplete);
        if (quality == QualityPreset.Original)
        {
            var original = FormatSelector.Select(metadata, quality, container);
            ValidateOriginalOptions(media, original.VideoFormatId!);
            return original;
        }
        return media is { Mode: not YtDlpFormatMode.Mtd }
            ? new FormatSelection(null, null, "", null, false, false) : FormatSelector.Select(metadata, quality, container);
    }

    internal static void ValidateOriginalOptions(YtDlpMediaIntent? media, string id)
    {
        if (media is { Mode: YtDlpFormatMode.FormatId } && media.Format != id ||
            media?.Workflow?.Streams?.Multiple == true || media?.KeepVideo is not null)
            throw new ArgumentException("MediaOptions.OriginalConstraints");
    }
}
