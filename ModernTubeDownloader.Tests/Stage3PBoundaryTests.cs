using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("--force-write-archive")]
    [InlineData("--force-write-download-archive")]
    [InlineData("--force-download-archive")]
    [InlineData("--download-archive external.txt")]
    [InlineData("--no-download-archive")]
    [Trait("Fixture", "Stage3P")]
    [InlineData("--force-write-down")]
    [InlineData("--download-archive=external.txt")]
    public async Task ArchiveOverridesCannotEscapeThroughRawOptionsOrConfig(string option)
    {
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(option));
        const string command = "--simulate -- https://www.youtube.com/watch?v=mtd3o000001";
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(option + " " + command));
        Directory.CreateDirectory(root);
        var config = Path.Combine(root, "first.conf");
        foreach (var value in new[] { option, $"--alias --mtd-force '{option}'\n--mtd-force" })
        {
            await File.WriteAllTextAsync(config, value);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, command, default));
        }
        var plan = YtDlpExpertService.Prepare(command);
        Assert.False(plan.WritesReport);
        Assert.DoesNotContain(plan.Arguments, arg => arg.Contains("archive", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Fixture", "Stage3P")]
    public async Task ImportedArchiveIdsKeepCaseAndPublicationWinsOnReimport()
    {
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var service = new DownloadArchiveService(paths);
        var input = Path.Combine(root, "source.txt");
        await File.WriteAllTextAsync(input, "youtube mtd3o000001\r\nyoutube Mtd3o000001\nyoutube mtd3o000001\n");
        Assert.Equal((2, 1), await service.ImportAsync("fixture", input, default));
        Assert.All(await service.SearchAsync("fixture", "", 20, default), x => Assert.Equal(DownloadArchiveOrigin.Imported, x.Origin));
        await service.RecordAsync(new("fixture", new("youtube", "mtd3o000001"), Guid.NewGuid()), default);
        Assert.Equal((0, 3), await service.ImportAsync("fixture", input, default));
        var rows = await new DownloadArchiveService(paths).SearchAsync("fixture", "", 20, default);
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, x => x.Origin == DownloadArchiveOrigin.VerifiedPublication);
        Assert.Single(rows, x => x.Origin == DownloadArchiveOrigin.Imported);
    }
}

public sealed partial class ExperiencePresentationTests
{
    [PresetNativeTheory]
    [InlineData("combined.html")]
    [Trait("Fixture", "Stage3P")]
    public async Task OrdinaryExpertSimulationLeavesNoReportOrArchive(string page)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var paths = await PresetProfileAsync("ordinary", limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        await app.Tools.Initialization.WaitAsync(limit.Token);
        var result = await new YtDlpExpertService(paths, app.Tools).RunAsync($"--simulate -- {Origin}/{page}",
            app.Tools.YtDlp.InstalledVersion!, null, limit.Token);
        Assert.True(result.Process.IsSuccess, result.Process.StandardErrorText);
        Assert.Empty(result.Files);
        Assert.Null(result.Report);
    }
}
