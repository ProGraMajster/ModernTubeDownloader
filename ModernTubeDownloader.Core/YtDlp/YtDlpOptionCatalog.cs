using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpCatalogIdentity(int SchemaVersion, string UpstreamCommit, string ParserSha256);

public sealed record YtDlpOptionDefinition(ImmutableArray<string> Spellings, int Arity)
{
    public string Name => Spellings.FirstOrDefault(value => value.StartsWith("--", StringComparison.Ordinal)) ?? Spellings[0];
}

public sealed class YtDlpOptionCatalog
{
    private readonly FrozenDictionary<string, YtDlpOptionDefinition> spellings;
    private static readonly Lazy<YtDlpOptionCatalog> legacy = new(() =>
    {
        using var stream = typeof(YtDlpOptionCatalog).Assembly
            .GetManifestResourceStream("ModernTubeDownloader.Core.YtDlpOptions.json")
            ?? throw new InvalidOperationException("Missing reviewed yt-dlp option catalog.");
        return Read(stream);
    });

    private YtDlpOptionCatalog(YtDlpCatalogIdentity identity, ImmutableArray<YtDlpOptionDefinition> options,
        Dictionary<string, YtDlpOptionDefinition> spellings)
    {
        Identity = identity;
        Options = options;
        this.spellings = spellings.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public static YtDlpOptionCatalog ReviewedLegacy => legacy.Value;
    public YtDlpCatalogIdentity Identity { get; }
    public ImmutableArray<YtDlpOptionDefinition> Options { get; }
    public YtDlpOptionDefinition? FindExact(string? spelling) =>
        spelling is null ? null : spellings.GetValueOrDefault(spelling);

    public static YtDlpOptionCatalog Read(Stream json)
    {
        var source = JsonSerializer.Deserialize<CatalogDocument>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Empty yt-dlp catalog.");
        if (source.SchemaVersion is not (null or 1) || !IsHex(source.UpstreamCommit, 40) ||
            !IsHex(source.SourceSha256, 64) || source.Groups is not { Length: > 0 })
            throw new InvalidDataException("Invalid yt-dlp catalog identity.");

        var aliases = new Dictionary<string, YtDlpOptionDefinition>(StringComparer.Ordinal);
        var groups = ImmutableArray.CreateBuilder<YtDlpOptionDefinition>(source.Groups.Length);
        foreach (var group in source.Groups)
        {
            if (group?.Options is not { Length: > 0 } options || group.Arity is not (>= 0 and <= 16))
                throw new InvalidDataException("Invalid yt-dlp option definition.");
            var definition = new YtDlpOptionDefinition([.. options], group.Arity.Value);
            foreach (var spelling in options)
            {
                if (!IsSpelling(spelling) || !aliases.TryAdd(spelling, definition))
                    throw new InvalidDataException("Invalid or duplicate yt-dlp option spelling.");
            }
            groups.Add(definition);
        }

        return new(new(source.SchemaVersion ?? 1, source.UpstreamCommit!, source.SourceSha256!),
            groups.MoveToImmutable(), aliases);
    }

    private static bool IsHex(string? value, int length) =>
        value?.Length == length && value.All(char.IsAsciiHexDigit);

    private static bool IsSpelling(string? value) =>
        value is { Length: 2 } && value[0] == '-' && char.IsAsciiLetterOrDigit(value[1]) ||
        value is { Length: > 2 } && value.StartsWith("--", StringComparison.Ordinal) &&
        char.IsAsciiLetterOrDigit(value[2]) && value.Skip(3).All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private sealed record CatalogDocument(int? SchemaVersion, string? UpstreamCommit, string? SourceSha256,
        GroupDocument?[]? Groups);
    private sealed record GroupDocument(string[]? Options, int? Arity);
}
