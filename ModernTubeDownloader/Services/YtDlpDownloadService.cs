using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpDownloadService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    private const string FilePrefix = "MTD_FILE|";

    public async Task<string> DownloadFormatAsync(
        string sourceUrl,
        string formatId,
        string outputDirectory,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken,
        MediaTimeRange? requestedRange = null,
        SponsorBlockOptions? sponsorBlock = null,
        string? mergeOutputFormat = null,
        LiveStartPolicy? liveStartPolicy = null,
        string? outputTemplate = null,
        string? legacyArguments = null)
    {
        requestedRange ??= MediaTimeRange.Full;
        if (requestedRange.Validate(null) is { } error)
            throw new ArgumentException(error, nameof(requestedRange));
        Directory.CreateDirectory(outputDirectory);
        var arguments = new List<string>
        {
            "--ignore-config",
            "--no-playlist",
            "--newline",
            "--progress",
            "--progress-delta", "0.2",
            "--progress-template", YtDlpProgressParser.Template,
            "--windows-filenames",
            "--trim-filenames", "180",
            "--no-mtime",
            "--no-overwrites"
        };

        if (liveStartPolicy is { } policy)
        {
            // ffmpeg consumes video and audio HLS inputs concurrently. yt-dlp's
            // regular multi-format path can wait for the video LIVE stream to end
            // before it starts downloading audio.
            arguments.AddRange(["--downloader", "ffmpeg"]);
            if (policy == LiveStartPolicy.FromStart)
                arguments.Add("--live-from-start");
        }

        var suffix = new List<string>();
        if (requestedRange.Mode == MediaRangeMode.Custom)
        {
            suffix.AddRange(["--download-sections", requestedRange.ToYtDlpSection()]);
            logger.Info($"Range mode=yt-dlp-sections Requested={requestedRange.DisplayText}; no full-download fallback.");
        }
        if (sponsorBlock?.ToYtDlpCategories() is { } categories)
        {
            suffix.AddRange([sponsorBlock.Mode == SponsorBlockMode.Mark
                ? "--sponsorblock-mark" : "--sponsorblock-remove", categories]);
            if (sponsorBlock.Mode == SponsorBlockMode.Mark)
                suffix.Add("--embed-chapters");
        }
        if (!string.IsNullOrWhiteSpace(mergeOutputFormat))
            suffix.AddRange(["--merge-output-format", mergeOutputFormat]);
        suffix.AddRange([
            "-f", formatId,
            "-P", outputDirectory,
            "-o", outputTemplate ?? settings.Current.FilenameTemplate,
            "--print", $"after_move:{FilePrefix}%(filepath)s",
            "--no-simulate"
        ]);
        var composed = YtDlpInvocationComposer.Compose(arguments, legacyArguments ?? settings.Current.CustomYtDlpArguments,
            suffix, sourceUrl);

        string? reportedFile = null;
        var transfer = new DownloadTransferEstimator();
        void HandleLine(string line)
        {
            if (YtDlpProgressParser.TryParse(line, out var parsed))
                progress?.Report(transfer.Observe(parsed));
            else if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
                reportedFile = line[FilePrefix.Length..].Trim();
        }

        var operation = YtDlpOperationContract.For(liveStartPolicy is null ? YtDlpOperation.Vod : YtDlpOperation.LiveCapture,
            requiresFfmpeg: requestedRange.Mode == MediaRangeMode.Custom || sponsorBlock is { Mode: not SponsorBlockMode.Off });
        await runner.RunManagedAsync(operation, sourceUrl, composed, HandleLine,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(reportedFile) && File.Exists(reportedFile))
            return Path.GetFullPath(reportedFile);

        var files = Directory.EnumerateFiles(outputDirectory)
            .Where(path => !path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                           !path.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();

        return files.Length == 1
            ? Path.GetFullPath(files[0])
            : throw new InvalidDataException("yt-dlp completed but the downloaded file could not be identified.");
    }
}
