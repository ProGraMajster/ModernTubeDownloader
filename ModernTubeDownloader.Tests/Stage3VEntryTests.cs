using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using ModernTubeDownloader.Views;
using ModernTubeDownloader.Settings;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory, Trait("Fixture", "Stage3V")]
    [InlineData("--dump-pages")]
    [InlineData("--write-pages")]
    [InlineData("--print-traffic")]
    public async Task PrivatePagesCannotEnterOrdinaryArguments(string flag)
    {
        const string url = "https://example.invalid/video?test=PRIVATE";
        const string command = "--simulate -- " + url;
        Assert.DoesNotContain(YtDlpExpertPolicy.Supported, o => o.Name == flag);
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(flag));
        Assert.ThrowsAny<ArgumentException>(() => YtDlpInvocationComposer.Compose([], flag, [], url));
        Assert.ThrowsAny<ArgumentException>(() => YtDlpExpertService.Prepare(flag + " " + command));
        Directory.CreateDirectory(root);
        var config = Path.Combine(root, "first.conf");
        foreach (var value in new[] { flag, $"--alias --mtd-page '{flag}'\n--mtd-page" })
        {
            await File.WriteAllTextAsync(config, value);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, command, default));
        }
        var normal = YtDlpExpertService.Prepare("--print id " + command);
        Assert.DoesNotContain(flag, normal.Arguments);
        Assert.DoesNotContain("PRIVATE", string.Join(" ", normal.Preview));
        var process = new ProcessRunResult(1, ["first", "second"], ["error"], TimeSpan.Zero);
        Assert.Equal("first" + Environment.NewLine + "second", process.StandardOutputText);
        Assert.Equal("error", process.StandardErrorText);
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3V")]
    public async Task PageSearchIsSeparateFromEditor()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app);
            host.Show(form, 980, 820);
            var root = Root(form);
            Ui(host, () => Find<TextBox>(root, "ExpertOptionSearch").Text = app.Localization["Pages.Title"]);
            Assert.Equal(2, Find<ComboBox>(root, "ExpertCatalog").Items.Count);
            foreach (var flag in new[] { "--dump-pages", "--write-pages", "--print-traffic" })
            {
                Ui(host, () => Find<TextBox>(root, "ExpertOptionSearch").Text = flag);
                var hits = Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>();
                if (flag == "--print-traffic") Assert.Empty(hits);
                else Assert.Contains(flag, Assert.Single(hits).ToString());
                Ui(host, () => Find<TextBox>(root, "ExpertArguments").Text = flag + " --simulate -- https://example.invalid/");
                Assert.False(Find<Button>(root, "ExpertRun").Enabled);
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }
}
