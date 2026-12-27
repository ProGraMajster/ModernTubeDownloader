using System.Collections.Immutable;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpExpertRestriction(YtDlpOptionDefinition Option, string Origin);

public sealed record YtDlpExpertPlan(IReadOnlyList<string> Arguments, IReadOnlyList<string> Preview,
    bool WritesReport = false, bool HasSource = false, bool CacheDisabledByCommand = false, YtDlpPresetPlan? Presets = null)
{
    public ImmutableArray<YtDlpExpertRestriction> Restrictions { get; internal init; } = [];
    public YtDlpClientProfile? Client { get; internal init; }
    public bool ListsClients => !HasSource && Arguments.Contains(YtDlpClientCatalog.Listing);
    public bool UsesPrivateCache(bool optedIn) => optedIn && HasSource && !CacheDisabledByCommand;
    public bool DenoDisabledByCommand { get; internal init; }
    public bool UsesDeno(bool optedIn) => optedIn && HasSource && !DenoDisabledByCommand;

    public void VerifyClientEnvironment(bool enableCache, bool enableDeno)
    {
        if (Client is not null && (UsesPrivateCache(enableCache) || UsesDeno(enableDeno)))
            throw new ArgumentException("Expert.ClientEnvironment");
    }

    // Check the final projection after the managed cache and runtime adapters have run.
    public void VerifyRestrictions(IReadOnlyList<string> arguments)
    {
        if (Client is not null && !arguments.SequenceEqual(Arguments))
            throw new ArgumentException("Expert.ClientScope");
        var index = 0;
        var clientSeen = false;
        var count = arguments.Count;
        if (HasSource)
        {
            if (count < 2 || arguments[^2] != "--" || arguments[^1] != Arguments[^1])
                throw new ArgumentException("Expert.Source");
            count -= 2;
        }
        for (var position = 0; position < count; position++)
        {
            var token = arguments[position];
            if (!token.StartsWith('-')) continue;
            var option = YtDlpOptionCatalog.ReviewedLegacy.FindExact(token);
            if (option is null || option.Name is "--exec" or "--exec-before-download" or "--no-exec-before-download" or "--mark-watched")
                throw new ArgumentException("Expert.Blocked");
            if (option.Name == YtDlpClientCatalog.Option)
            {
                if (Client is null || clientSeen || !HasSource || ++position >= count || arguments[position] != Client.Value)
                    throw new ArgumentException("Expert.ClientValue");
                clientSeen = true;
            }
            if (!YtDlpExpertPolicy.IsRestriction(option)) continue;
            if (!HasSource || token != option.Name || index >= Restrictions.Length || Restrictions[index].Option != option)
                throw new ArgumentException("Expert.Blocked");
            index++;
        }
        if (index != Restrictions.Length || clientSeen != (Client is not null)) throw new ArgumentException("Expert.Blocked");
    }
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
        "--quiet", "--no-quiet", "--no-warnings", "--verbose", "--no-progress", "--color", "--compat-options"
    };
    private static readonly HashSet<string> disabledByDefault = new(StringComparer.Ordinal)
    {
        "--no-cache-dir", "--no-plugin-dirs", "--no-js-runtimes", "--no-remote-components"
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

    private static bool IsUtilityOption(YtDlpOptionDefinition option) =>
        standalone.Contains(option.Name) || sourceOptions.Contains(option.Name) || presentation.Contains(option.Name) ||
        disabledByDefault.Contains(option.Name);

    public static bool IsRestriction(YtDlpOptionDefinition option) =>
        option.Arity == 0 && option.Name is "--no-mark-watched" or "--no-exec";

    public static IEnumerable<YtDlpOptionDefinition> Supported => YtDlpOptionCatalog.ReviewedLegacy.Options
        .Where(option => IsUtilityOption(option) || IsRestriction(option) || option.Name == YtDlpClientCatalog.Option);

    public static YtDlpExpertPlan Resolve(IReadOnlyList<string> tokens, string? version = null,
        IReadOnlyList<string>? origins = null, bool previewOnly = false, YtDlpClientCatalog? clients = null)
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
        var denoDisabled = false;
        var compatibility = false;
        var changes = new List<YtDlpPresetChange>();
        var restrictions = new List<YtDlpExpertRestriction>();
        YtDlpClientProfile? client = null;
        var clientCompatible = true;
        var expansions = 0;
        var order = 0;
        var expandedCount = tokens.Count;
        var incompatibleAction = false;
        var printsFormat = false;
        YtDlpPresetPlan? presets = null;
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
            // Only the five reviewed -tNAME forms expand. No general short option bundling.
            var parts = token.StartsWith("-t", StringComparison.Ordinal) && YtDlpBuiltInPresets.Names.Contains(token[2..])
                ? new[] { "-t", token[2..] } : token.Split('=', 2);
            if (YtDlpOptionCatalog.ReviewedLegacy.FindExact(parts[0]) is not { } option)
                throw new ArgumentException("Expert.Blocked");
            if (option.Name == YtDlpClientCatalog.Option)
            {
                if (origins is not null && origins[index] != "CLI") throw new ArgumentException("Expert.ClientFile");
                if (client is not null) throw new ArgumentException("Expert.ClientOnce");
                if (clients is null) throw new ArgumentException("Expert.ClientListNeeded");
                if (option.Arity != 1 || parts[0] != option.Name) throw new ArgumentException("Expert.ClientValue");
                var target = parts.Length == 2 ? parts[1] : ++index < tokens.Count ? tokens[index] : null;
                client = clients.Select(version, target);
                Add(option.Name, client.Value);
                continue;
            }
            if (!IsRestriction(option) && !disabledByDefault.Contains(option.Name) &&
                option.Name is not ("--simulate" or "--print" or "--list-formats"))
                clientCompatible = false;
            if (option.Name is "--preset-alias" or "--merge-output-format" or "--remux-video" or "--format-sort")
            {
                var origin = origins?[index] ?? "CLI";
                var argument = parts.Length == 2 ? parts[1] : ++index < tokens.Count ? tokens[index] : null;
                if (string.IsNullOrEmpty(argument) || argument == "--") throw new ArgumentException("Expert.Value");
                if (option.Name == "--preset-alias")
                {
                    if (++expansions > 8) throw new ArgumentException("Expert.Invalid");
                    var fields = YtDlpBuiltInPresets.Expand(argument, origin, ++order);
                    expandedCount += fields.Sum(f => f.Value is null ? 1 : 2) - (parts.Length == 2 ? 1 : 2);
                    if (expandedCount > 48) throw new ArgumentException("Expert.Invalid");
                    changes.AddRange(fields);
                }
                else
                {
                    if (option.Name == "--format-sort" ? argument is not ("res" or YtDlpBuiltInPresets.Mp4Sort)
                        : argument is not ("mp4" or "mkv")) throw new ArgumentException("Expert.Value");
                    changes.Add(new(option.Name, argument, origin, null, ++order));
                }
                continue;
            }
            if (IsRestriction(option))
            {
                if (parts.Length != 1 || token != option.Name) throw new ArgumentException("Expert.Invalid");
                restrictions.Add(new(option, origins?[index] ?? "CLI"));
                argv.Add(option.Name);
                tokensForPreview.Add(option.Name);
                continue;
            }
            if (!IsUtilityOption(option))
                throw new ArgumentException("Expert.Blocked");
            if (sourceOptions.Contains(option.Name) && option.Name is not ("--simulate" or "--print")) incompatibleAction = true;
            if (standalone.Contains(option.Name)) commands++;
            if (sourceOptions.Contains(option.Name)) sourceAction = true;
            if (option.Name == "--list-formats") formatListing = true;
            if (option.Arity == 0 && parts.Length == 2) throw new ArgumentException("Expert.Invalid");
            if (disabledByDefault.Contains(option.Name))
            {
                if (token != option.Name) throw new ArgumentException("Expert.Invalid");
                cacheDisabled |= option.Name == "--no-cache-dir";
                denoDisabled |= option.Name == "--no-js-runtimes";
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
            if (option.Name == "--print" && value is "format_id" or "%(format_id)s") printsFormat = true;
            if (option.Name == "--print" && value is not ("id" or "format_id")) clientCompatible = false;
            argv.Add(value);
            tokensForPreview.Add(value);
        }
        if (client is not null && (!clientCompatible || source is null || !sourceAction ||
            formatListing && argv.Contains("--print"))) throw new ArgumentException("Expert.ClientScope");
        if (changes.Count > 0)
        {
            if (expansions == 0) throw new ArgumentException("Expert.Blocked");
            if (commands != 0 || incompatibleAction || compatibility) throw new ArgumentException("Expert.PresetAction");
            presets = new(YtDlpBuiltInPresets.Reviewed(version), [.. changes]);
            sourceAction = true;
            // Only project reviewed analysis fields. The empty FFmpeg directory would otherwise
            // switch native selection to the best combined stream even when a merger is planned.
            foreach (var field in changes.Where(presets.Effective).Where(c => c.Analysis))
            {
                if (field.Option is not ("--format" or "--format-sort" or "--sleep-requests") ||
                    field.Value is null || field.Value.StartsWith('-')) throw new ArgumentException("Expert.Blocked");
                Add(field.Option, field.Value);
            }
            if (!changes.Any(c => c.Option == "--format")) Add("--format", YtDlpBuiltInPresets.VideoSelector);
            if (!printsFormat) Add("--print", "format_id");
        }
        if (restrictions.Count != 0 && source is null) throw new ArgumentException("Expert.Source");
        if ((source is null ? !(previewOnly && presets is not null) && (commands != 1 || sourceAction)
            : commands != 0 || !sourceAction) || compatibility && !formatListing)
            throw new ArgumentException("Expert.Source");
        if (source is not null)
        {
            argv.AddRange(["--", source]);
            tokensForPreview.AddRange(["--", "<media URL>"]);
        }
        return new(argv.AsReadOnly(), tokensForPreview.AsReadOnly(), writesReport, source is not null, cacheDisabled, presets)
        {
            Restrictions = [.. restrictions], Client = client, DenoDisabledByCommand = denoDisabled
        };

        void Add(string name, string value)
        {
            argv.AddRange([name, value]);
            tokensForPreview.AddRange([name, value]);
        }

        void SetSource(string address)
        {
            if (!MediaSourceAddress.IsHttpMediaAddress(address))
                throw new ArgumentException("Expert.Source");
            source = address;
        }
    }
}
