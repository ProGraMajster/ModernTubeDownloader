using System.Collections.Immutable;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpSubtitleIntent(bool Enabled, SubtitleSource Source, ImmutableArray<string> Languages,
    SubtitleFormat Format, bool Embed, bool KeepFiles)
{
    public static YtDlpSubtitleIntent Freeze(SubtitleOptions options)
    {
        if (!options.Enabled) return new(false, SubtitleSource.Manual, [], SubtitleFormat.Auto, false, true);
        if (options.Languages is null) throw new ArgumentException("Subtitle languages are required.", nameof(options));
        options.Validate();
        return new(true, options.Source, [.. options.Languages], options.Format, options.Embed, options.KeepFiles);
    }

    public SubtitleOptions ToOptions() => new()
    {
        Enabled = Enabled, Source = Source, Languages = [.. Languages], Format = Format, Embed = Embed, KeepFiles = KeepFiles
    };
}

public sealed record YtDlpJobSnapshot(int SchemaVersion, string PolicyId, YtDlpCatalogIdentity Catalog,
    Guid? PairedHostId, YtDlpOperation Context, YtDlpConfigurationLevel SubtitleProvenance, YtDlpSubtitleIntent Subtitles,
    YtDlpToolRequirement RequiredTools, ImmutableArray<YtDlpResultKind> ExpectedArtifacts, Guid LegacyRevision,
    bool UsesLegacyOptions)
{
    public YtDlpMediaIntent? Media { get; init; }
    public YtDlpConfigurationLevel? MediaProvenance { get; init; }
    public string? MediaPolicyId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CommentVideoId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SponsorRevision { get; init; }
}

public static class YtDlpSubtitlePolicy
{
    public const string Id = "mtd-windows-subtitles-v1";
    public const string Version = "2026.12.06";
    public const string WindowsX64Sha256 = "ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5";
    public static YtDlpOptionCatalog Catalog { get; } = LoadCatalog();

    private static readonly ImmutableHashSet<YtDlpOperation> contexts = [YtDlpOperation.Subtitles];
    private static readonly ImmutableHashSet<string> sources = ["--write-subs", "--write-auto-subs"];
    private static readonly ImmutableDictionary<string, YtDlpOptionPolicy> options =
        new Dictionary<string, YtDlpOptionPolicy>(StringComparer.Ordinal)
        {
            ["--write-subs"] = new([], contexts, ChoiceGroup: "manual"),
            ["--no-write-subs"] = new([], contexts, ChoiceGroup: "manual"),
            ["--write-auto-subs"] = new([], contexts, ChoiceGroup: "automatic"),
            ["--no-write-auto-subs"] = new([], contexts, ChoiceGroup: "automatic"),
            ["--sub-langs"] = new([YtDlpArgumentKind.Text], contexts, RequiresAny: sources),
            ["--sub-format"] = new([YtDlpArgumentKind.Text], contexts, RequiresAny: sources),
            ["--convert-subs"] = new([YtDlpArgumentKind.Text], contexts,
                RequiredTools: YtDlpToolRequirement.Ffmpeg, RequiresAny: ["--sub-format"]),
            ["--embed-subs"] = new([], contexts, ChoiceGroup: "embed",
                RequiredTools: YtDlpToolRequirement.Ffmpeg, RequiresAny: sources),
            ["--no-embed-subs"] = new([], contexts, ChoiceGroup: "embed")
        }.ToImmutableDictionary(StringComparer.Ordinal);

    public static YtDlpJobSnapshot Capture(SubtitleOptions subtitles, YtDlpConfigurationLevel level,
        Guid legacyRevision, bool usesLegacyOptions)
    {
        var intent = YtDlpSubtitleIntent.Freeze(subtitles);
        var tools = YtDlpToolRequirement.YtDlp | YtDlpToolRequirement.JavaScript;
        if (intent.Enabled && (intent.Embed || intent.Format != SubtitleFormat.Auto))
            tools |= YtDlpToolRequirement.Ffmpeg;
        ImmutableArray<YtDlpResultKind> artifacts = [YtDlpResultKind.MediaFile];
        if (intent.Enabled)
        {
            if (!intent.Embed || intent.KeepFiles) artifacts = artifacts.Add(YtDlpResultKind.SubtitleFiles);
            if (intent.Embed) artifacts = artifacts.Add(YtDlpResultKind.EmbeddedSubtitleStream);
        }
        return new(1, Id, Catalog.Identity, null, YtDlpOperation.Subtitles, level, intent, tools, artifacts,
            legacyRevision, usesLegacyOptions);
    }

