using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    public void Stage03ExpertCompatibilityPathHasOneExplicitRuntime()
    {
        var request = YtDlpProcessRunner.BuildEffectiveArguments(@"C:\Managed Tools\deno.exe",
            ["--ignore-config", "--simulate", "--", "https://example.invalid/video"]);
        Assert.Equal(["--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes", "--js-runtimes",
            @"deno:C:\Managed Tools\deno.exe", "--ignore-config", "--simulate", "--", "https://example.invalid/video"], request);
    }

    [Fact]
    public async Task Stage03ExpertDirectorySubstitutionInvalidatesShortcutApproval()
    {
        var output = Directory.CreateDirectory(Path.Combine(root, "approved")).FullName;
        var profile = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        var expert = new YtDlpExpertService(AppPaths.Create(profile), null!);
        var source = Path.Combine(root, "video.json");
        await File.WriteAllTextAsync(source, Stage3LMetadataTests.PublicSidecar(""));
        var data = await YtDlpExpertService.OpenVideoMetadataAsync(source, default);
        var formats = Stage3LMetadataTests.Formats();
        var plan = await expert.ReviewShortcutsAsync(data, output, formats, default);
        Directory.Move(output, Path.Combine(root, "original"));
        Directory.CreateDirectory(output);
        Assert.All(await expert.ExportShortcutsAsync(plan, formats, default), entry => Assert.NotNull(entry.ErrorKey));
        Assert.Empty(Directory.GetFileSystemEntries(output));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "original")));
    }

    [Fact]
    public async Task Stage03ExpertLiveFlagBlocksShortcutEvenWithAPublicVideoId()
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "live.json");
        await File.WriteAllTextAsync(source, """
            {"_type":"video","id":"123456789ab","extractor_key":"Youtube","title":"Test","is_live":true,
             "webpage_url":"https://www.youtube.com/watch?v=123456789ab","availability":"public"}
            """);
        var data = await YtDlpExpertService.OpenVideoMetadataAsync(source, default);
        Assert.Equal("ExpertVideo.Availability", data.SourceIssue);
        Assert.Null(data.Fields.WebpageUrl);
    }

    [Fact]
    public void Stage03ExpertPageCollisionAndRetryUseOnlyApprovedBytes()
    {
        var profile = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        var expert = new YtDlpExpertService(AppPaths.Create(profile), null!);
        var output = Directory.CreateDirectory(Path.Combine(root, "approved")).FullName;
        var a = new ExpertPage(1, "one"u8.ToArray());
        var b = new ExpertPage(3, "three"u8.ToArray());
        var selection = expert.ReviewPageFolder(output, [a, b]);
        Assert.All(selection.Save(new(true)), result => Assert.False(result.Created));
        Assert.Empty(Directory.GetFileSystemEntries(output));
        var existing = Path.Combine(output, a.FileName);
        File.WriteAllText(existing, "foreign");
        Assert.Equal([(a.FileName, false), (b.FileName, true)], selection.Save(default));
        Assert.Equal("foreign", File.ReadAllText(existing));
        Assert.Equal("three", File.ReadAllText(Path.Combine(output, b.FileName)));
        Assert.Equal(2, Directory.GetFiles(output).Length);
        var retry = Directory.CreateDirectory(Path.Combine(root, "retry")).FullName;
        Assert.True(Assert.Single(expert.ReviewPageFolder(retry, [a]).Save(default)).Created);
        Assert.Equal("one", File.ReadAllText(Assert.Single(Directory.GetFiles(retry))));
        Assert.Throws<InvalidOperationException>(() => expert.ReviewPageFolder(profile, [a]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage03ExpertCommentsNeverSilentlyDiscardTheFrozenExtractorOrRoute(bool generic)
    {
        var legacy = new AppSettings().LegacyArguments;
        var network = new YtDlpNetworkIntent(Proxy: YtDlpProxyMode.Direct, AcceptLanguage: "pl-PL",
            Extractor: generic ? YtDlpExtractorProfile.Generic : YtDlpExtractorProfile.YouTube);
        var media = Stage3OReplay.Plan(Stage3OCommentTests.New) with { Workflow = new(Network: network) };
        var job = DownloadPreparation.PrepareVideo(Stage3OCommentTests.Video(), QualityPreset.Find("best"),
            PreferredVideoContainer.Auto, media: media, hasExplicitMedia: true);
        if (generic)
        {
            Assert.Throws<ArgumentException>(() => YtDlpJobOptions.Capture(job, legacy));
            return;
        }
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
        job.MediaIntent = null;
        var calls = 0;
        var reader = new LocalVideoComments((request, _) =>
        {
            calls++;
            Assert.Equal(network, request.Network);
            Assert.Equal(Stage3OCommentTests.New, request.Options);
            return Task.FromResult<ProcessRunResult?>(null);
        });
        await reader.FetchAsync(job, default, legacy);
        Assert.Equal(1, calls);
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(true, "pl")]
    [InlineData(true, "en")]
    [InlineData(false, "pl")]
    [InlineData(false, "en")]
    public async Task Stage03ExpertSelectsOneReceiptAndDisablesDenoInPreview(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(language);
        var cache = new ExpertCache(app.Paths);
        var scope = Stage3MCacheTests.Older;
        await Stage3MCacheTests.SeedAsync(cache, scope, 2);
        try
        {
            using (var host = ModernFormsTestHost.Create())
            {
                using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
                using var expert = new YtDlpExpertForm(app);
                var shell = host.Show(owner, 1120, 820);
                var cli = host.ShowDialog(expert, shell, new TestViewport(715, 761));
                var controls = Root(expert);
                var editor = Find<TextBox>(controls, "ExpertArguments");
                var preview = Find<TextBox>(controls, "ExpertPreview");
                var deno = Find<CheckBox>(controls, "ExpertManagedDeno");
                const string source = "--print title -- https://example.invalid/video";
                Ui(host, () => { deno.Checked = true; editor.Text = source; });
                Assert.Contains("deno:<managed>", preview.Text);
                Ui(host, () => editor.Text = "--no-js-runtimes " + source);
                Assert.False(deno.Enabled);
                Assert.Contains("--no-js-runtimes", preview.Text);
                Assert.DoesNotContain("deno:<managed>", preview.Text);
                Ui(host, () => editor.Text = source);
                Assert.True(deno.Enabled && deno.Checked);
                Assert.Contains("deno:<managed>", preview.Text);
                using var dialog = new ExpertCacheForm(cache, scope, app.Localization, true);
                host.ShowDialog(dialog, cli, new TestViewport(675, 500));
                var panel = Root(dialog);
                var confirm = Find<Button>(panel, "ExpertCacheConfirm");
                Pump(host, () => Find<Button>(panel, "ExpertCacheReview").Enabled);
                Click(host, panel, "ExpertCacheReview");
                Pump(host, () => confirm.Enabled);
                var selection = Find<ComboBox>(panel, "ExpertCacheSelection");
                Assert.Equal(3, selection.Items.Count);
                Ui(host, () => selection.SelectedIndex = 2);
                Click(host, panel, "ExpertCacheConfirm");
                Pump(host, () => Find<Button>(panel, "ExpertCacheReview").Enabled);
                Ui(host, dialog.Close);
                Ui(host, expert.Close);
                host.Dispatcher.ThrowUnhandledExceptions();
            }
            Assert.Single((await cache.InspectAsync(scope, default)).Plan!.Approved);
        }
        finally { await app.ShutdownAsync(); }
    }

    [Theory]
    [InlineData(true, "pl")]
    [InlineData(true, "en")]
    [InlineData(false, "pl")]
    [InlineData(false, "en")]
    public async Task Stage03ExpertReloadsSponsorProfileWithoutCarryingConsent(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(language);
        try
        {
            var store = new SponsorServers(app.Paths);
            var saved = await store.SaveAsync("Owned", "https://a.example.com", null, default);
            Task<SponsorServer?> update;
            using (var host = ModernFormsTestHost.Create())
            {
                using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
                var shell = host.Show(owner, 1200, 900);
                using var form = new AdvancedDownloadOptionsForm(app.Localization, app.Settings.Current,
                    Stage3Q3PolicyTests.Source(), new(), new(), PreferredVideoContainer.Mp4, sponsorServers: store);
                host.ShowDialog(form, shell, new TestViewport(690, 690));
                var panel = Root(form);
                Ui(host, () => Find<TextBox>(panel, "AdvancedOptionSearch").Text = "--sponsorblock-api");
                Click(host, panel, "AdvancedOptionFind");
                var mode = Find<ComboBox>(panel, "AdvancedSponsorBlockMode");
                var server = Find<ComboBox>(panel, "SponsorServer.Title");
                var consent = Find<CheckBox>(panel, "SponsorServer.Consent");
                var encode = Find<CheckBox>(panel, "SponsorServer.Reencode");
                Ui(host, () => { mode.SelectedIndex = 3; server.SelectedIndex = 1; consent.Checked = encode.Checked = true; });
                update = store.SaveAsync("Owned", "https://b.example.com", saved!.Revision, default);
                Pump(host, () => update.IsCompleted);
                Assert.True(update.IsCompletedSuccessfully, update.Exception?.Message);
                Click(host, panel, "SponsorServer.Reload");
                Assert.False(consent.Checked || encode.Checked);
                Assert.Equal(0, server.SelectedIndex);
                Assert.Equal(1, mode.SelectedIndex);
                Assert.Contains("https://b.example.com", server.Items[1].ToString());
                Assert.Null(form.LocalSponsor);
                Ui(host, form.Close);
                host.Dispatcher.ThrowUnhandledExceptions();
            }
            Assert.NotNull(await update);
        }
        finally { await app.ShutdownAsync(); }
    }
}
