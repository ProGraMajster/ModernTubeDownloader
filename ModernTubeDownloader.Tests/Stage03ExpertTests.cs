using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("--no-plugin-dirs")]
    [InlineData("--no-js-runtimes")]
    [InlineData("--no-remote-components")]
    public async Task Stage03ExpertExplicitRestrictionIsIdempotentInConfigAndCli(string flag)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "safe.conf");
        await File.WriteAllTextAsync(file, $"--alias --mtd-limit '{flag}'\n--mtd-limit");
        foreach (var release in YtDlpReviewedReleases.Windows)
        {
            var command = $"{flag} --print id -- https://example.invalid/video?test=PRIVATE";
            var direct = YtDlpExpertService.Prepare(command, release.Version);
            var configured = await YtDlpExpertConfiguration.PrepareAsync(file, command, default, release.Version);
            Assert.Equal(direct.Arguments, configured.Command.Arguments);
            Assert.Single(configured.Command.Arguments, value => value == flag);
            Assert.Single(configured.Command.Preview, value => value == flag);
            Assert.DoesNotContain("PRIVATE", string.Join(" ", configured.Command.Preview));
            Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(flag + "=1 " + command, release.Version));
        }
    }

    [Theory]
    [InlineData("mp4")]
    [InlineData("mkv")]
    [InlineData("mp3")]
    [InlineData("aac")]
    [InlineData("sleep")]
    public async Task Stage03ExpertCompactPresetAndFixedAliasProjectSameAnalysis(string name)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "preset.conf");
        await File.WriteAllTextAsync(file, $"--alias --mtd-analysis '--preset-alias={name}'");
        const string suffix = " --no-cache-dir -- https://example.invalid/video";
        foreach (var release in YtDlpReviewedReleases.Windows)
        {
            var expanded = YtDlpExpertService.Prepare("-t " + name + suffix, release.Version);
            var compact = YtDlpExpertService.Prepare("-t" + name + suffix, release.Version);
            var config = await YtDlpExpertConfiguration.PrepareAsync(file, "--mtd-analysis" + suffix, default, release.Version);
            Assert.Equal(expanded.Arguments, compact.Arguments);
            Assert.Equal(expanded.Arguments, config.Command.Arguments);
            Assert.False(config.Command.UsesPrivateCache(true));
            Assert.Contains("--mtd-analysis", config.Command.Presets!.Changes[0].Origin);
            Assert.DoesNotContain(config.Command.Arguments, arg => arg.Contains("alias") || arg.StartsWith("-t", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Stage03ExpertCancelledReportLeavesNothingAndExportPreservesLogicalCharacters()
    {
        Directory.CreateDirectory(root);
        var expert = new YtDlpExpertService(AppPaths.Create(Path.Combine(root, "profile")), null!);
        var target = Path.Combine(root, "result.txt");
        const string line = "Zażółć 12 | \u2067שלום 34\u2069 | مَرْحَبًا\r\n\u202Eabc\u202C";
        var result = new ExpertUtilityResult("2026.12.12", new(0, [line], [line], TimeSpan.Zero), [], line);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => expert.ExportAsync(target, result, new(true)));
        Assert.False(File.Exists(target));
        await expert.ExportAsync(target, result, default);
        var raw = await File.ReadAllTextAsync(target);
        Assert.Equal(4, raw.Split(line).Length);
        await Assert.ThrowsAnyAsync<IOException>(() => expert.ExportAsync(target, result, default));
        Assert.Equal(raw, await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task Stage03ExpertPartialExtractorPreviewCannotCreateLinks()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "video.info.json");
        await File.WriteAllTextAsync(path, """
            {"_type":"video","id":"123456789ab","extractor":"youtube","title":"Test",
             "webpage_url":"https://www.youtube.com/watch?v=123456789ab","availability":"public",
             "formats":[{"url":"PRIVATE"}],"cookies":"PRIVATE","comments":[{"text":"PRIVATE"}]}
            """);
        var data = await YtDlpExpertService.OpenVideoMetadataAsync(path, default);
        Assert.Equal("Test", data.Fields.Title);
        Assert.NotNull(data.SourceIssue);
        Assert.Null(data.Fields.WebpageUrl);
        Assert.Null(data.Fields.Comments);
        Assert.DoesNotContain("PRIVATE", data.Fields.ToString());
    }

    [Fact]
    public async Task Stage03ExpertWindowsShortcutIsCanonicalAndNeverOverwrites()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "video.json");
        await File.WriteAllTextAsync(path, Stage3LMetadataTests.PublicSidecar("PRIVATE"));
        var data = await YtDlpExpertService.OpenVideoMetadataAsync(path, default);
        var expert = new YtDlpExpertService(AppPaths.Create(Path.Combine(root, "profile")), null!);
        var formats = new HashSet<ExpertShortcutFormat> { Enum.Parse<ExpertShortcutFormat>("Url") };
        var plan = await expert.ReviewShortcutsAsync(data, root, formats, default);
        var shortcut = Assert.Single(plan.Targets).Path;
        Assert.EndsWith(".url", shortcut);
        Assert.Equal("Expert.Cancelled", Assert.Single(await expert.ExportShortcutsAsync(plan, formats, new(true))).ErrorKey);
        Assert.False(File.Exists(shortcut));
        Assert.Null(Assert.Single(await expert.ExportShortcutsAsync(plan, formats, default)).ErrorKey);
        Assert.Equal($"[InternetShortcut]\r\nURL={Stage3LMetadataTests.Url}\r\n", await File.ReadAllTextAsync(shortcut));
        await File.WriteAllTextAsync(shortcut, "foreign");
        Assert.Equal("OutputOptions.OutputCollision", Assert.Single(await expert.ExportShortcutsAsync(plan, formats, default)).ErrorKey);
        Assert.Equal("foreign", await File.ReadAllTextAsync(shortcut));
    }
}
