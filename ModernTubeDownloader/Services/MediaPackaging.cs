using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

// The private yt-dlp suffix is not the public format. Resolve it while the candidate is still private.
internal static class MediaPackaging
{
    internal const string Invalid = "MediaOptions.InvalidArtifact";
    internal const string M4aRequired = "MediaOptions.M4aRequired";

    internal static bool Applies(YtDlpMediaIntent? intent) =>
        intent?.Audio is YtDlpAudioFormat.Aac or YtDlpAudioFormat.M4a ||
        (intent?.Remux ?? intent?.Recode) is YtDlpMediaContainer.Mp4 or YtDlpMediaContainer.Mkv;

    internal static string Resolve(string path, YtDlpMediaIntent intent, MediaProbeResult probe,
        CancellationToken token, bool allowRawInput = false)
    {
        if ((!probe.HasVideo && !probe.HasAudio) || probe.DurationSeconds is not > 0 || !double.IsFinite(probe.DurationSeconds.Value) ||
            probe.HasProbeErrors || probe.Topology.Count == 0)
            throw new InvalidDataException(Invalid);
        var formats = probe.FormatName.Split(',');
        if (intent.Audio is YtDlpAudioFormat.Aac or YtDlpAudioFormat.M4a)
        {
            if (!probe.HasAudio || probe.HasVideo || probe.AudioCodecs is not ["aac"] ||
                probe.Topology.Count(s => s is { Kind: MediaStreamKind.Audio, Codec: "aac" }) != 1 ||
                probe.Topology.Any(s => s.Kind != MediaStreamKind.Audio &&
                    !(s is { Kind: MediaStreamKind.Other, Codec: "bin_data" } && formats.Contains("mp4"))))
                throw new InvalidDataException(Invalid);
            if (formats is ["aac"])
            {
                if (intent.Audio == YtDlpAudioFormat.M4a && !allowRawInput)
                    throw new InvalidDataException(M4aRequired);
                ReadAdts(path, token);
                return "aac";
            }
            if (!formats.Contains("mp4") || !formats.Contains("mov") || !IsMp4(path, token))
                throw new InvalidDataException(intent.Audio == YtDlpAudioFormat.M4a ? M4aRequired : Invalid);
            return "m4a";
        }

        var target = intent.Remux ?? intent.Recode;
        var suffix = YtDlpMediaPolicy.Name(target!.Value);
        if (!Path.GetExtension(path).Equals("." + suffix, StringComparison.OrdinalIgnoreCase) ||
            (target == YtDlpMediaContainer.Mp4
                ? !formats.Contains("mov") || !formats.Contains("mp4") || !IsMp4(path, token)
                : !formats.Contains("matroska")))
            throw new InvalidDataException("MediaOptions.ContainerMismatch");
        if (probe.HasVideo && string.IsNullOrWhiteSpace(probe.VideoCodec) || probe.AudioCodecs.Any(string.IsNullOrWhiteSpace) ||
            intent.Format == YtDlpBuiltInPresets.VideoSelector &&
            (probe.Topology.Count(s => s.Kind == MediaStreamKind.Video) != 1 ||
             probe.Topology.Count(s => s.Kind == MediaStreamKind.Audio) != 1))
            throw new InvalidDataException(Invalid);
        return suffix;
    }

    internal static void VerifyDirectVideo(string path, MediaProbeResult? probe, string container, CancellationToken token)
    {
        if (probe is not { HasVideo: true, HasAudio: true, HasProbeErrors: false, DurationSeconds: > 0,
                VideoCodec.Length: > 0, AudioCodecs.Count: > 0 } || !double.IsFinite(probe.DurationSeconds.Value) ||
            probe.AudioCodecs.Any(string.IsNullOrWhiteSpace) ||
            !Path.GetExtension(path).Equals("." + container, StringComparison.OrdinalIgnoreCase) ||
            (container == "mp4" ? !probe.FormatName.Split(',').Contains("mp4") || !IsMp4(path, token)
                : container != "mkv" || !probe.FormatName.Split(',').Contains("matroska")))
            throw new InvalidDataException(Invalid);
    }

