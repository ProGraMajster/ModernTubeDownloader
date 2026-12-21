using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpClientProfile(string Value, string Provider, YtDlpReviewedRelease Release)
{
    public override string ToString() => $"{Value} · {Provider}";
}

// A receipt for an explicit, successful list operation. No entries are inferred from the source map.
public sealed partial class YtDlpClientCatalog
{
    public const string Option = "--impersonate";
    public const string Listing = "--list-impersonate-targets";
    // The native table has no end marker. A normalized digest also detects loss of entire trailing
    // rows and substitution of a well-formed client. Requalify it together with the executable.
    private const string ReviewedRows = "8e98aad6cbf39e0412a95638c3e6ff0005320b1fe497cb27794461e6cf587302";

    public ImmutableArray<YtDlpClientProfile> Rows { get; }

    private YtDlpClientCatalog(ImmutableArray<YtDlpClientProfile> rows) => Rows = rows;

    [GeneratedRegex(@"^[A-Z][a-z]+-[0-9]+(?:\.[0-9]+)*$", RegexOptions.NonBacktracking)]
    private static partial Regex FullPart();

    internal static YtDlpClientCatalog? Read(YtDlpReviewedRelease release, string stdout)
    {
        if (release.Version is not ("2026.12.06" or "2026.12.12") ||
            YtDlpReviewedReleases.Find(release.Version, release.Architecture, release.Sha256) is not { } known ||
            known.Variant != release.Variant || release.Withdrawn || !release.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id) ||
            stdout.Length is 0 or > 524288 || stdout.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n'))) return null;

        var lines = stdout.ReplaceLineEndings("\n").Trim().Split('\n', StringSplitOptions.TrimEntries);
        var index = Columns(lines[0]) is ["[info]", "Available", "impersonate", "targets"] ? 1 : 0;
        if (lines.Length < index + 3 || Columns(lines[index++]) is not ["Client", "OS", "Source"] ||
            lines[index].Length < 8 || lines[index++].Any(c => c != '-')) return null;
        var rows = ImmutableArray.CreateBuilder<YtDlpClientProfile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (; index < lines.Length; index++)
        {
            // These releases have no unavailable entries. Any other provider, annotation or changed
            // schema remains visible as raw output only, never as an enabled target.
            if (lines[index].Length > 256 || Columns(lines[index]) is not [var client, var os, "curl_cffi"] ||
                !FullPart().IsMatch(client) || !FullPart().IsMatch(os)) return null;
            var value = $"{client}:{os}".ToLowerInvariant();
            if (!seen.Add(value)) return null;
            rows.Add(new(value, "curl_cffi", known));
        }
        var canonical = string.Join('\n', rows.Select(row => row.Value));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))) == ReviewedRows
            ? new(rows.ToImmutable()) : null;

        static string[] Columns(string row) => row.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
    }

    internal YtDlpClientProfile Select(string? version, string? value)
    {
        if (version != Rows[0].Release.Version) throw new ArgumentException("Expert.ClientListNeeded");
        return Rows.FirstOrDefault(row => row.Value == value) ?? throw new ArgumentException("Expert.ClientValue");
    }
}
