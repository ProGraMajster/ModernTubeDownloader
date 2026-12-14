using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class YtDlpDownloadService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    private const string FilePrefix = "MTD_FILE|";

    public Task<string> DownloadFormatAsync(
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
        string? legacyArguments = null) => DownloadAsync(sourceUrl, formatId, outputDirectory, progress, cancellationToken,
            requestedRange, sponsorBlock, mergeOutputFormat, liveStartPolicy, outputTemplate, legacyArguments, null);

    internal Task<string> DownloadMediaAsync(string sourceUrl, YtDlpMediaInvocation media, string outputDirectory,
        IProgress<DownloadProgress>? progress, CancellationToken token, MediaTimeRange range, SponsorBlockOptions? sponsorBlock,
        string? legacyArguments) => DownloadAsync(sourceUrl, null, outputDirectory, progress, token,
            range, sponsorBlock, null, null, null, legacyArguments, media);

    private async Task<string> DownloadAsync(string sourceUrl, string? formatId, string outputDirectory,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken, MediaTimeRange? requestedRange,
        SponsorBlockOptions? sponsorBlock, string? mergeOutputFormat, LiveStartPolicy? liveStartPolicy,
        string? outputTemplate, string? legacyArguments, YtDlpMediaInvocation? media)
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
            "--no-overwrites"
        };
        if (media?.Intent.Output is null) arguments.Add("--no-mtime");
        if (liveStartPolicy is null && media?.Intent.Workflow?.Transfer is null)
            arguments.Add("--abort-on-unavailable-fragments");
        if (media?.Intent.Workflow?.Transfer is not null)
            arguments.AddRange(["--http-chunk-size", "0"]);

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
        if (liveStartPolicy is null && media?.Intent.Workflow?.Transfer is null)
            suffix.AddRange(["--no-continue", "--retries", "0", "--fragment-retries", "0", "--http-chunk-size", "0"]);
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
        if (media?.Intent.Recode is not null) suffix.Add("--keep-video");
        if (media?.Intent.Postprocess?.EmbedCover == true) suffix.AddRange(["-o", "thumbnail:source.%(ext)s"]);
        if (formatId is not null) suffix.AddRange(["-f", formatId]);
        suffix.AddRange([
            "-P", outputDirectory,
            "-o", media?.Intent.Output is not null ? "source.%(ext)s" : outputTemplate ?? settings.Current.FilenameTemplate,
            "--print", $"after_move:{FilePrefix}%(filepath)s",
            "--no-simulate"
        ]);
        var legacy = legacyArguments ?? settings.Current.CustomYtDlpArguments;
        if (media is not null && Utilities.CommandLineArgumentTokenizer.UsesMediaOptions(legacy,
            media.Intent.Output is not null || media.Intent.Postprocess?.EmbedCover == true, media.Intent.Postprocess is not null,
            media.Intent.Workflow))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);
        var composed = YtDlpInvocationComposer.Compose(arguments, legacy,
            suffix, sourceUrl);

        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? reportedFile = null;
        var transfer = new DownloadTransferEstimator();
        void HandleLine(string line)
        {
            if (YtDlpProgressParser.TryParse(line, out var parsed))
                progress?.Report(transfer.Observe(parsed));
            else if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                reportedFile = line[FilePrefix.Length..].Trim();
                reported.Add(reportedFile);
            }
        }

        var operation = YtDlpOperationContract.For(liveStartPolicy is null ? YtDlpOperation.Vod : YtDlpOperation.LiveCapture,
            requiresFfmpeg: requestedRange.Mode == MediaRangeMode.Custom || sponsorBlock is { Mode: not SponsorBlockMode.Off });
        try
        {
            await runner.RunManagedAsync(operation, sourceUrl, composed, HandleLine,
                cancellationToken: cancellationToken, media: media).ConfigureAwait(false);
        }
        catch (ExternalProcessException processError) when (media is not null &&
            (media.Intent.Remux is not null || media.Intent.Merge is not null || media.Intent.Recode is not null) &&
            processError.Result?.StandardErrorText is { } details &&
            (details.Contains("not supported in container", StringComparison.OrdinalIgnoreCase) ||
             details.Contains("Could not find tag for codec", StringComparison.OrdinalIgnoreCase)))
        { throw new InvalidDataException("MediaOptions.ContainerMismatch", processError); }
        catch (ExternalProcessException processError) when (media is not null &&
            (media.Intent.Remux is not null || media.Intent.Merge is not null || media.Intent.Recode is not null) &&
            processError.Result?.StandardErrorText.Contains("Postprocessing: Conversion failed", StringComparison.OrdinalIgnoreCase) == true)
        { throw new InvalidDataException("MediaOptions.ContainerPostprocessFailed", processError); }

        if (media is not null)
        {
            if (reported.Count != 1 || string.IsNullOrWhiteSpace(reportedFile) || !Path.IsPathFullyQualified(reportedFile))
                throw new InvalidDataException("MediaOptions.MissingArtifact");
            var file = Path.GetFullPath(reportedFile);
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory)) + Path.DirectorySeparatorChar;
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                Organizer.OrganizerPathSafety.CheckAncestors(file) is not { } attributes ||
                (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || new FileInfo(file).Length == 0)
                throw new InvalidDataException("MediaOptions.InvalidArtifact");
            return file;
        }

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
