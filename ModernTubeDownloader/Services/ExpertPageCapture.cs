using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal enum PageOutcome { Complete, Empty, Incomplete, Ambiguous, Limit, Failed, Unexpected, Changed, Timeout }

internal sealed class ExpertPage(int number, byte[] bytes)
{
    internal int Number { get; } = number;
    internal int Length => bytes.Length;
    internal string Digest { get; } = Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal string FileName => FormattableString.Invariant($"page-{Number:0000}.dump");
    internal ReadOnlySpan<byte> Bytes => bytes;
    public override string ToString() => $"#{Number:0000}   {Length:N0} B   SHA-256 {Digest}";

    // Data view only. Escape controls, non-ASCII and backslashes without interpreting a charset.
    internal string View(int offset)
    {
        if (offset < 0 || offset >= Length) throw new ArgumentOutOfRangeException(nameof(offset));
        var text = new StringBuilder();
        for (int i = offset; i < Math.Min(offset + 512, Length); i++)
        {
            if (i > offset && (i - offset) % 32 == 0) text.AppendLine();
            var value = bytes[i];
            if (value is >= 32 and <= 126 && value != '\\') text.Append((char)value);
            else text.Append($"\\x{value:x2}");
        }
        return text.ToString();
    }
}

internal sealed record ExpertPageCapture(PageOutcome Outcome, int? Exit, IReadOnlyList<ExpertPage> Pages)
{
    internal const int StreamLimit = 524288, PageLimit = 196608, TotalLimit = 327680, CountLimit = 16;
    private const string Marker = "] Dumping request to ";

    internal static ExpertPageCapture Read(ProcessRunResult result)
    {
        ExpertPageCapture Reject(PageOutcome reason) => new(reason, result.ExitCode, []);
        if (result.OutputTruncated || result.StandardOutput.Sum(s => (long)s.Length) > StreamLimit ||
            result.StandardError.Sum(s => (long)s.Length) > StreamLimit) return Reject(PageOutcome.Limit);
        if (!result.IsSuccess) return Reject(PageOutcome.Failed);
        // Bounded capture returns one raw block per pipe. Never join pipes, invent delimiters
        // or search arbitrary console lines for decodable substrings.
        var errors = string.Concat(result.StandardError);
        foreach (var error in errors.AsSpan().EnumerateLines())
            if (error.Contains("Dumping request", StringComparison.Ordinal) || LooksEncoded(error))
                return Reject(PageOutcome.Ambiguous);
        var output = string.Concat(result.StandardOutput);
        List<ExpertPage> pages = [];
        var remaining = TotalLimit;
        var pending = false;
        int offset = 0;
        while (offset < output.Length)
        {
            var end = output.IndexOf('\n', offset);
            if (end < 0) return Reject(PageOutcome.Incomplete);
            var line = output.AsSpan(offset, end - offset);
            offset = end + 1;
            if (line.EndsWith("\r")) line = line[..^1];
            if (line.ContainsAny('\r', '\0', '\x1b')) return Reject(PageOutcome.Ambiguous);
            if (!pending)
            {
                if (!line.Contains("Dumping request", StringComparison.Ordinal))
                {
                    if (LooksEncoded(line)) return Reject(PageOutcome.Ambiguous);
                    continue;
                }
                var mark = line.IndexOf(Marker, StringComparison.Ordinal);
                if (mark is < 2 or > 96 || line[0] != '[' ||
                    line[1..mark].ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_:+.-") ||
                    !ValidUrl(line[(mark + Marker.Length)..].ToString())) return Reject(PageOutcome.Ambiguous);
                pending = true;
                continue;
            }

            pending = false;
            if (line.Contains("Dumping request", StringComparison.Ordinal)) return Reject(PageOutcome.Ambiguous);
            if (line.IsEmpty || line.Length % 4 != 0) return Reject(PageOutcome.Incomplete);
            if (pages.Count == CountLimit || line.Length > PageLimit / 3 * 4) return Reject(PageOutcome.Limit);
            if (!LooksEncoded(line)) return Reject(PageOutcome.Ambiguous);
            int size = line.Length / 4 * 3 - (line.EndsWith("==") ? 2 : line.EndsWith("=") ? 1 : 0);
            if (size > remaining) return Reject(PageOutcome.Limit);
            var bytes = new byte[size];
            if (!Convert.TryFromBase64Chars(line, bytes, out var written) || written != size ||
                !line.SequenceEqual(Convert.ToBase64String(bytes))) return Reject(PageOutcome.Ambiguous);
            pages.Add(new(pages.Count + 1, bytes));
            remaining -= size;
        }
        if (pending) return Reject(PageOutcome.Incomplete);
        return new(pages.Count == 0 ? PageOutcome.Empty : PageOutcome.Complete, result.ExitCode, pages.AsReadOnly());
    }

    private static bool LooksEncoded(ReadOnlySpan<char> line) => line.Length >= 4 &&
        !line.ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    internal static bool ValidUrl(string value) =>
        value.Length is > 0 and <= 4096 && !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\') &&
        (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
        MediaSourceAddress.IsHttpMediaAddress(value) && !value.Contains("Dumping request", StringComparison.Ordinal) &&
        !value.Split("://", 2)[1].Split('/', '?', '#')[0].Contains('@');
}
