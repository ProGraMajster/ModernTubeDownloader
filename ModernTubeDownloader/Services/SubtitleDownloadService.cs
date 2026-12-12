using System.Text.RegularExpressions;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed class SubtitleDownloadService(YtDlpProcessRunner runner, SettingsService settings, IAppLogger logger)
{
    public Task<IReadOnlyList<string>> DownloadAsync(VideoMetadata metadata, SubtitleOptions options,
        string outputDirectory, string container, CancellationToken cancellationToken) =>
        DownloadAsync(metadata, options, outputDirectory, container, null, settings.Current.CustomYtDlpArguments, cancellationToken);

    internal async Task<IReadOnlyList<string>> DownloadAsync(VideoMetadata metadata, SubtitleOptions options,
        string outputDirectory, string container, YtDlpJobSnapshot? snapshot, string legacyArguments,
        CancellationToken cancellationToken)
    {
        options.Validate();
        if (!options.Enabled) return [];
        var tracks = SubtitleTrackReader.Read(metadata).Where(track => options.Source switch
        {
            SubtitleSource.Manual => !track.IsAutomatic,
            SubtitleSource.Automatic => track.IsAutomatic,
            _ => true
        }).ToArray();
        if (!tracks.Any(track => options.Languages.Any(language =>
                Regex.IsMatch(track.LanguageCode, $"^{language}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))))
        {
            logger.Warning($"No matching subtitle language MediaId={metadata.Id}.");
            return [];
        }

        Directory.CreateDirectory(outputDirectory);
        var prefix = new[]
        {
            "--ignore-config", "--no-playlist", "--skip-download", "--no-simulate",
            "--windows-filenames", "-P", outputDirectory, "-o", "subtitle.%(ext)s"
        };
        var format = YtDlpSubtitlePolicy.SelectFormat(YtDlpSubtitleIntent.Freeze(options), container);
        var legacySubtitleOptions = new List<string>();
        if (snapshot is null)
        {
            if (options.Source is SubtitleSource.Manual or SubtitleSource.Both) legacySubtitleOptions.Add("--write-subs");
            if (options.Source is SubtitleSource.Automatic or SubtitleSource.Both) legacySubtitleOptions.Add("--write-auto-subs");
            legacySubtitleOptions.AddRange(["--sub-langs", string.Join(',', options.Languages)]);
            if (format is not null)
                legacySubtitleOptions.AddRange(["--sub-format", $"{format}/best", "--convert-subs", format]);
        }
        var arguments = YtDlpInvocationComposer.Compose(prefix, legacyArguments, legacySubtitleOptions, metadata.WebpageUrl);
        var typed = snapshot is null ? null : new YtDlpSubtitleInvocation(snapshot, format);
        await runner.RunManagedAsync(YtDlpOperationContract.For(YtDlpOperation.Subtitles, requiresFfmpeg: format is not null),
            metadata.WebpageUrl, arguments, standardErrorLine: line => logger.Info($"yt-dlp subtitles: {line}"),
            cancellationToken: cancellationToken, subtitles: typed).ConfigureAwait(false);
        return Directory.EnumerateFiles(outputDirectory, "subtitle.*", SearchOption.TopDirectoryOnly)
            .Where(path => format is null
                ? Path.GetExtension(path).ToLowerInvariant() is ".srt" or ".vtt" or ".ass"
                : Path.GetExtension(path).Equals($".{format}", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