    // Validate top-level sizes without loading media data. FFprobe verifies the track tables.
    private static bool IsMp4(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[16];
        bool type = false, movie = false, data = false;
        while (file.Position < file.Length)
        {
            token.ThrowIfCancellationRequested();
            long remaining = file.Length - file.Position;
            if (remaining < 8) return false;
            file.ReadExactly(header[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var prefix = 8;
            if (size == 1)
            {
                if (remaining < 16) return false;
                file.ReadExactly(header[8..]);
                size = BinaryPrimitives.ReadInt64BigEndian(header[8..]);
                prefix = 16;
            }
            else if (size == 0) size = remaining;
            if (size < prefix || size > remaining) return false;
            var payload = size - prefix;
            var kind = header[4..8];
            if (kind.SequenceEqual("ftyp"u8))
            {
                if (type || payload < 8 || payload % 4 != 0) return false;
                file.ReadExactly(header[..8]);
                var brand = header[..4];
                if (brand.SequenceEqual("qt  "u8) || brand.StartsWith("3g"u8)) return false;
                type = IsMp4Brand(brand);
                payload -= 8;
                while (!type && payload >= 4)
                {
                    token.ThrowIfCancellationRequested();
                    file.ReadExactly(brand);
                    type = IsMp4Brand(brand);
                    payload -= 4;
                }
                if (!type) return false;
            }
            else if (kind.SequenceEqual("moov"u8)) movie = payload > 0;
            else if (kind.SequenceEqual("mdat"u8)) data |= payload > 0;
            file.Position += payload;
        }
        return type && movie && data;
    }

    private static bool IsMp4Brand(ReadOnlySpan<byte> brand) =>
        brand.StartsWith("iso"u8) || brand.StartsWith("mp4"u8) || brand.StartsWith("M4"u8) ||
        brand.SequenceEqual("dash"u8) || brand.SequenceEqual("avc1"u8) || brand.SequenceEqual("MSNV"u8);

    // ADTS includes a variable-length header per access unit. A truncated final frame must fail
    // even when the probe inferred duration from the initial bitrate and returned success.
    internal static (string Fingerprint, double Duration, int SampleRate) ReadAdts(string path, CancellationToken token, bool forRemux = false)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        using var digest = forRemux ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        ReadOnlySpan<int> rates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];
        Span<byte> buffer = stackalloc byte[8192];
        int count = 0, rate = 0, config = -1;
        while (input.Position < input.Length)
        {
            token.ThrowIfCancellationRequested();
            if (input.Length - input.Position < 7) throw new InvalidDataException(Invalid);
            input.ReadExactly(buffer[..7]);
            int index = (buffer[2] >> 2) & 15;
            int length = ((buffer[3] & 3) << 11) | (buffer[4] << 3) | (buffer[5] >> 5);
            int header = (buffer[1] & 1) == 1 ? 7 : 9;
            if (buffer[0] != 255 || (buffer[1] & 0xF6) != 0xF0 || index >= rates.Length ||
                length <= header || length - 7 > input.Length - input.Position)
                throw new InvalidDataException(Invalid);
            int current = (buffer[2] << 2) | (buffer[3] >> 6);
            if (forRemux && (buffer[1] != 0xF1 || (buffer[2] >> 6) != 1 || (buffer[6] & 3) != 0 ||
                (current & 7) == 0 || count > 0 && current != config || count >= 4_000_000))
                throw new InvalidDataException(M4aRequired);
            rate = rates[index];
            config = current;
            count++;
            var frame = buffer[..(length - 7)];
            input.ReadExactly(frame);
            // Same ordered per-packet digest as HashAudioPacketsAsync for MP4, stripping ADTS headers.
            if (digest is not null)
                digest.AppendData(Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(frame))));
        }
        if (count == 0) throw new InvalidDataException(Invalid);
        return (digest is null ? "" : $"{count}:{Convert.ToHexStringLower(digest.GetHashAndReset())}", count * 1024d / rate, rate);
    }
}
