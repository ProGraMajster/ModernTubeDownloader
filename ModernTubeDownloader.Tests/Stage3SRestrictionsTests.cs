using System.Collections.Concurrent;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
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
    public async Task ExplicitRestrictionReachesNativeArgumentsOnlyWhenRequested(string flag)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "baseline");
        var paths = await MakeProfileAsync(home, token);
        var file = Path.Combine(home, "test.conf");
        Assert.Equal(0, YtDlpOptionCatalog.ReviewedLegacy.FindExact(flag)!.Arity);
        Assert.Equal([flag], CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(flag));
        var command = "--simulate --print id -- " + Url;
        var direct = YtDlpExpertService.Prepare(flag + " " + command);
        Assert.Equal("CLI", Assert.Single(direct.Restrictions).Origin);
        Assert.DoesNotContain(flag, YtDlpExpertService.Prepare(command).Arguments);
        foreach (var contents in new[] { flag, $"--alias --mtd-test {flag}\n--mtd-test" })
        {
            await File.WriteAllTextAsync(file, contents, token);
            var config = await YtDlpExpertConfiguration.PrepareAsync(file, command, token);
            Assert.Equal(direct.Arguments, config.Command.Arguments);
            Assert.Contains("test.conf", Assert.Single(config.Command.Restrictions).Origin);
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
            Assert.Single(Find<ComboBox>(controls, "ExpertCatalog").Items.Cast<object>());
            var editor = Find<TextBox>(controls, "ExpertArguments");
            var run = Find<Button>(controls, "ExpertRun");
            Ui(host, () => editor.Text = flag + " " + command);
            Assert.True(run.Enabled);
            Ui(host, () => editor.Text = flag + " --verbose --simulate --print id -- " + server.Urls.Single() + "/p021.mp4");
            Assert.Contains(flag, Find<TextBox>(controls, "ExpertPreview").Text);
            Assert.True(run.Enabled);
            Click(host, controls, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            var trace = Find<TextBox>(controls, "ExpertStderr").Text;
            var argv = Assert.Single(trace.Split('\n'), line => line.Contains("Command-line config"));
            Assert.Contains($"'{flag}'", argv);
            Assert.DoesNotContain(flag == "--no-exec" ? "--no-mark-watched" : "--no-exec", argv);
            Assert.Equal("p021", Find<TextBox>(controls, "ExpertStdout").Text.Trim());
            File.WriteAllText(Path.Combine(home, "explicit.txt"), argv);
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }

    [Fact, Trait("Fixture", "Stage3SPolicy")]
    public void RestrictionTranslationsAndSymbolsAreComplete()
    {
        var catalog = new LocalizationService("en");
        Assert.Equal(16, catalog.AvailableLanguages.Count());
        foreach (var language in catalog.AvailableLanguages)
        {
            var strings = catalog.GetResources(language);
            foreach (var name in new[] { "NoExec", "NoMarkWatched" })
            foreach (var suffix in new[] { "Hint", "Effect" })
            {
                var value = strings["Expert." + name + suffix];
                Assert.False(string.IsNullOrWhiteSpace(value));
                Assert.Equal(value, string.Format(catalog.Culture, value, Array.Empty<object>()));
                Assert.Equal(suffix == "Effect" ? 2 : 1, value.Split('\n').Length);
                if (name == "NoExec") Assert.Contains("--exec", value);
                if (name == "NoMarkWatched" && suffix == "Effect") Assert.Contains("MTD", value);
            }
        }
    }

    [Theory, Trait("Fixture", "Stage3SPolicy")]
    [InlineData("en", false, 100)]
    [InlineData("en", false, 150)]
    [InlineData("en", true, 100)]
    [InlineData("en", true, 150)]
    [InlineData("pl", false, 100)]
    [InlineData("pl", false, 150)]
    [InlineData("pl", true, 100)]
    [InlineData("pl", true, 150)]
    [InlineData("de-DE", false, 100)]
    [InlineData("de-DE", false, 150)]
    [InlineData("de-DE", true, 100)]
    [InlineData("de-DE", true, 150)]
    [InlineData("ja-JP", false, 100)]
    [InlineData("ja-JP", false, 150)]
    [InlineData("ja-JP", true, 100)]
    [InlineData("ja-JP", true, 150)]
    public async Task LocalizedRestrictionSearchAndReview(string code, bool modern, int scale)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(code);
        var raw = app.Localization.GetResources(code);
        var previous = AppTypography.TextScale;
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            AppTypography.SetScale(scale);
            using var form = new YtDlpExpertForm(app);
            host.ShowDialog(form, shell, new TestViewport(980, 810));
            var body = Root(form);
            var search = Find<TextBox>(body, "ExpertOptionSearch");
            var list = Find<ComboBox>(body, "ExpertCatalog");
            var preview = Find<TextBox>(body, "ExpertPreview");
            var editor = Find<TextBox>(body, "ExpertArguments");
            var run = Find<Button>(body, "ExpertRun");
            Assert.Equal(scale, AppTypography.TextScale);
            Assert.Equal(code, app.Localization.Language);
            Assert.True(search.Right <= list.Left && list.Right <= Find<Button>(body, "ExpertInsert").Left);
            Assert.True(editor.Bottom <= preview.Top && preview.Bottom <= run.Top && run.Bottom < body.Height);
            Assert.Equal(ScrollBars.Both, preview.ScrollBars);
            foreach (var (flag, name) in new[] { ("--no-mark-watched", "NoMarkWatched"), ("--no-exec", "NoExec") })
            {
                var hint = raw["Expert." + name + "Hint"];
                foreach (var query in new[] { flag, hint })
                {
                    Ui(host, () => search.Text = query);
                    Assert.Equal(flag + " · " + hint, Assert.Single(list.Items.Cast<object>()).ToString());
                    Assert.Contains(raw["Expert." + name + "Effect"], list.AccessibleName);
                }
                Click(host, body, "ExpertInsert");
                Assert.Contains(flag, editor.Text);
                Assert.False(run.Enabled);
            }
            Ui(host, () => editor.Text += " --simulate -- " + Url);
            Assert.True(run.Enabled, preview.Text);
            foreach (var key in new[] { "Expert.NoExecEffect", "Expert.NoMarkWatchedEffect" })
                Assert.Contains(raw[key], preview.Text.ReplaceLineEndings("\n"));
            Assert.DoesNotContain(Url, preview.Text);
            Ui(host, form.Close);
        }
        finally { AppTypography.SetScale(previous); }
    }
}

