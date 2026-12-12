using System.Collections.Immutable;
using System.Text;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.Tests;

public sealed class YtDlpContractTests
{
    private static readonly YtDlpOptionCatalog catalog = YtDlpOptionCatalog.ReviewedLegacy;
    private static readonly YtDlpRuntimeIdentity runtime = new("test-version", "fixture", new string('a', 64));
    private static readonly YtDlpOperationContract vod = YtDlpOperationContract.For(YtDlpOperation.Vod);

    [Fact]
    public void LegacyCatalogProvidesExactAliasesWithoutAssigningABinaryVersion()
    {
        Assert.Equal(1, catalog.Identity.SchemaVersion);
        Assert.Equal(64, catalog.Identity.ParserSha256.Length);
        Assert.Same(catalog.FindExact("--format"), catalog.FindExact("-f"));
        Assert.Equal(3, catalog.FindExact("--replace-in-metadata")!.Arity);
        Assert.Null(catalog.FindExact("--form"));
    }

    [Theory]
    [InlineData(2, """{"options":["--valid"],"arity":1}""")]
    [InlineData(1, """{"options":["--valid","--valid"],"arity":1}""")]
    [InlineData(1, """{"options":["--valid"]}""")]
    public void InvalidCatalogRevisionsAndDefinitionsAreRejected(int schema, string option)
    {
        using var malformed = new MemoryStream(Encoding.UTF8.GetBytes($$"""
            {"schemaVersion":{{schema}},"upstreamCommit":"{{new string('a', 40)}}",
              "sourceSha256":"{{new string('b', 64)}}","groups":[{{option}}]}
            """));
        Assert.Throws<InvalidDataException>(() => YtDlpOptionCatalog.Read(malformed));
    }

