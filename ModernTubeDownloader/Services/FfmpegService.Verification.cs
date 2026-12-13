using System.Globalization;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed partial class FfmpegService
{
    private static readonly Dictionary<string, string> VerificationFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "mov", [".m4a"] = "mov", [".mov"] = "mov",
        [".mkv"] = "matroska", [".mka"] = "matroska", [".webm"] = "matroska", [".opus"] = "ogg", [".ogg"] = "ogg",
        [".aiff"] = "aiff",
        [".mp3"] = "mp3", [".flac"] = "flac", [".wav"] = "wav", [".avi"] = "avi", [".ts"] = "mpegts",
        [".aac"] = "aac", [".wma"] = "asf", [".wmv"] = "asf", [".m4v"] = "mov",
        [".mpg"] = "mpeg", [".mpeg"] = "mpeg", [".3gp"] = "mov", [".flv"] = "flv"
    };
    private static readonly string AllowedDemuxers = string.Join(',', VerificationFormats.Values.Distinct(StringComparer.Ordinal));

    internal async Task<MediaVerification> VerifyFinalizedFileAsync(string path, long? expectedBytes,
        double? expectedDuration, TimeSpan timeLimit, CancellationToken token)
    {
        string? version = null;
        int? exit = null;
        MediaVerification Result(MediaVerificationStatus status, MediaVerificationCode code,
            double? duration = null, bool hasVideo = false, bool hasAudio = false)
            => new(status, code, DateTimeOffset.UtcNow, version, exit, duration, hasVideo, hasAudio);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(timeLimit);
        try
        {
            token.ThrowIfCancellationRequested();
            var file = OrganizerPathSafety.LocalPath(path);
            if (!VerificationFormats.TryGetValue(Path.GetExtension(file), out var expectedFormat))
                return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.UnsupportedFile);
            var attributes = OrganizerPathSafety.CheckAncestors(file);
            if (attributes is null) return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.FileMissing);
            if ((attributes.Value & FileAttributes.Directory) != 0)
                return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.UnsupportedFile);

            // Share only reads so FFprobe and the verification lease see the same finalized file.
            await using var opened = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1, true);
            var bytes = opened.Length;
            var stamp = File.GetLastWriteTimeUtc(file);
            var creation = File.GetCreationTimeUtc(file);
            ToolUsageLease tool;
            try { tool = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, timeout.Token).ConfigureAwait(false); }
            catch (InvalidOperationException) { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.ToolUnavailable); }
            await using (tool)
            {
                if (string.IsNullOrEmpty(tool.FfprobePath))
                    return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.ToolUnavailable);
                var args = new[]
                {
                    "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", AllowedDemuxers,
                    "-max_streams", "64", "-show_program_version", "-show_entries",
                    "program_version=version:format=format_name,duration:stream=codec_type", "-of", "json", "-i", file
                };
                ProcessRunResult result;
                try
                {
                    result = await processRunner.RunAsync(new ProcessRunRequest(tool.FfprobePath, args)
                        { CaptureCharactersPerStream = 16_384 }, timeout.Token).ConfigureAwait(false);
                }
                catch (ExternalProcessException)
                { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.ToolUnavailable); }
                exit = result.ExitCode;

                if (OrganizerPathSafety.CheckAncestors(file) is null || opened.Length != bytes ||
                    File.GetLastWriteTimeUtc(file) != stamp || File.GetCreationTimeUtc(file) != creation)
                    return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.FileChanged);
                if (result.OutputTruncated) return Result(MediaVerificationStatus.Failed, MediaVerificationCode.OutputLimit);
                if (!result.IsSuccess) return Result(MediaVerificationStatus.Failed, MediaVerificationCode.ProbeFailed);
                using var json = JsonDocument.Parse(result.StandardOutputText, new JsonDocumentOptions { MaxDepth = 8 });
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return Result(MediaVerificationStatus.Failed, MediaVerificationCode.InvalidOutput);
                if (root.TryGetProperty("program_version", out var info) && Text(info, "version") is { } reported &&
                    reported.Length is > 0 and <= 80 && reported.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+'))
                    version = reported;
                if (!root.TryGetProperty("format", out var format) || Text(format, "format_name") is not { Length: > 0 } name)
                    return Result(MediaVerificationStatus.Failed, MediaVerificationCode.InvalidOutput);
                var audio = false;
                var video = false;
                if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
                    foreach (var stream in streams.EnumerateArray())
                    {
                        var codec = Text(stream, "codec_type");
                        audio |= codec == "audio";
                        video |= codec == "video";
                    }
                if (!audio && !video) return Result(MediaVerificationStatus.Failed, MediaVerificationCode.NoStreams);
                var duration = double.TryParse(Text(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
                    seconds > 0 && double.IsFinite(seconds) ? seconds : (double?)null;
                var code = !name.Split(',').Contains(expectedFormat, StringComparer.Ordinal) ? MediaVerificationCode.ContainerMismatch :
                    expectedBytes is > 0 && bytes != expectedBytes ? MediaVerificationCode.SizeChanged :
                    duration is null ? MediaVerificationCode.DurationUnknown :
                    expectedDuration is > 0 && Math.Abs(expectedDuration.Value - duration.Value) > Math.Max(2, expectedDuration.Value * 0.02)
                        ? MediaVerificationCode.DurationChanged : MediaVerificationCode.Recognized;
                return Result(code == MediaVerificationCode.Recognized ? MediaVerificationStatus.Verified : MediaVerificationStatus.Warning,
                    code, duration, video, audio);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.Timeout); }
        catch (UnauthorizedAccessException)
        { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.AccessDenied); }
        catch (FileNotFoundException)
        { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.FileMissing); }
        catch (IOException)
        { return Result(MediaVerificationStatus.Unavailable, MediaVerificationCode.FileUnavailable); }
        catch (JsonException)
        { return Result(MediaVerificationStatus.Failed, MediaVerificationCode.InvalidOutput); }
    }

    private static string? Text(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
