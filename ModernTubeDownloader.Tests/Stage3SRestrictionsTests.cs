using System.Collections.Concurrent;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [SkipReplayTheory]
    [InlineData("--no-exec")]
    [InlineData("--no-mark-watched")]
    [Trait("Fixture", "Stage3S")]
    public async Task BeforeRestrictions(string flag)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "baseline");
        var paths = await MakeProfileAsync(home, token);
        var file = Path.Combine(home, "test.conf");
        Assert.Equal(0, YtDlpOptionCatalog.ReviewedLegacy.FindExact(flag)!.Arity);
        Assert.Equal([flag], CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(flag));
        var command = "--simulate --print id -- " + Url;
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(flag + " " + command));
        foreach (var contents in new[] { flag, $"--alias --mtd-test {flag}\n--mtd-test" })
        {
            await File.WriteAllTextAsync(file, contents, token);
            await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, command, token));
        }
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app);
            host.Show(form, 940, 780);
            var controls = Root(form);
            var runtime = Find<ComboBox>(controls, "ExpertRuntime");
            Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList()
                .IndexOf(app.Tools.YtDlp.InstalledVersion!));
            Ui(host, () => Find<TextBox>(controls, "ExpertOptionSearch").Text = flag);
            Assert.Empty(Find<ComboBox>(controls, "ExpertCatalog").Items.Cast<object>());
            var editor = Find<TextBox>(controls, "ExpertArguments");
            var run = Find<Button>(controls, "ExpertRun");
            Ui(host, () => editor.Text = flag + " " + command);
            Assert.False(run.Enabled);
            Ui(host, () => editor.Text = "--verbose --simulate --print id -- " + server.Urls.Single() + "/p021.mp4");
            Assert.DoesNotContain(flag, Find<TextBox>(controls, "ExpertPreview").Text);
            Assert.True(run.Enabled);
            Click(host, controls, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            var trace = Find<TextBox>(controls, "ExpertStderr").Text;
            var argv = Assert.Single(trace.Split('\n'), line => line.Contains("Command-line config"));
            Assert.DoesNotContain(flag, argv);
            Assert.Equal("p021", Find<TextBox>(controls, "ExpertStdout").Text.Trim());
            File.WriteAllText(Path.Combine(home, "baseline.txt"), argv);
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }
}
