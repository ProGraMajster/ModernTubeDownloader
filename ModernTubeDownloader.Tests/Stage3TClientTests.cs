using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

internal sealed class HttpProfileTheoryAttribute : TheoryAttribute
{
    public HttpProfileTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3J_EVIDENCE") is null ||
            Environment.GetEnvironmentVariable("MTD_STAGE3A_YTDLP") is null) Skip = "Supply a reviewed executable and a fresh evidence root.";
    }
}

public sealed partial class ExperiencePresentationTests
{
    private const string ChromeProfile = "chrome-152:windows-10";
    private const string FirefoxProfile = "firefox-155:windows-10";
    private const string ProfileCommand = "--impersonate " + ChromeProfile;
    private const string ProfileListing = "--list-impersonate-targets";
    private sealed record ClientObservation(string Path, string Method, string Family, bool Hint, bool Language, bool Credentials);

    private static async Task<WebApplication> StartClientOrigin(ConcurrentQueue<ClientObservation> requests, CancellationToken token)
    {
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var server = builder.Build();
        server.Use(async (http, next) =>
        {
            var headers = http.Request.Headers;
            var agent = headers.UserAgent.ToString();
            requests.Enqueue(new(http.Request.Path, http.Request.Method,
                agent.Contains("Firefox/") ? "firefox" : agent.Contains("Chrome/") ? "chrome" : "other",
                headers.ContainsKey("Sec-CH-UA"), headers.ContainsKey("Accept-Language"),
                headers.ContainsKey("Authorization") || headers.ContainsKey("Cookie") || headers.ContainsKey("Proxy-Authorization")));
            await next();
        });
        server.MapGet("/probe.html", () => Results.Text("""
            <!doctype html><html><head><title>MTD local fixture</title></head><body><video controls width="160" height="96"><source src="/media.mp4" type="video/mp4"></video></body></html>
            """, "text/html"));
        await server.StartAsync(token);
        return server;
    }

    private sealed class ClientProcesses(string home) : IProcessRunner
    {
        internal readonly ConcurrentQueue<string[]> Calls = new();
        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.True(request.StandardInputBytes.IsEmpty);
            var args = request.Arguments.ToArray();
            Assert.Equal("--ffmpeg-location", args[0]);
            args[1] = "<session>";
            Calls.Enqueue(args);
            var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(request, token);
            File.AppendAllText(Path.Combine(home, "launches.jsonl"), JsonSerializer.Serialize(new
            {
                args, result.ExitCode, seconds = result.Duration.TotalSeconds, result.OutputTruncated
            }) + "\n");
            return result;
        }
    }

    [HttpProfileTheory, Trait("Fixture", "Stage3TEntry")]
    [InlineData("--impersonate")]
    public async Task NativeListAndLegacyArgumentsExistBeforeProfileSupport(string option)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "entry");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<ClientObservation>();
        await using var server = await StartClientOrigin(requests, token);
        var url = server.Urls.Single() + "/probe.html";
        var analysis = "--simulate --print id --print format_id -- " + url;
        Assert.Equal(1, YtDlpOptionCatalog.ReviewedLegacy.FindExact(option)!.Arity);
        Assert.Equal([option, ChromeProfile], CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(ProfileCommand));
        Assert.Equal([option, ChromeProfile, "--", url], YtDlpInvocationComposer.Compose([], ProfileCommand, [], url));
        Assert.True(YtDlpNetworkPolicy.OwnsOption(option));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(ProfileCommand + " " + analysis));
        var file = Path.Combine(home, "direct.conf");
        foreach (var content in new[] { ProfileCommand, "--alias --mtd-http '" + ProfileCommand + "'\n--mtd-http" })
        {
            await File.WriteAllTextAsync(file, content, token);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, analysis, token));
        }
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var runner = new ClientProcesses(home);
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, utilityRunner: runner));
            host.Show(form, 940, 780);
            var root = Root(form);
            var runtime = Find<ComboBox>(root, "ExpertRuntime");
            Ui(host, () => runtime.SelectedIndex = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList()
                .IndexOf(app.Tools.YtDlp.InstalledVersion!));
            var search = Find<TextBox>(root, "ExpertOptionSearch");
            Ui(host, () => search.Text = option);
            Assert.Empty(Find<ComboBox>(root, "ExpertCatalog").Items.Cast<object>());
            var editor = Find<TextBox>(root, "ExpertArguments");
            var run = Find<Button>(root, "ExpertRun");
            Ui(host, () => editor.Text = ProfileCommand + " " + analysis);
            Assert.False(run.Enabled);
            Ui(host, () => search.Text = ProfileListing);
            Ui(host, () => editor.Text = "--help");
            Click(host, root, "ExpertInsert");
            Assert.Equal(ProfileListing, editor.Text);
            Assert.Empty(runner.Calls);
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            var stdout = Find<TextBox>(root, "ExpertStdout");
            Assert.Contains("curl_cffi", stdout.Text);
            Assert.Empty(requests);
            Assert.Contains(ProfileListing, Assert.Single(runner.Calls));
            Ui(host, () => editor.Text = analysis);
            Click(host, root, "ExpertRun");
            WaitForTool(host, () => run.Enabled);
            File.WriteAllText(Path.Combine(home, "selection.txt"), stdout.Text);
            Assert.NotEmpty(stdout.Text);
            Assert.DoesNotContain(option, runner.Calls.Last());
            Assert.Equal("/probe.html", Assert.Single(requests).Path);
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }
}
