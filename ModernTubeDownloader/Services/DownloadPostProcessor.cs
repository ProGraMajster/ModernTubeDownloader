using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal sealed record DownloadPostProcessingResult(
    string? MetadataSidecarPath,
    IReadOnlyList<string> Warnings);

internal static class DownloadPostProcessor
{
    public static async Task<DownloadPostProcessingResult> ProcessAsync(
        string finalPath,
        DownloadQueueItem item,
        AppSettings settings,
        IAppLogger logger,
        Action<Exception>? storageFailure = null, bool metadataAlreadyOwned = false, string? rawMetadata = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        var warnings = new List<string>();
        string? sidecarPath = null;
        rawMetadata ??= item.RawMetadataJson;

        if (!metadataAlreadyOwned && (item.OutputOptions?.WriteSidecar ?? settings.SaveMetadataJsonSidecar) && !string.IsNullOrWhiteSpace(rawMetadata))
        {
            sidecarPath = Path.ChangeExtension(finalPath, ".json");
            try
            {
                VideoMetadata? metadata = null;
                try { metadata = YtDlpMetadataReader.ReadVideo([rawMetadata], item.SourceUrl); }
                catch (InvalidDataException) { }
                var directory = Path.GetDirectoryName(sidecarPath)!;
                using var owner = OrganizerPathSafety.HoldDirectory(directory, false, "OutputOptions.UnsafePath");
                var stage = Path.Combine(directory, $".mtd-{Guid.NewGuid():N}.partial");
                var ownsStage = false;
                try
                {
                    await using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
                    {
                        ownsStage = true;
                        await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(DownloadOutputArtifacts.PublicJson(item, metadata))).ConfigureAwait(false);
                        file.Flush(true);
                    }
                    File.Move(stage, sidecarPath, overwrite: false);
                    ownsStage = false;
                }
                finally { if (ownsStage) File.Delete(stage); }
            }
            catch (Exception ex)
            {
                storageFailure?.Invoke(ex);
                sidecarPath = null;
                warnings.Add("metadata sidecar could not be saved");
                logger.Error($"Could not save metadata sidecar for queue item {item.Id}.", ex);
            }
        }

        if ((item.OutputOptions?.UsePublishDate ?? settings.SetFileCreationTimeFromMediaPublishDate) &&
            MediaPublishTimeResolver.TryResolve(rawMetadata, out var publishTime))
        {
            try
            {
                ApplyCreationTime(finalPath, publishTime);
            }
            catch (Exception ex)
            {
                storageFailure?.Invoke(ex);
                warnings.Add("file creation date could not be set");
                logger.Error($"Could not set the creation date for queue item {item.Id} from {publishTime.SourceField}.", ex);
            }
        }

        return new DownloadPostProcessingResult(sidecarPath, warnings);
    }

    internal static void ApplyCreationTime(string path, MediaPublishTime publishTime)
    {
        if (publishTime.Precision == MediaPublishTimePrecision.ExactInstant)
        {
            File.SetCreationTimeUtc(path, publishTime.Instant.UtcDateTime);
            return;
        }

        // A YYYYMMDD value has no time zone or clock time. Treat it as the local calendar date
        // at midnight so Windows displays the same date without inventing a UTC offset.
        var calendarDate = DateTime.SpecifyKind(publishTime.Instant.Date, DateTimeKind.Unspecified);
        File.SetCreationTime(path, calendarDate);
    }
}
