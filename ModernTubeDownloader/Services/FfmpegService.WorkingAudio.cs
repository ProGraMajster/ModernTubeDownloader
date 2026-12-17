using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

public sealed partial class FfmpegService
{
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

    internal async Task<string> HashAudioPacketsAsync(string path, CancellationToken token)
    {
        await using var executable = await toolManager.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        if (executable.FfprobePath is not { } probe) throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var packets = 0;
        var invalid = false;
        var result = await processRunner.RunAsync(new ProcessRunRequest(probe,
            ["-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "mov", "-max_streams", "2",
             "-select_streams", "a:0", "-show_packets", "-show_entries", "packet=data_hash", "-show_data_hash", "sha256",
             "-of", "compact=p=1:nk=0", path], StandardOutputLine: line =>
            {
                const string marker = "data_hash=SHA256:";
                var start = line.IndexOf(marker, StringComparison.Ordinal);
                if (start < 0 || invalid) return;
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
    }
}
