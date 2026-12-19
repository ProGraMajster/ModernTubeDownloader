using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal sealed record YtDlpDownloadedMedia(string Primary, string? OriginalVideo = null);

public sealed class YtDlpDownloadService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    private const string FilePrefix = "MTD_FILE|";
    private const string OriginalPrefix = "MTD_ORIGINAL_VIDEO|";
    private const string DirectTemplate = """before_dl:{"mtd_direct":%(direct)j,"extractor":%(extractor_key)j,"format":%(format_id)j,"url":%(url)j}""";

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
        string? legacyArguments = null, bool directOriginal = false) => (await DownloadAsync(sourceUrl, formatId, outputDirectory, progress, cancellationToken,
            requestedRange, sponsorBlock, mergeOutputFormat, liveStartPolicy, outputTemplate, legacyArguments, null, directOriginal)
            .ConfigureAwait(false)).Primary;

    internal Task<YtDlpDownloadedMedia> DownloadMediaAsync(string sourceUrl, YtDlpMediaInvocation media, string outputDirectory,
        IProgress<DownloadProgress>? progress, CancellationToken token, MediaTimeRange range, SponsorBlockOptions? sponsorBlock,
        string? legacyArguments, bool directOriginal = false) => DownloadAsync(sourceUrl, null, outputDirectory, progress, token,
            range, sponsorBlock, null, null, null, legacyArguments, media, directOriginal);

    private async Task<YtDlpDownloadedMedia> DownloadAsync(string sourceUrl, string? formatId, string outputDirectory,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken, MediaTimeRange? requestedRange,
        SponsorBlockOptions? sponsorBlock, string? mergeOutputFormat, LiveStartPolicy? liveStartPolicy,
        string? outputTemplate, string? legacyArguments, YtDlpMediaInvocation? media, bool directOriginal)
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
            "--progress-template", liveStartPolicy is null ? YtDlpProgressParser.Template + "|%(info.format_id)j" : YtDlpProgressParser.Template,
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
        // Inspect the private input as well as an extracted audio result. A mislabeled audio
        // file must not establish that the approved video was downloaded.
        var verifyInput = directOriginal && media?.Intent.Audio is not null;
        if (verifyInput) suffix.Add("--keep-video");
        var keepVideo = verifyInput || media?.Intent.KeepVideo == true && media.Intent.WorkingAudio is null;
        if (directOriginal)
        {
            // yt-dlp ORs repeated filters. Never weaken a user filter by appending an alternative.
            if (Utilities.CommandLineArgumentTokenizer.UsesMatchFilters(legacyArguments ?? settings.Current.CustomYtDlpArguments))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);
            suffix.AddRange(["--match-filters", "direct & extractor_key=Generic & format_id=mp4", "--print", DirectTemplate]);
        }
        if (keepVideo) suffix.AddRange(["--print", $"before_dl:{OriginalPrefix}%(_filename)j"]);
        if (media?.Intent.Postprocess?.EmbedCover == true) suffix.AddRange(["-o", "thumbnail:source.%(ext)s"]);
        if (formatId is not null) suffix.AddRange(["-f", formatId]);
        suffix.AddRange([
            "-P", outputDirectory,
            "-o", media?.Intent.Output is not null ? "source.%(ext)s" : outputTemplate ?? settings.Current.FilenameTemplate,
            "--print", $"after_move:{FilePrefix}%(filepath)s",
            "--no-simulate"
        ]);
        var legacy = legacyArguments ?? settings.Current.CustomYtDlpArguments;
        DownloadOptionCompatibilityValidator.CheckNativeSponsor(sponsorBlock, media?.Intent, legacy);
        if (media is not null && Utilities.CommandLineArgumentTokenizer.UsesMediaOptions(legacy,
            media.Intent.Output is not null || media.Intent.Postprocess?.EmbedCover == true, media.Intent.Postprocess is not null,
            media.Intent.Workflow))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.MediaConflict);
        var composed = YtDlpInvocationComposer.Compose(arguments, legacy,
            suffix, sourceUrl);

        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var originals = new HashSet<string>(StringComparer.Ordinal);
        string? reportedFile = null;
        var directReports = 0;
        var identityMatches = false;
        var transfer = new DownloadTransferEstimator();
        void HandleLine(string line)
        {
            if (directOriginal && line.StartsWith("{\"mtd_direct\"", StringComparison.Ordinal))
            {
                directReports++;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var report = document.RootElement;
                    identityMatches = report.TryGetProperty("mtd_direct", out var direct) && direct.ValueKind == JsonValueKind.True &&
                        report.TryGetProperty("extractor", out var extractor) && extractor.ValueEquals("Generic") &&
                        report.TryGetProperty("format", out var format) && format.ValueEquals("mp4") &&
                        report.TryGetProperty("url", out var url) && url.ValueEquals(sourceUrl);
                }
                catch (JsonException) { identityMatches = false; }
            }
            else if (YtDlpProgressParser.TryParse(line, out var parsed))
                progress?.Report(transfer.Observe(parsed));
            else if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                reportedFile = line[FilePrefix.Length..].Trim();
                reported.Add(reportedFile);
            }
            else if (keepVideo && line.StartsWith(OriginalPrefix, StringComparison.Ordinal))
                originals.Add(line[OriginalPrefix.Length..]);
        }

        var operation = YtDlpOperationContract.For(liveStartPolicy is null ? YtDlpOperation.Vod : YtDlpOperation.LiveCapture,
            requiresFfmpeg: requestedRange.Mode == MediaRangeMode.Custom || sponsorBlock is { Mode: not SponsorBlockMode.Off });
        try
        {
            await runner.RunManagedAsync(operation, sourceUrl, composed, HandleLine,
                cancellationToken: cancellationToken, media: media).ConfigureAwait(false);
        }
        catch (ExternalProcessException processError) when (media?.Intent.KeepVideo is not null &&
            processError.Result?.StandardErrorText.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase) == true)
        { throw new InvalidDataException("MediaOptions.KeepVideoScope", processError); }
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

        if (directOriginal && (directReports != 1 || !identityMatches)) throw new InvalidDataException("MediaOptions.OriginalChanged");
        if (media is not null || directOriginal)
        {
            if (reported.Count != 1 || string.IsNullOrWhiteSpace(reportedFile) || !Path.IsPathFullyQualified(reportedFile))
                throw new InvalidDataException("MediaOptions.MissingArtifact");
            var file = Path.GetFullPath(reportedFile);
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory)) + Path.DirectorySeparatorChar;
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                Organizer.OrganizerPathSafety.CheckAncestors(file) is not { } attributes ||
                (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || new FileInfo(file).Length == 0)
                throw new InvalidDataException("MediaOptions.InvalidArtifact");
            if (!keepVideo) return new(file);
            string? original;
            try { original = originals.Count == 1 ? JsonSerializer.Deserialize<string>(originals.Single()) : null; }
            catch (JsonException invalidMarker) { throw new InvalidDataException("MediaOptions.KeepVideoMissing", invalidMarker); }
            if (string.IsNullOrWhiteSpace(original) || !Path.IsPathFullyQualified(original))
                throw new InvalidDataException("MediaOptions.KeepVideoMissing");
            original = Path.GetFullPath(original);
            if (!original.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(original, Path.ChangeExtension(file, ".mp4"), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(original, file, StringComparison.OrdinalIgnoreCase) ||
                Organizer.OrganizerPathSafety.CheckAncestors(original) is not { } originalAttributes ||
                (originalAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                new FileInfo(original).Length == 0)
                throw new InvalidDataException("MediaOptions.KeepVideoMissing");
            return new(file, original);
        }

        if (!string.IsNullOrWhiteSpace(reportedFile) && File.Exists(reportedFile))
            return new(Path.GetFullPath(reportedFile));

        var files = Directory.EnumerateFiles(outputDirectory)
            .Where(path => !path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                           !path.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();

        return files.Length == 1
            ? new(Path.GetFullPath(files[0]))
            : throw new InvalidDataException("yt-dlp completed but the downloaded file could not be identified.");
    }
}
