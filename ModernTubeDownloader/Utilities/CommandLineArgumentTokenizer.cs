using System.Text;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Utilities;

public static class CommandLineArgumentTokenizer
{
    private static readonly HashSet<string> ForbiddenOptions = new(StringComparer.Ordinal)
    {
        "-o", "--output", "-P", "--paths", "-f", "--format", "--progress-template",
        "--dump-json", "--dump-single-json", "--print", "-O", "--print-to-file",
        "--exec", "--exec-before-download", "--config-locations", "--load-info-json",
        "--ffmpeg-location", "--no-simulate", "--simulate",
        "--no-playlist", "--yes-playlist", "--flat-playlist", "--no-flat-playlist",
        "--ignore-errors", "--no-ignore-errors",
        "--cookies", "--no-cookies", "--cookies-from-browser", "--no-cookies-from-browser",
        // Auth owns credentials and diagnostics. Optparse aliases/abbreviations must not bypass it.
        "--alias", "--preset-alias", "-t", "--netrc-cmd", "--netrc", "-n", "--netrc-location",
        "--username", "-u", "--password", "-p", "--twofactor", "-2", "--video-password",
        "--ap-mso", "--ap-username", "--ap-password", "--client-certificate", "--client-certificate-key", "--client-certificate-password",
        // Never weaken transport or file ownership, including through optparse synonyms.
        "--legacy-server-connect", "--no-check-certificates", "--prefer-insecure", "--no-windows-filenames", "--xattrs",
        // The redirected Windows process cannot own the title or load the POSIX pty module.
        "--console-title", "--bidi-workaround",
        "--print-traffic", "--dump-pages", "--write-pages", "--verbose", "-v",
        "--downloader", "--external-downloader", "--downloader-args", "--external-downloader-args",
        "--postprocessor-args", "--ppa", "--plugin-dirs", "--use-postprocessor",
        "--remote-components", "--enable-file-urls", "--mark-watched",
        "--write-subs", "--no-write-subs", "--write-auto-subs", "--no-write-auto-subs", "--all-subs",
        "--sub-langs", "--sub-format", "--convert-subs", "--embed-subs", "--no-embed-subs",
        "--sponsorblock-mark", "--sponsorblock-remove", "--no-sponsorblock",
        "--sponsorblock-api", "--sponsorblock-chapter-title", "--embed-chapters",
        "--js-runtimes", "--no-js-runtimes", "--extractor-args", "--batch-file", "-a",
        // Upstream info-json writers bypass our recursive credential redaction.
        "--write-info-json", "--embed-info-json", "--no-clean-info-json",
        // The local Expert preview owns portable shortcut paths and their publication.
        "--write-webloc-link", "--write-desktop-link",
        "--cache-dir", "--rm-cache-dir",
        // No raw argument may cancel the mandatory protection of a download.
        "--no-force-overwrites", "--force-overwrites",
        // Only the local skip-list operation may supply a native archive path or force a write.
        "--force-write-archive", "--download-archive", "--no-download-archive",
        "--update", "--update-to", "-U"
    };

    private static YtDlpOptionCatalog Catalog => YtDlpOptionCatalog.ReviewedLegacy;
    private static ArgumentException Reject(string reason) => new CustomArgumentException(reason);
    private static YtDlpOptionDefinition Resolve(string option)
    {
        if (Catalog.FindExact(option) is { } exact) return exact;
        var matches = Catalog.Options.Where(group => group.Spellings.Any(
            spelling => spelling.StartsWith(option, StringComparison.Ordinal))).ToArray();
        return matches.Length switch { 1 => matches[0], 0 => throw Reject("unknown-option"), _ => throw Reject("ambiguous-option") };
    }
    private static void Validate(YtDlpOptionDefinition group, string? value)
    {
        // Resolve aliases to their shared optparse option identity, never echo an attached credential.
        if (group.Spellings.Any(ForbiddenOptions.Contains)) throw Reject("managed:" + group.Name);
        if (group.Name is "--retries" or "--file-access-retries" or "--fragment-retries" or "--extractor-retries" &&
            string.Equals(value, "infinite", StringComparison.OrdinalIgnoreCase))
            throw Reject("unbounded-retries");
        if (group.Spellings.Contains("--add-headers", StringComparer.Ordinal) || group.Spellings.Contains("--add-header", StringComparer.Ordinal))
        {
            if (value?.Any(char.IsControl) == true) throw Reject("invalid-header");
            var name = (value ?? "").Split(':', 2)[0].Trim();
            if (name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) || name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("X-PeerTube-Video-Password", StringComparison.OrdinalIgnoreCase)) throw Reject("credential-header");
            if (name.Equals("Ytdl-Request-Proxy", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("X-Forwarded-For", StringComparison.OrdinalIgnoreCase)) throw Reject("routing-header");
        }
    }

