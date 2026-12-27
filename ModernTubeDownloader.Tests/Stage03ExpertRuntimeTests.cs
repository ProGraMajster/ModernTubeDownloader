using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

internal sealed class ExpertRuntime03TheoryAttribute : TheoryAttribute
{
    public ExpertRuntime03TheoryAttribute()
    {
        if (new[] { "MTD_STAGE3D_OLD", "MTD_STAGE3D_NEW", "MTD_STAGE3A_FFMPEG", "MTD_STAGE3A_FFPROBE", "MTD_STAGE3A_DENO" }
            .Any(name => !File.Exists(Environment.GetEnvironmentVariable(name))))
            Skip = "Stage03Expert requires both verified Stage 3D executables and the Stage 3A tool set.";
    }
}

public sealed partial class WorkflowIntegrationTests
{
    internal static async Task<AppPaths> ExpertRuntimeProfileAsync(string home, string executableEnv, CancellationToken token)
    {
        var paths = AppPaths.Create(Path.Combine(home, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync(token);
        settings.Current.Updates.AutomaticChecks = false;
        settings.Current.EnableWebRemote = false;
        settings.Current.Startup.ShowTrayIcon = false;
        settings.Current.TemporaryDirectory = Path.Combine(home, "temp");
        settings.Current.FinalOutputDirectory = Path.Combine(home, "output");
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Assert.IsType<string>(Environment.GetEnvironmentVariable(executableEnv));
        settings.Current.CustomFfmpegPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG");
        settings.Current.CustomFfprobePath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE");
        settings.Current.CustomDenoPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO");
        await settings.SaveAsync(token);
        return paths;
    }

    private sealed class VodRuntime03Probe : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Equal("", request.EnvironmentOverrides!["PATH"]);
            Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG")!)), request.SearchPathPrefix);
            Assert.Contains("deno:" + Path.GetFullPath(Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO")!), request.Arguments);
            Assert.Contains("--no-plugin-dirs", request.Arguments);
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
        }
    }

    private sealed class ExpertRuntime03Probe : IProcessRunner
    {
        internal readonly List<ProcessRunRequest> Requests = [];
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Requests.Add(request);
            Assert.Equal("", request.EnvironmentOverrides!["PATH"]);
            Assert.False(request.EnvironmentOverrides.ContainsKey("DENO_DIR"));
            foreach (var flag in new[] { "--no-plugin-dirs", "--no-remote-components", "--no-cache-dir", "--no-js-runtimes" })
                Assert.Single(request.Arguments, argument => argument == flag);
            Assert.DoesNotContain(request.Arguments, arg => arg is "--js-runtimes" or "--plugin-dirs" or
                "--remote-components" or "--cache-dir" or "--preset-alias" || arg.Contains("--mtd-"));
            return new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
        }
    }

    [ExpertRuntime03Theory]
    [InlineData("2026.12.06", "MTD_STAGE3D_OLD")]
    [InlineData("2026.12.12", "MTD_STAGE3D_NEW")]
    public async Task Stage03ExpertReviewedRuntimeHonoursOptOutBeforeAcquiringDeno(string version, string executableEnv)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var token = limit.Token;
        var paths = await ExpertRuntimeProfileAsync(root, executableEnv, token);
        using var app = AppServices.Create(paths);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            // A user preset named after a built-in remains an independent source of preferences.
            var saved = await app.DownloadPresets.SaveAsync(null, "mp4", new("480",
                Media: new(Output: new(Metadata: true, Shortcut: true) { Comments = true })));
            var prior = DownloadPresetLibrary.Resolve(app.Settings.Current, saved, MediaTimeRange.Full);
            var reviewed = await app.Tools.ReviewPresetAsync("mp4", token);
            Assert.Equal(version, reviewed.Release.Version);
            var applied = reviewed.ForVideo(prior.Media);
            Assert.True(applied.Output!.Shortcut);
            Assert.True(applied.Output.Comments);
            var changed = applied with { Output = applied.Output with { Shortcut = false, Comments = false },
                Postprocess = new(DisableSponsorBlock: true) };
            var effective = DownloadPresetLibrary.Resolve(app.Settings.Current, saved, MediaTimeRange.Full,
                explicitMedia: changed, hasExplicitMedia: true);
            Assert.Equal(YtDlpConfigurationLevel.Job, effective.MediaLevel);
            var item = DownloadPreparation.PrepareVideo(Stage3OCommentTests.Video(), QualityPreset.Find("best"),
                PreferredVideoContainer.Auto, media: effective.Media, hasExplicitMedia: true);
            var legacy = app.Settings.Current.LegacyArguments;
            item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, legacy);
            item.MediaIntent = null;
            var frozen = YtDlpJobOptions.Read(item, legacy)!.Media!;
            Assert.Equal(YtDlpMediaContainer.Mp4, frozen.Merge);
            Assert.False(frozen.Output!.Comments);
            Assert.False(frozen.Output.Shortcut);
            Assert.True(frozen.Postprocess!.DisableSponsorBlock);
            Assert.True(Assert.Single(await app.DownloadPresets.ReadAsync()).Options.Media!.Output!.Shortcut);
            var probe = new ExpertRuntime03Probe();
            var service = new YtDlpExpertService(paths, app.Tools, utilityRunner: probe);
            var builder = WebApplication.CreateSlimBuilder([]);
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var server = builder.Build();
            int requests = 0;
            server.MapGet("/offline.mp4", () =>
            {
                Interlocked.Increment(ref requests);
                return Results.File(new byte[32768], "video/mp4", enableRangeProcessing: true);
            });
            await server.StartAsync(token);
            var source = server.Urls.Single() + "/offline.mp4";
            var file = Path.Combine(root, "safe.conf");
            await File.WriteAllTextAsync(file, """
                --alias --mtd-no-js '--no-js-runtimes'
                --alias --mtd-format '-tmp4'
                --mtd-format --no-remote-components --no-plugin-dirs
                """, token);
            var config = await YtDlpExpertConfiguration.PrepareAsync(file,
                $"--mtd-no-js --no-cache-dir --print id -- {source}", token, version);
            var result = await service.RunAsync(config, version, null, token, enableDeno: true, enableCache: true);
            Assert.True(result.Process.IsSuccess, result.Process.StandardErrorText);
            Assert.Contains("offline", result.Process.StandardOutputText);
            Assert.NotEmpty(result.Process.StandardOutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1));
            Assert.True(requests > 0);
            Assert.Empty(result.Files);
            Assert.Single(probe.Requests);
            Assert.False(Directory.Exists(Path.Combine(paths.RootDirectory, "expert-cache")));
            var logger = new NullAppLogger();
            var vod = new YtDlpProcessRunner(new(logger), app.Tools, logger) { Invocations = new VodRuntime03Probe() };
            var lines = new List<string>();
            var simulated = await vod.RunManagedAsync(YtDlpOperationContract.For(YtDlpOperation.Vod, requiresFfmpeg: true),
                source, ["--ignore-config", "--no-cache-dir", "--simulate", "--print", "id", "--", source],
                standardOutputLine: lines.Add, cancellationToken: token,
                media: new(new(YtDlpFormatMode.Native, "b"), YtDlpConfigurationLevel.Job, null));
            Assert.True(simulated.IsSuccess);
            Assert.Contains("offline", lines);
            await File.AppendAllTextAsync(file, "\n--exec denied", token);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(config, version, null, token, true, true));
            Assert.Single(probe.Requests);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }
}

