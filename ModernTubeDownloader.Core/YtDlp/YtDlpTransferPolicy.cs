using System.Globalization;
using System.Text.RegularExpressions;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpTransferIntent(int? ConcurrentFragments = null, long? RateBytes = null, long? ThrottledBytes = null,
    int? HttpRetries = null, int? FileRetries = null, int? FragmentRetries = null, string? RetrySleep = null,
    long? BufferBytes = null, bool? ResizeBuffer = null, long? HttpChunkBytes = null, bool? SkipMissingFragments = null,
    bool? KeepFragments = null, bool? Continue = null, bool? Part = null, bool? HlsMpegTs = null);

public static partial class YtDlpTransferPolicy
{
    private static readonly HashSet<string> options = new(StringComparer.Ordinal)
    {
        "--concurrent-fragments", "--limit-rate", "--throttled-rate", "--retries", "--file-access-retries", "--fragment-retries",
        "--retry-sleep", "--buffer-size", "--resize-buffer", "--no-resize-buffer", "--http-chunk-size", "--skip-unavailable-fragments",
        "--abort-on-unavailable-fragments", "--keep-fragments", "--no-keep-fragments", "--continue", "--no-continue",
        "--part", "--no-part", "--hls-use-mpegts", "--no-hls-use-mpegts", "--no-force-overwrites", "--force-overwrites"
    };

    public static bool OwnsOption(string name) => options.Contains(name);

    public static YtDlpTransferIntent? Freeze(YtDlpTransferIntent? shape)
    {
        if (shape is null || shape == new YtDlpTransferIntent()) return null;
        if (shape is { ConcurrentFragments: < 1 or > 16 } or { HttpRetries: < 0 or > 20 } or { FileRetries: < 0 or > 20 } or
            { FragmentRetries: < 0 or > 20 } or { RateBytes: < 1024 or > 1_073_741_824 } or
            { ThrottledBytes: < 1024 or > 1_073_741_824 } or { BufferBytes: < 1024 or > 16_777_216 } or
            { HttpChunkBytes: < 65_536 or > 67_108_864 } || shape is { Part: false, Continue: true } ||
            shape.RateBytes is { } cap && shape.ThrottledBytes >= cap)
            throw new ArgumentException("Transfer.Invalid");
        RetryExpressions(shape.RetrySleep);
        return shape;
    }

    public static bool ControlsRetries(YtDlpTransferIntent? intent) => intent is not null &&
        (intent.HttpRetries.HasValue || intent.FileRetries.HasValue || intent.FragmentRetries.HasValue || intent.RetrySleep is not null);

    public static long? ParseBytes(string? value)
    {
        if (value is null) return null;
        var match = Bytes().Match(value);
        if (!match.Success || !decimal.TryParse(match.Groups[1].ValueSpan, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount)) throw new ArgumentException("Transfer.Invalid");
        var multiplier = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "K" => 1_024,
            "M" => 1_048_576,
            "G" => 1_073_741_824,
            _ => 1
        };
        var bytes = amount * multiplier;
        if (bytes != decimal.Truncate(bytes) || bytes > long.MaxValue) throw new ArgumentException("Transfer.Invalid");
        return (long)bytes;
    }

    [GeneratedRegex(@"\A([0-9]{1,14}(?:\.[0-9]{1,3})?)([KkMmGg]?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Bytes();

    public static string[] RetryExpressions(string? value)
    {
        if (value is null) return [];
        if (value.Length > 200) throw new ArgumentException("Transfer.Invalid");
        var terms = value.Split(';', StringSplitOptions.TrimEntries);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (terms.Length > 4) throw new ArgumentException("Transfer.Invalid");
        foreach (var term in terms)
        {
            var parsed = RetryExpression().Match(term);
            if (!parsed.Success || !seen.Add(parsed.Groups[1].Value)) throw new ArgumentException("Transfer.Invalid");
            var start = int.Parse(parsed.Groups[3].ValueSpan, CultureInfo.InvariantCulture);
            if (start > 60) throw new ArgumentException("Transfer.Invalid");
            if (parsed.Groups[2].Success != parsed.Groups[4].Success) throw new ArgumentException("Transfer.Invalid");
            if (parsed.Groups[4].Success && (int.Parse(parsed.Groups[4].ValueSpan, CultureInfo.InvariantCulture) is var end && (end < start || end > 60)))
                throw new ArgumentException("Transfer.Invalid");
            if (parsed.Groups[5].Success && parsed.Groups[2].Value == "exp" && parsed.Groups[5].Value == "0")
                throw new ArgumentException("Transfer.Invalid");
        }
        return terms;
    }

    [GeneratedRegex(@"\A(http|fragment|file_access|extractor):(?:(linear|exp)=)?([0-9]{1,2})(?::([0-9]{1,2})(?::([0-9]{1}))?)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex RetryExpression();
}