    public static IReadOnlyList<string> ParseSafeYtDlpArguments(string? commandLine) => Parse(commandLine, null);

    internal static bool LimitsPlaylistPreview(string? commandLine)
    {
        var partial = false;
        Parse(commandLine, (option, _) => partial |= YtDlpSelectionPolicy.OwnsOption(option) ||
            option is "--playlist-start" or "--playlist-end" or "--playlist-reverse");
        return partial;
    }

    internal static bool AllowsMissingFragments(string? commandLine)
    {
        var allow = false;
        Parse(commandLine, (option, _) =>
        {
            if (option == "--skip-unavailable-fragments") allow = true;
            if (option == "--abort-on-unavailable-fragments") allow = false;
        });
        return allow;
    }

    internal static bool UsesSourceHeaders(string? commandLine)
    {
        var found = false;
        Parse(commandLine, (option, _) => found |= option is "--add-headers" or "--user-agent" or "--referer" or "--xff"
            or "--geo-bypass" or "--no-geo-bypass" or "--geo-bypass-country" or "--geo-bypass-ip-block");
        return found;
    }

    internal static bool UsesMatchFilters(string? commandLine)
    {
        var active = false;
        Parse(commandLine, (option, _) =>
        {
            if (option == "--match-filters") active = true;
            if (option == "--no-match-filters") active = false;
        });
        return active;
    }

    internal static bool UsesMediaOptions(string? commandLine, bool ownsOutput = false, bool ownsPostprocess = false, YtDlpWorkflowIntent? workflow = null)
    {
        var collision = false;
        Parse(commandLine, (option, _) => collision |= YtDlpMediaPolicy.OwnsLegacyOption(option) ||
            ownsOutput && YtDlpMediaPolicy.OwnsOutputOption(option) ||
            (ownsOutput || ownsPostprocess) && YtDlpPostprocessPolicy.OwnsOption(option) ||
            workflow?.Selection is not null && YtDlpSelectionPolicy.OwnsOption(option) ||
            workflow?.Archive is not null && YtDlpArchivePolicy.OwnsOption(option) ||
            workflow?.Transfer is not null && YtDlpTransferPolicy.OwnsOption(option) ||
            workflow?.Network is not null && YtDlpNetworkPolicy.OwnsOption(option) ||
            workflow?.ScopedMedia is not null && YtDlpScopedMediaIntent.OwnsOption(option));
        return collision;
    }

    internal static LegacyArgumentReview ReviewForMigration(string? commandLine)
    {
        var candidates = new Dictionary<string, YtDlpOptionInput>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        var retained = 0;
        try
        {
            Parse(commandLine, (option, value) =>
            {
                if (option is not ("--retries" or "--fragment-retries" or "--concurrent-fragments"))
                {
                    retained++;
                    return;
                }
                if (!seen.Add(option))
                {
                    conflicts.Add(option);
                    candidates.Remove(option);
                    return;
                }
                if (!int.TryParse(value, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var number) ||
                    number < (option == "--concurrent-fragments" ? 1 : 0) || number > 100)
                {
                    retained++;
                    return;
                }
                candidates.Add(option, new(option, [new YtDlpArgument.Integer(number)]));
            });
        }
        catch (ArgumentException error)
        {
            return new([], [], 0, (error as CustomArgumentException)?.Reason ?? "invalid-quoting");
        }
        return new(candidates.Values.ToArray(), conflicts.Order(StringComparer.Ordinal).ToArray(), retained, null);
    }

