using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpExpertPlan(IReadOnlyList<string> Arguments, IReadOnlyList<string> Preview,
    bool WritesReport = false, bool HasSource = false, bool CacheDisabledByCommand = false)
{
    public bool UsesPrivateCache(bool optedIn) => optedIn && HasSource && !CacheDisabledByCommand;
}

public static class YtDlpExpertPolicy
{
    public const string Id = "mtd.local-utility.v1";
    public const string ReportName = "mtd-result.txt";
    private static readonly HashSet<string> standalone = new(StringComparer.Ordinal)
    {
        "--help", "--version", "--list-extractors", "--extractor-descriptions", "--list-impersonate-targets", "--ap-list-mso"
    };
    private static readonly HashSet<string> sourceOptions = new(StringComparer.Ordinal)
    {
        "--list-formats", "--list-subs", "--list-thumbnails", "--simulate", "--print", "--dump-json", "--dump-single-json",
        "--check-formats", "--no-check-formats", "--check-all-formats", "--print-to-file"
    };
    private static readonly HashSet<string> presentation = new(StringComparer.Ordinal)
    {
        "--quiet", "--no-quiet", "--no-warnings", "--verbose", "--no-progress", "--color", "--no-cache-dir", "--compat-options"
    };
    private static readonly HashSet<string> printFields = new(StringComparer.Ordinal)
    {
        "id", "title", "extractor", "duration", "format_id", "ext", "width", "height",
        "%(id)s", "%(title)s", "%(extractor)s", "%(duration)s", "%(format_id)s", "%(ext)s"
    };
    private static readonly string[] defaults =
    [
        "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes",
        "--no-cookies", "--no-cookies-from-browser", "--no-cache-dir", "--no-playlist", "--simulate",
        "--socket-timeout", "10", "--retries", "0", "--extractor-retries", "0", "--encoding", "utf-8"
    ];

    public static IEnumerable<YtDlpOptionDefinition> Supported => YtDlpOptionCatalog.ReviewedLegacy.Options
        .Where(option => standalone.Contains(option.Name) || sourceOptions.Contains(option.Name) || presentation.Contains(option.Name));

    public static YtDlpExpertPlan Resolve(IReadOnlyList<string> tokens)
    {
        if (tokens.Count is < 1 or > 48 || tokens.Any(token => token.Length > 2048 || token.Any(char.IsControl)))
            throw new ArgumentException("Expert.Invalid");
        var argv = new List<string>(defaults);
        var tokensForPreview = new List<string>(defaults);
        var commands = 0;
        var sourceAction = false;
        var writesReport = false;
        var formatListing = false;
        var cacheDisabled = false;
        var compatibility = false;
        string? source = null;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--")
            {
                if (++index != tokens.Count - 1) throw new ArgumentException("Expert.Source");
                SetSource(tokens[index]);
                break;
            }
            if (!token.StartsWith('-'))
            {
                if (index != tokens.Count - 1) throw new ArgumentException("Expert.Source");
                SetSource(token);
                break;
            }
            var parts = token.Split('=', 2);
            if (YtDlpOptionCatalog.ReviewedLegacy.FindExact(parts[0]) is not { } option ||
                !(standalone.Contains(option.Name) || sourceOptions.Contains(option.Name) || presentation.Contains(option.Name)))
                throw new ArgumentException("Expert.Blocked");
            if (standalone.Contains(option.Name)) commands++;
            if (sourceOptions.Contains(option.Name)) sourceAction = true;
            if (option.Name == "--list-formats") formatListing = true;
            if (option.Arity == 0 && parts.Length == 2) throw new ArgumentException("Expert.Invalid");
            if (option.Name == "--no-cache-dir")
            {
                cacheDisabled = true;
                continue; // The local adapter owns the one effective switch.
            }
            if (option.Name == "--print-to-file")
            {
                if (writesReport || parts.Length != 1 || index + 2 >= tokens.Count ||
                    !printFields.Contains(tokens[index + 1]) || tokens[index + 2] != ReportName)
                    throw new ArgumentException("Expert.Value");
                writesReport = true;
                argv.AddRange([option.Name, tokens[index + 1], ReportName]);
                tokensForPreview.AddRange([option.Name, tokens[index + 1], ReportName]);
                index += 2;
                continue;
            }
            argv.Add(option.Name);
            tokensForPreview.Add(option.Name);
            if (option.Arity == 0) continue;

            var value = parts.Length == 2 ? parts[1] : ++index < tokens.Count ? tokens[index] : null;
            if (value is null || option.Name == "--print" && !printFields.Contains(value) ||
                option.Name == "--compat-options" && (compatibility || value != "list-formats") ||
                option.Name == "--color" && value is not ("never" or "auto" or "stdout:never" or "stderr:never"))
                throw new ArgumentException("Expert.Value");
            if (option.Name == "--compat-options") compatibility = true;
            argv.Add(value);
            tokensForPreview.Add(value);
        }
        if ((source is null ? commands != 1 || sourceAction : commands != 0 || !sourceAction) || compatibility && !formatListing)
            throw new ArgumentException("Expert.Source");
        if (source is not null)
        {
            argv.AddRange(["--", source]);
            tokensForPreview.AddRange(["--", "<media URL>"]);
        }
        return new(argv.AsReadOnly(), tokensForPreview.AsReadOnly(), writesReport, source is not null, cacheDisabled);

        void SetSource(string address)
        {
            if (!MediaSourceAddress.IsHttpMediaAddress(address))
                throw new ArgumentException("Expert.Source");
            source = address;
        }
    }
}