    [Fact]
    public void ResolvesAliasesPrecedenceRepeatsAndResetWithoutDisplayingValues()
    {
        var result = YtDlpOptionResolver.Resolve(catalog, Profile(), runtime, ExecutionTarget.Local, vod,
            [Text("-r", "1M"), Text("--add-headers", "X-Fixture:old")],
            [Text("--limit-rate", "2M"), new("--add-headers", [], Reset: true), Text("--add-headers", "X-Fixture:sensitive")],
            [Text("--add-headers", "X-Final:another"), Text("--limit-rate", "3M")]);
        var snapshot = Assert.IsType<YtDlpEffectiveOptions>(result.Snapshot);
        Assert.Equal(["--add-headers", "--add-headers", "--limit-rate"], snapshot.Options.Select(option => option.Name));
        Assert.Equal("3M", Assert.IsType<YtDlpArgument.Text>(snapshot.Options[^1].Arguments[0]).Value);
        Assert.Equal(YtDlpConfigurationLevel.Job, snapshot.Options[^1].Level);
        Assert.Equal("--add-headers <Text> --add-headers <Text> --limit-rate <Text>", snapshot.RedactedPreview());
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void WrongTargetOrBinaryCannotReuseAReviewedProfile()
    {
        var pc = ExecutionTarget.PairedHost(Guid.NewGuid());
        Assert.Throws<ArgumentException>(() => ExecutionTarget.PairedHost(Guid.Empty));
        Assert.Equal(YtDlpOptionIssue.TargetMismatch, Assert.Single(YtDlpOptionResolver.Resolve(
            catalog, Profile(), runtime, pc, vod, [], [], []).Issues).Issue);
        Assert.Equal(YtDlpOptionIssue.RuntimeMismatch, Assert.Single(YtDlpOptionResolver.Resolve(
            catalog, Profile(), runtime with { Version = "changed" }, ExecutionTarget.Local, vod, [], [], []).Issues).Issue);
    }

    [Fact]
    public void FourLayersKeepExplicitEmptyAndRestoreOnlyAppDefaults()
    {
        var result = YtDlpOptionResolver.Resolve(catalog, Profile(), runtime, ExecutionTarget.Local, vod,
            [Text("-r", "1M"), Text("--add-headers", "default")],
            [Text("-r", "2M"), Text("--add-headers", "global")],
            [Text("--limit-rate", "3M"), Text("--add-headers", "preset")],
            [new("-r", [], RestoreDefaults: true), new("--add-headers", [], Reset: true), Text("--add-headers", "")]);
        var plan = Assert.IsType<YtDlpEffectiveOptions>(result.Snapshot);
        Assert.Collection(plan.Options,
            item =>
            {
                Assert.Equal("--limit-rate", item.Name);
                Assert.Equal(YtDlpConfigurationLevel.Defaults, item.Level);
                Assert.Equal("1M", Assert.IsType<YtDlpArgument.Text>(item.Arguments[0]).Value);
            },
            item =>
            {
                Assert.Equal(YtDlpConfigurationLevel.Job, item.Level);
                Assert.Empty(Assert.IsType<YtDlpArgument.Text>(item.Arguments[0]).Value);
            });
    }

    [Fact]
    public void SubtitleRulesUsePortableFactsAndRejectContradictionsOrMissingTools()
    {
        var reviewed = YtDlpSubtitlePolicy.Catalog;
        Assert.Same(reviewed.FindExact("--write-subs"), reviewed.FindExact("--write-srt"));
        Assert.Same(reviewed.FindExact("--write-auto-subs"), reviewed.FindExact("--write-automatic-subs"));
        Assert.Equal(9, reviewed.Options.Length);
        var subtitles = YtDlpSubtitlePolicy.Capture(new()
        {
            Enabled = true, Source = SubtitleSource.Automatic, Languages = ["en"], Format = SubtitleFormat.Vtt
        }, YtDlpConfigurationLevel.Preset, Guid.Empty, false);
        var result = YtDlpSubtitlePolicy.Resolve(subtitles, runtime, subtitles.RequiredTools, "vtt");
        var plan = Assert.IsType<YtDlpEffectiveOptions>(result.Snapshot);
        Assert.Contains(plan.Options, option => option.Name == "--no-write-subs");
        Assert.Contains(plan.Options, option => option.Name == "--write-auto-subs" && option.Level == YtDlpConfigurationLevel.Preset);
        Assert.DoesNotContain(plan.Options, option => option.Name is "--write-subs" or "--no-write-auto-subs");
        Assert.Contains(YtDlpSubtitlePolicy.Resolve(subtitles, runtime, YtDlpToolRequirement.YtDlp, "vtt").Issues,
            issue => issue.Issue == YtDlpOptionIssue.ToolUnavailable);

        var group = Profile().Options["--limit-rate"] with { ChoiceGroup = "fixture" };
        var profile = Profile();
        profile = profile with { Options = profile.Options.SetItem("--limit-rate", group)
            .SetItem("--add-headers", group with { RequiresAny = ["--limit-rate"] }) };
        var conflict = YtDlpOptionResolver.Resolve(catalog, profile, runtime, ExecutionTarget.Local, vod, [], [], [],
            [Text("-r", "1M"), Text("--add-headers", "header")]);
        Assert.Contains(conflict.Issues, issue => issue.Issue == YtDlpOptionIssue.Conflict);
        var dependency = YtDlpOptionResolver.Resolve(catalog, profile, runtime, ExecutionTarget.Local, vod, [], [], [],
            [Text("--add-headers", "header")]);
        Assert.Equal(YtDlpOptionIssue.MissingDependency, Assert.Single(dependency.Issues).Issue);
    }

    [Fact]
    public void ReportsUnsupportedContextsConflictsArityAndMissingToolsBeforePreview()
    {
        var profile = Profile();
        var resolution = YtDlpOptionResolver.Resolve(catalog, profile, runtime, ExecutionTarget.Local,
            YtDlpOperationContract.For(YtDlpOperation.Subtitles), [], [],
            [Text("-r", "2M"), Text("--unknown=private", "private")]);
        Assert.Equal([YtDlpOptionIssue.UnavailableInContext, YtDlpOptionIssue.UnknownOption],
            resolution.Issues.Select(issue => issue.Issue));
        Assert.Null(resolution.Issues[1].OptionName);
        Assert.Null(resolution.Snapshot);

        var limit = profile.Options["--limit-rate"];
        profile = profile with { Options = profile.Options.SetItem("--limit-rate", limit with
        {
            Conflicts = ["--add-headers"], RequiredTools = YtDlpToolRequirement.Ffmpeg
        }) };
        var conflict = YtDlpOptionResolver.Resolve(catalog, profile, runtime, ExecutionTarget.Local, vod, [], [],
            [Text("-r", "2M"), Text("--add-headers", "X-Fixture:sample"), new("--limit-rate", [new YtDlpArgument.Integer(1)])]);
        Assert.Equal([YtDlpOptionIssue.InvalidArguments, YtDlpOptionIssue.Conflict, YtDlpOptionIssue.ToolUnavailable],
            conflict.Issues.Select(issue => issue.Issue));
        Assert.Null(conflict.Snapshot);
        var live = YtDlpOperationContract.For(YtDlpOperation.LiveCapture);
        Assert.Equal(YtDlpResultKind.LivePart, live.Result);
        Assert.True(live.RequiredTools.HasFlag(YtDlpToolRequirement.Ffmpeg));
    }

    private static YtDlpCapabilityProfile Profile()
    {
        var vodOptions = new YtDlpOptionPolicy([YtDlpArgumentKind.Text], ImmutableHashSet.Create(YtDlpOperation.Vod));
        return new(ExecutionTarget.Local, catalog.Identity, runtime, vod.RequiredTools,
            ImmutableDictionary<string, YtDlpOptionPolicy>.Empty
                .Add("--limit-rate", vodOptions)
                .Add("--add-headers", vodOptions with { Repeatable = true }));
    }

    private static YtDlpOptionInput Text(string spelling, string value) =>
        new(spelling, [new YtDlpArgument.Text(value)]);
}