    private static IReadOnlyList<string> Parse(string? commandLine, Action<string, string?>? observe)
    {
        var tokens = Tokenize(commandLine);
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--") throw Reject("end-of-options"); // Would turn MTD's own flags into extra URL arguments.
            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                var parts = token.Split('=', 2);
                var group = Resolve(parts[0]);
                var value = parts.Length == 2 ? parts[1] : index + 1 < tokens.Count ? tokens[index + 1] : null;
                Validate(group, value);
                if (parts.Length == 2 && group.Arity == 0) throw Reject("unexpected-value");
                var remaining = group.Arity - (parts.Length == 2 ? 1 : 0);
                if (index + remaining >= tokens.Count) throw Reject("missing-value");
                observe?.Invoke(group.Name, group.Arity == 0 ? null : value);
                index += remaining;
            }
            else if (token.StartsWith('-') && token.Length > 1)
            {
                for (var character = 1; character < token.Length; character++)
                {
                    if (Catalog.FindExact("-" + token[character]) is not { } group) throw Reject("unknown-option");
                    var attached = character + 1 < token.Length ? token[(character + 1)..] : null;
                    var value = attached ?? (index + 1 < tokens.Count ? tokens[index + 1] : null);
                    Validate(group, value);
                    if (group.Arity == 0)
                    {
                        observe?.Invoke(group.Name, null);
                        continue;
                    }
                    var remaining = group.Arity - (attached is null ? 0 : 1);
                    if (index + remaining >= tokens.Count) throw Reject("missing-value");
                    observe?.Invoke(group.Name, value);
                    index += remaining;
                    break; // Optparse consumes the rest of a short cluster as this option's value.
                }
            }
            else throw Reject("positional-argument");
        }

        return tokens;
    }

    internal static IReadOnlyList<string> Tokenize(string? commandLine, List<Range>? spans = null)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return [];

        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var tokenStarted = false;
        var start = 0;
        char quote = '\0';

        for (var index = 0; index < commandLine.Length; index++)
        {
            var character = commandLine[index];
            if ((character is '"' or '\'') && (!inQuotes || character == quote))
            {
                if (inQuotes)
                {
                    inQuotes = false;
                    quote = '\0';
                }
                else
                {
                    inQuotes = true;
                    tokenStarted = true;
                    quote = character;
                }
                continue;
            }

            if (character == '\\' && index + 1 < commandLine.Length && commandLine[index + 1] == quote)
            {
                current.Append(quote);
                index++;
                continue;
            }

            if (char.IsWhiteSpace(character) && !inQuotes)
            {
                if (tokenStarted) spans?.Add(start..index);
                AddCurrent(result, current, tokenStarted);
                tokenStarted = false;
                start = index + 1;
                continue;
            }

            current.Append(character);
            tokenStarted = true;
        }

        if (inQuotes)
            throw new ArgumentException("Custom yt-dlp arguments contain an unclosed quote.");

        if (tokenStarted) spans?.Add(start..commandLine.Length);
        AddCurrent(result, current, tokenStarted);
        return result;
    }

    private static void AddCurrent(List<string> result, StringBuilder current, bool started)
    {
        if (current.Length == 0 && !started)
            return;
        result.Add(current.ToString());
        current.Clear();
    }
}

internal sealed record LegacyArgumentReview(IReadOnlyList<YtDlpOptionInput> Candidates,
    IReadOnlyList<string> Conflicts, int RetainedOptions, string? BlockReason);

public sealed class CustomArgumentException(string reason) : ArgumentException("Custom yt-dlp arguments rejected: " + reason)
{
    public string Reason { get; } = reason;
}
