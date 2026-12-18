using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed partial class FfmpegService
{
    internal async Task<string> WrapAdtsAsync(string source, string workspace, YtDlpMediaIntent intent, CancellationToken token)
    {
        if (intent.Audio != YtDlpAudioFormat.M4a || intent.WorkingAudio is not null)
            throw new InvalidDataException(MediaPackaging.M4aRequired);
        var target = Path.Combine(workspace, $"wrapped-{Guid.NewGuid():N}.m4a");
        using var locked = File.OpenRead(source);
        var (fingerprint, duration, rate) = MediaPackaging.ReadAdts(source, token, forRemux: true);
        try
        {
            await using (var executable = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false))
            {
                var result = await processRunner.RunAsync(new ProcessRunRequest(executable.ExecutablePath,
                    ["-hide_banner", "-v", "error", "-xerror", "-nostdin", "-n", "-protocol_whitelist", "file",
                     "-format_whitelist", "aac", "-f", "aac", "-i", source, "-map", "0:a:0", "-c:a", "copy",
                     "-bsf:a", "aac_adtstoasc", "-f", "ipod", target])
                { CaptureCharactersPerStream = 64 * 1024, StopOnCaptureLimit = true }, token).ConfigureAwait(false);
                if (!result.IsSuccess || result.OutputTruncated || !string.IsNullOrWhiteSpace(result.StandardErrorText))
                    throw new InvalidDataException(MediaPackaging.M4aRequired);
            }
            using var output = File.OpenRead(target);
            var probe = await TryProbeMediaAsync(target, token, localArtifact: true).ConfigureAwait(false);
            if (probe is null || MediaPackaging.Resolve(target, intent, probe, token) != "m4a" ||
                Math.Abs(probe.DurationSeconds!.Value - duration) > 0.001 ||
                fingerprint != await HashAudioPacketsAsync(target, token, rate).ConfigureAwait(false))
                throw new InvalidDataException(MediaPackaging.M4aRequired);
            return target;
        }
        catch (Exception error) when (error is InvalidDataException or ExternalProcessException or InvalidOperationException)
        {
            throw new InvalidDataException(MediaPackaging.M4aRequired, error);
        }
    }

    internal async Task ExtractWorkingAudioAsync(string source, string destination, CancellationToken token)
    {
        await using var executable = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        var result = await processRunner.RunAsync(new ProcessRunRequest(executable.ExecutablePath,
            ["-hide_banner", "-v", "error", "-xerror", "-nostdin", "-n", "-protocol_whitelist", "file",
             "-format_whitelist", "mov", "-i", source, "-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
             "-c:a", "copy", "-f", "ipod", destination])
        {
            CaptureCharactersPerStream = 64 * 1024, StopOnCaptureLimit = true,
            Started = () => DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.WorkingAudioStarted)
        }, token).ConfigureAwait(false);
        if (!result.IsSuccess || result.OutputTruncated)
            throw new ExternalProcessException("Working audio extraction failed.", result);
    }

    internal async Task<string> HashAudioPacketsAsync(string path, CancellationToken token, int? adtsRate = null)
    {
        await using var executable = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        if (executable.FfprobePath is not { } probe) throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var packets = 0;
        var invalid = false;
        var fields = adtsRate is null ? "packet=data_hash" : "packet=pts_time,dts_time,data_hash";
        var result = await processRunner.RunAsync(new ProcessRunRequest(probe,
            ["-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "mov", "-max_streams", "2",
             "-select_streams", "a:0", "-show_packets", "-show_entries", fields, "-show_data_hash", "sha256",
             "-of", "compact=p=1:nk=0", path], StandardOutputLine: line =>
            {
                const string marker = "data_hash=SHA256:";
                var start = line.IndexOf(marker, StringComparison.Ordinal);
                if (start < 0 || invalid) return;
                // The approved ADTS fallback has one 1024-sample AAC-LC block per packet
                // and no edit list. Allow one sample of rounding in the MP4 time base.
                if (adtsRate is { } rate && (!OnTimeline(line, "|pts_time=", packets, rate) ||
                                            !OnTimeline(line, "|dts_time=", packets, rate)))
                {
                    invalid = true;
                    return;
                }
                start += marker.Length;
                var end = line.IndexOf('|', start);
                var fingerprint = line[start..(end < 0 ? line.Length : end)];
                if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit) || ++packets > 4_000_000)
                {
                    invalid = true;
                    return;
                }
                digest.AppendData(Encoding.ASCII.GetBytes(fingerprint));
            }), token).ConfigureAwait(false);
        if (!result.IsSuccess || invalid || packets == 0 || !string.IsNullOrWhiteSpace(result.StandardErrorText))
            throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        return $"{packets}:{Convert.ToHexStringLower(digest.GetHashAndReset())}";

        static bool OnTimeline(string line, string key, int index, int rate)
        {
            var start = line.IndexOf(key, StringComparison.Ordinal);
            if (start < 0) return false;
            var value = line.AsSpan(start + key.Length);
            var end = value.IndexOf('|');
            return end > 0 && double.TryParse(value[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
                Math.Abs(seconds * rate - index * 1024d) <= 1;
        }
    }
}
