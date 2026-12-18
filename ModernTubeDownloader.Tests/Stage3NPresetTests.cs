using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("-t")]
    [InlineData("--preset-alias")]
    [Trait("Fixture", "Stage3N")]
    public async Task BuiltInPresetBoundary(string spelling)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "próba 1.conf");
        var preset = spelling + " mkv";
        const string analysis = "--simulate -- https://example.invalid/video";
        await File.WriteAllTextAsync(file, preset);
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(preset));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(preset + " " + analysis));
        await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, analysis, default));
    }
}
