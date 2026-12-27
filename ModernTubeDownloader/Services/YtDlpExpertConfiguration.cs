using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

internal sealed class YtDlpExpertConfiguration
{
    private const int FileLimit = 8192;
    private const int FileCount = 8;
    private const int MaxDepth = 4;
    private static readonly UTF8Encoding utf8 = new(false, true);

    private YtDlpExpertConfiguration(YtDlpExpertPlan command, IReadOnlyList<ConfigurationFile> files)
    {
        Command = command;
        Files = files;
    }

    internal YtDlpExpertPlan Command { get; }
    internal IReadOnlyList<ConfigurationFile> Files { get; }

    internal static async Task<YtDlpExpertConfiguration> PrepareAsync(string file, string command, CancellationToken token,
        string? version = null, YtDlpClientCatalog? clients = null)
    {
        if (command.Length > FileLimit) throw new ArgumentException("Expert.Invalid");
        var entry = OrganizerPathSafety.LocalPath(file);
        var root = OrganizerPathSafety.DirectoryPath(Path.GetDirectoryName(entry)!, mustExist: true, allowRoot: true);
        var files = new List<ConfigurationFile>();
        var scopes = new HashSet<string>(OrganizerPathSafety.Comparer);
        var aliases = new Dictionary<string, (IReadOnlyList<string> Tokens, string File)>(StringComparer.Ordinal);
        var output = new List<string>();
        var origins = new List<string>();
        await ReadConfigAsync(entry, 1).ConfigureAwait(false);
        foreach (var argument in CommandLineArgumentTokenizer.Tokenize(command))
            Append(argument, 0, "CLI");
        return new(YtDlpExpertPolicy.Resolve(output, version, origins, clients: clients), files.AsReadOnly());

        async Task ReadConfigAsync(string path, int depth)
        {
            if (depth > MaxDepth || files.Count >= FileCount || !scopes.Add(path) ||
                !OrganizerPathSafety.IsWithin(path, root) || !Path.GetExtension(path).Equals(".conf", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expert.ConfigScope");
            var bytes = await ReadBytesAsync(path, token).ConfigureAwait(false);
            var origin = Path.GetRelativePath(root, path);
            files.Add(new(path, origin, Sha256(bytes)));
            // MTD permits whole-line comments and simple quoted values. It never gives
            // upstream a config path or tries to emulate its full shell lexer.
            string content;
            try { content = utf8.GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { throw new ArgumentException("Expert.ConfigScope"); }
            var tokens = CommandLineArgumentTokenizer.Tokenize(string.Join('\n', content.Split('\n')
                .Where(line => !line.TrimStart().StartsWith('#'))));
            for (var index = 0; index < tokens.Count; index++)
            {
                var argument = tokens[index];
                if (argument == YtDlpClientCatalog.Option || argument.StartsWith(YtDlpClientCatalog.Option + "=", StringComparison.Ordinal))
                    throw new ArgumentException("Expert.ClientFile");
                if (argument == "--")
                {
                    if (index + 2 != tokens.Count) throw new ArgumentException("Expert.Source");
                    output.Add(argument);
                    output.Add(tokens[index + 1]);
                    origins.AddRange([origin, origin]);
                    break;
                }
                if (argument == "--config-locations" || argument.StartsWith("--config-locations=", StringComparison.Ordinal))
                {
                    var include = argument["--config-locations".Length..].TrimStart('=');
                    if (argument == "--config-locations" && ++index < tokens.Count) include = tokens[index];
                    if (Path.IsPathRooted(include)) throw new ArgumentException("Expert.ConfigScope");
                    foreach (var segment in include.Split(['/', '\\']))
                        OrganizerPathSafety.ValidateName(segment);
                    await ReadConfigAsync(OrganizerPathSafety.LocalPath(Path.Combine(Path.GetDirectoryName(path)!, include)),
                        depth + 1).ConfigureAwait(false);
                }
                else if (argument == "--alias")
                {
                    if (index + 2 >= tokens.Count || aliases.Count >= 12) throw new ArgumentException("Expert.ConfigScope");
                    var name = tokens[++index];
                    var expansion = CommandLineArgumentTokenizer.Tokenize(tokens[++index]);
                    var fixedPreset = expansion is ["-t" or "--preset-alias", var preset] && YtDlpBuiltInPresets.Names.Contains(preset) ||
                        expansion is [var compact] && YtDlpBuiltInPresets.Names.Any(name =>
                            compact == "-t" + name || compact == "--preset-alias=" + name);
                    var fixedFlag = expansion.Count == 1 && (YtDlpExpertPolicy.Supported.Any(option => option.Arity == 0 &&
                        option.Spellings.Contains(expansion[0], StringComparer.Ordinal)) || aliases.ContainsKey(expansion[0]));
                    if (!name.StartsWith("--mtd-", StringComparison.Ordinal) || name.Length is < 7 or > 40 ||
                        !name[6..].All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') ||
                        !(fixedPreset || fixedFlag) || !aliases.TryAdd(name, (expansion, origin)))
                        throw new ArgumentException("Expert.ConfigScope");
                }
                else
                {
                    Append(argument, 0, origin);
                    var parts = argument.Split('=', 2);
                    if (YtDlpOptionCatalog.ReviewedLegacy.FindExact(parts[0]) is not { } option) continue;
                    var values = Math.Max(0, option.Arity - (parts.Length - 1));
                    if (index + values >= tokens.Count || output.Count + values > 48) throw new ArgumentException("Expert.Invalid");
                    for (var value = 0; value < values; value++) { output.Add(tokens[++index]); origins.Add(origin); }
                }
            }
        }

        void Append(string argument, int depth, string origin)
        {
            if (depth > MaxDepth || output.Count >= 48) throw new ArgumentException("Expert.ConfigScope");
            if (aliases.TryGetValue(argument, out var expanded))
            {
                foreach (var token in expanded.Tokens) Append(token, depth + 1, $"{origin} → {expanded.File} {argument}");
            }
            else { output.Add(argument); origins.Add(origin); }
        }
    }

    internal async Task VerifyAsync(CancellationToken token)
    {
        foreach (var file in Files)
        {
            try
            {
                if (Sha256(await ReadBytesAsync(file.Path, token).ConfigureAwait(false)) == file.Sha256) continue;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
            throw new InvalidOperationException("Expert.ConfigChanged");
        }
    }

    private static async Task<byte[]> ReadBytesAsync(string path, CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(path) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new ArgumentException("Expert.ConfigScope");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (stream.Length is 0 or > FileLimit) throw new ArgumentException("Expert.ConfigScope");
        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal sealed record ConfigurationFile(string Path, string Name, string Sha256);
}
