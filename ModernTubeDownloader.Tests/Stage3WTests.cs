using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory, Trait("Fixture", "Stage3W")]
    [InlineData("--console-title")]
    [InlineData("--bidi-workaround")]
    public async Task PresentationFlagsStayOutsideExpertArguments(string flag)
    {
        const string url = "https://example.invalid/video?test=PRIVATE";
        const string command = "--print title --simulate -- " + url;
        Assert.DoesNotContain(YtDlpExpertPolicy.Supported, o => o.Name == flag);
        Assert.ThrowsAny<ArgumentException>(() => YtDlpExpertService.Prepare(flag + " " + command));
        Directory.CreateDirectory(root);
        var config = Path.Combine(root, "first.conf");
        foreach (var value in new[] { flag, $"--alias --mtd-display '{flag}'\n--mtd-display" })
        {
            await File.WriteAllTextAsync(config, value);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, command, default));
        }
        foreach (var release in YtDlpReviewedReleases.Windows)
        {
            var plan = YtDlpExpertService.Prepare(command, release.Version);
            Assert.DoesNotContain(flag, plan.Arguments);
            Assert.DoesNotContain("PRIVATE", string.Join(" ", plan.Preview));
        }
        Assert.Equal("managed:" + flag, Assert.Throws<CustomArgumentException>(() =>
            YtDlpInvocationComposer.Compose([], flag, [], url)).Reason);
        Assert.Equal("managed:" + flag, CommandLineArgumentTokenizer.ReviewForMigration(flag).BlockReason);
        Assert.Equal(["--user-agent", flag, "--", url], YtDlpInvocationComposer.Compose([], "--user-agent " + flag, [], url));
    }

    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData("--ap-mso=fixture")]
    [InlineData("--ap-ms=fixture")]
    [InlineData("--client-certificate-password=fixture")]
    [InlineData("-qufixture")]
    [InlineData("-2fixture")]
    [InlineData("-qn")]
    [InlineData("--netrc-location=\"fixture\"")]
    public async Task CredentialOptionsCannotReachLegacyOrExpert(string input)
    {
        const string url = "https://example.invalid/";
        var error = Assert.Throws<CustomArgumentException>(() => YtDlpInvocationComposer.Compose([], input, [], url));
        Assert.StartsWith("managed:", error.Reason);
        Assert.DoesNotContain("fixture", error.ToString());
        Assert.Equal(error.Reason, CommandLineArgumentTokenizer.ReviewForMigration(input).BlockReason);
        Assert.ThrowsAny<ArgumentException>(() => YtDlpExpertService.Prepare(input + " --simulate -- " + url));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "first.conf");
        foreach (var line in new[] { input, $"--alias --mtd-auth '{input}'\n--mtd-auth" })
        {
            await File.WriteAllTextAsync(path, line);
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                YtDlpExpertConfiguration.PrepareAsync(path, "--simulate -- " + url, default));
        }
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3W")]
    public async Task PresentationDiscovery()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app);
            host.Show(form, 980, 820);
            var root = Root(form);
            Assert.Equal("yt-dlp Expert CLI", form.Text);
            foreach (var flag in new[] { "--console-title", "--bidi-workaround" })
            {
                Ui(host, () => Find<TextBox>(root, "ExpertOptionSearch").Text = flag);
                Assert.Contains(flag, Assert.Single(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>()).ToString());
                Ui(host, () => Find<TextBox>(root, "ExpertArguments").Text = flag + " --simulate -- https://example.invalid/");
                Assert.False(Find<Button>(root, "ExpertRun").Enabled);
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }
}