public sealed partial class WorkflowIntegrationTests
{
    [Theory, Trait("Fixture", "Stage3SPolicy")]
    [InlineData("--exec CANARY --no-exec")]
    [InlineData("--no-exec --exec=CANARY")]
    [InlineData("--mark-watched --no-mark-watched")]
    [InlineData("--no-mark-watched --mark-watched")]
    [InlineData("--exec-before-download CANARY --no-exec")]
    [InlineData("--no-exec-before-download")]
    [InlineData("--no-exec=CANARY")]
    [InlineData("--no-mark-watched=0")]
    [InlineData("--no-exe")]
    [InlineData("--no-mark-watch")]
    [InlineData("--mtd-unknown")]
    [InlineData("--no-exec --load-info-json -")]
    [InlineData("--no-exec --use-extractors -all,end")]
    [InlineData("--no-exec --download-archive CANARY")]
    [InlineData("--no-mark-watched --cookies CANARY")]
    [InlineData("--no-exec --plugin-dirs CANARY")]
    [InlineData("--no-exec --js-runtimes CANARY")]
    [InlineData("--no-exec --no-simulate")]
    [InlineData("--no-exec --force-write-archive")]
    [InlineData("--no-exec --alias --mtd-trick --mark-watched")]
    public async Task IllegalStatementRejectsTheEntireReview(string option)
    {
        const string command = "--simulate -- " + Url;
        var denial = Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(option + " " + command));
        Assert.StartsWith("Expert.", denial.Message);
        Assert.DoesNotContain("CANARY", denial.Message);
        Directory.CreateDirectory(root);
        var entry = Path.Combine(root, "first.conf");
        await File.WriteAllTextAsync(entry, "--config-locations second.conf\n--no-mark-watched --no-exec");
        foreach (var line in new[] { option, $"--alias --mtd-refuse '{option}'" })
        {
            await File.WriteAllTextAsync(Path.Combine(root, "second.conf"), line);
            var error = await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                YtDlpExpertConfiguration.PrepareAsync(entry, command, default));
            Assert.DoesNotContain("CANARY", error.Message);
        }
    }

    [Fact, Trait("Fixture", "Stage3SPolicy")]
    public void RestrictionsRequireAnalysisAndCannotChangeBetweenReviewAndLaunch()
    {
        foreach (var flag in new[] { "--no-mark-watched", "--no-exec" })
        foreach (var suffix in new[] { "", " --help", " --version", " " + Url, " -- " + Url, " --simulate", " --simulate -- " + Url + " --no-exec" })
            Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(flag + suffix));
        foreach (var option in new[] { "--mark-watched", "--exec CANARY", "--exec-before-download CANARY" })
            Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(option));
        var plan = YtDlpExpertService.Prepare("--no-exec --no-mark-watched --no-exec -s " + Url);
        plan.VerifyRestrictions(plan.Arguments);
        Assert.Throws<ArgumentException>(() => plan.VerifyRestrictions(plan.Arguments.Where(x => x != "--no-exec").ToArray()));
        foreach (var injected in new[] { "--mark-watched", "--exec", "--exec-before-download", "--no-exec", "--no-exe", "--" })
            Assert.Throws<ArgumentException>(() => plan.VerifyRestrictions([injected, .. plan.Arguments]));
    }

    [Fact, Trait("Fixture", "Stage3SPolicy")]
    public async Task EditorAliasResolutionPreservesEveryOriginAndManagedCacheOverride()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "first.conf");
        await File.WriteAllTextAsync(path, "--alias --mtd-safe --no-exec\n--alias --mtd-copy --mtd-safe\n--no-mark-watched");
        var config = await YtDlpExpertConfiguration.PrepareAsync(path,
            "--mtd-copy --no-cache-dir --no-mark-watched -s -- " + Url, default);
        Assert.Equal(["first.conf", "CLI → first.conf --mtd-copy → first.conf --mtd-safe", "CLI"],
            config.Command.Restrictions.Select(r => r.Origin));
        Assert.False(config.Command.UsesPrivateCache(true));
        Assert.Single(config.Command.Arguments, arg => arg == "--no-cache-dir");
        Assert.Single(config.Command.Arguments, arg => arg == "--no-js-runtimes");
        Assert.DoesNotContain("--mtd-copy", config.Command.Arguments);
    }
}