    public static string? SelectFormat(YtDlpSubtitleIntent intent, string container) => intent.Format switch
    {
        SubtitleFormat.Srt => "srt",
        SubtitleFormat.Vtt => "vtt",
        SubtitleFormat.Ass => "ass",
        _ when intent.Embed && container == "webm" => "vtt",
        _ when intent.Embed => "srt",
        _ => null
    };

    public static YtDlpOptionResolution Resolve(YtDlpJobSnapshot snapshot, YtDlpRuntimeIdentity runtime,
        YtDlpToolRequirement available, string? format)
    {
        if (snapshot.PairedHostId is not null)
            return new(null, [new(YtDlpOptionIssue.TargetMismatch)]);
        if (snapshot.Context != YtDlpOperation.Subtitles)
            return new(null, [new(YtDlpOptionIssue.UnavailableInContext)]);
        if (snapshot.PolicyId != Id || snapshot.Catalog != Catalog.Identity)
            return new(null, [new(YtDlpOptionIssue.RuntimeMismatch)]);
        var profile = new YtDlpCapabilityProfile(ExecutionTarget.Local, Catalog.Identity, runtime, available, options);
        var intent = snapshot.Subtitles;
        ImmutableArray<YtDlpOptionInput> defaults =
            [Switch("--no-write-subs"), Switch("--no-write-auto-subs"), Switch("--no-embed-subs")];
        var selected = ImmutableArray.CreateBuilder<YtDlpOptionInput>();
        if (intent.Enabled)
        {
            if (intent.Source is SubtitleSource.Manual or SubtitleSource.Both) selected.Add(Switch("--write-subs"));
            if (intent.Source is SubtitleSource.Automatic or SubtitleSource.Both) selected.Add(Switch("--write-auto-subs"));
            selected.Add(Text("--sub-langs", string.Join(',', intent.Languages)));
            if (format is not null)
            {
                selected.Add(Text("--sub-format", $"{format}/best"));
                selected.Add(Text("--convert-subs", format));
            }
            if (intent.Embed) selected.Add(Switch("--embed-subs"));
        }

        var inputs = selected.ToImmutable();
        var level = snapshot.SubtitleProvenance;
        return YtDlpOptionResolver.Resolve(Catalog, profile, runtime, ExecutionTarget.Local,
            YtDlpOperationContract.For(YtDlpOperation.Subtitles),
            level == YtDlpConfigurationLevel.Defaults ? [.. defaults.Where(input => !ReplacedDefault(input.Spelling, inputs)), .. inputs]
                : defaults,
            level == YtDlpConfigurationLevel.Global ? inputs : [],
            level == YtDlpConfigurationLevel.Preset ? inputs : [],
            level == YtDlpConfigurationLevel.Job ? inputs : []);
    }

    private static bool ReplacedDefault(string option, ImmutableArray<YtDlpOptionInput> inputs) =>
        option.StartsWith("--no-", StringComparison.Ordinal) &&
        inputs.Any(input => input.Spelling == "--" + option[5..]);

    private static YtDlpOptionInput Switch(string name) => new(name, []);
    private static YtDlpOptionInput Text(string name, string value) => new(name, [new YtDlpArgument.Text(value)]);

    private static YtDlpOptionCatalog LoadCatalog()
    {
        using var stream = typeof(YtDlpSubtitlePolicy).Assembly
            .GetManifestResourceStream("ModernTubeDownloader.Core.YtDlp.ReviewedSubtitleOptions.json")
            ?? throw new InvalidOperationException("Missing reviewed subtitle parser facts.");
        return YtDlpOptionCatalog.Read(stream);
    }
}