public sealed partial class ExperiencePresentationTests
{
    private sealed class DelayedExpert03Process : IProcessRunner
    {
        internal TaskCompletionSource<ProcessRunResult> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken Token { get; private set; }
        internal int Calls;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Token = token;
            Interlocked.Increment(ref Calls);
            return Response.Task;
        }
    }

    [ExpertRuntime03Theory]
    [InlineData(false, "pl", "MTD_STAGE3D_OLD")]
    [InlineData(true, "en", "MTD_STAGE3D_NEW")]
    public async Task Stage03ExpertTitleAndPrivatePagesStayBoundToTheActiveDialog(bool modern, string language, string runtime)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var fixture = new Fixture();
        var paths = await WorkflowIntegrationTests.ExpertRuntimeProfileAsync(fixture.Root, runtime, limit.Token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(limit.Token);
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(language);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            foreach (var action in new[] { "finish", "cancel", "version" })
            {
                var job = new DelayedExpert03Process();
                using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, utilityRunner: job));
                var modal = host.ShowDialog(form, shell, new TestViewport(980, 820));
                var panel = Root(form);
                var version = Find<ComboBox>(panel, "ExpertRuntime");
                WaitForTool(host, () => version.Items.Count == 2);
                var index = version.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(app.Tools.YtDlp.InstalledVersion);
                Assert.True(index >= 0);
                var editor = Find<TextBox>(panel, "ExpertArguments");
                var title = form.Text;
                var parentTitle = owner.Text;
                Ui(host, () =>
                {
                    version.SelectedIndex = index;
                    editor.Text = "--print title -- https://example.invalid/video?test=PRIVATE";
                    Find<CheckBox>(panel, "ExpertShowActivity").Checked = true;
                    Find<ComboBox>(panel, "ExpertDirection").SelectedIndex = 2;
                });
                Click(host, panel, "ExpertRun");
                WaitForTool(host, () => Volatile.Read(ref job.Calls) > 0);
                Assert.Equal(title + " · " + app.Localization["Expert.Running"], form.Text);
                Assert.Equal(parentTitle, owner.Text);
                Assert.DoesNotContain("PRIVATE", form.Text);
                if (action == "cancel") Click(host, panel, "ExpertCancel");
                if (action == "version") Ui(host, () => version.SelectedIndex = 1 - index);
                if (action != "finish")
                {
                    Assert.True(job.Token.IsCancellationRequested);
                    Assert.Equal(title, form.Text);
                }
                const string mixed = "12 מִסְפָּר ٤٥٦ | mtd\u2067مرحبا\u2069\nשלום · a\u202eb";
                job.Response.SetResult(new(0, [mixed], [], TimeSpan.Zero));
                WaitForTool(host, () => editor.Enabled);
                Assert.Equal(title, form.Text);
                var display = Find<ExpertConsoleBox>(panel, "ExpertStdout");
                if (action == "finish")
                {
                    using var frame = modal.CaptureRenderedSnapshot();
                    Assert.Equal(ExpertConsoleBox.VisibleText(mixed), display.Text);
                    var log = Path.Combine(fixture.Root, "logical.txt");
                    form.PickConsoleFile = _ => Task.FromResult<string?>(log);
                    Click(host, panel, "ExpertExport");
                    Pump(host, () => File.Exists(log));
                    Assert.Contains(mixed, File.ReadAllText(log));
                }
                else
                {
                    Assert.Empty(display.Text);
                    Assert.False(Find<Button>(panel, "ExpertExport").Enabled);
                }
                Ui(host, form.Close);
                Pump(host, () => modal.IsClosed);
            }

            var process = new DelayedExpert03Process();
            var folder = Directory.CreateDirectory(Path.Combine(fixture.Root, "selected")).FullName;
            using var pages = new ExpertPagesForm(new(paths, app.Tools, pageRunner: process), app,
                app.Tools.YtDlp.InstalledVersion!, _ => Task.FromResult<string?>(folder));
            host.ShowDialog(pages, shell, new TestViewport(960, 820));
            var controls = Root(pages);
            Ui(host, () => Find<TextBox>(controls, "PageSource").Text = "https://example.invalid/page");
            Assert.False(Find<Button>(controls, "PageRun").Enabled);
            Ui(host, () => Find<CheckBox>(controls, "PageApprove").Checked = true);
            Click(host, controls, "PageRun");
            WaitForTool(host, () => Volatile.Read(ref process.Calls) > 0);
            const string record = "[generic] Dumping request to https://example.invalid/\n";
            process.Response.SetResult(new(0, [record + "YQ==\n" + record + "Yg==\n"], [], TimeSpan.Zero));
            var rows = Find<ComboBox>(controls, "PageResponses");
            var include = Find<CheckBox>(controls, "PageInclude");
            WaitForTool(host, () => rows.Enabled);
            Assert.Equal(2, rows.Items.Count);
            Ui(host, () => { include.Checked = true; rows.SelectedIndex = 1; include.Checked = true; });
            Click(host, controls, "PageFolder");
            Pump(host, () => Find<Button>(controls, "PageSave").Enabled);
            var occupied = Path.Combine(folder, "page-0001.dump");
            File.WriteAllText(occupied, "foreign");
            Click(host, controls, "PageSave");
            Pump(host, () => rows.Enabled);
            Assert.False(include.Checked);
            Assert.Equal("foreign", File.ReadAllText(occupied));
            Assert.Equal("b", File.ReadAllText(Path.Combine(folder, "page-0002.dump")));
            Ui(host, () => rows.SelectedIndex = 0);
            Assert.True(include.Checked);
            folder = Directory.CreateDirectory(Path.Combine(fixture.Root, "retry")).FullName;
            Click(host, controls, "PageFolder");
            Pump(host, () => Find<Button>(controls, "PageSave").Enabled);
            Click(host, controls, "PageSave");
            Pump(host, () => rows.Enabled);
            Assert.Equal("a", File.ReadAllText(Assert.Single(Directory.GetFiles(folder))));
            Assert.False(Find<CheckBox>(controls, "PageApprove").Checked);
            Assert.Equal(1, process.Calls);
            Ui(host, pages.Close);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }
}
