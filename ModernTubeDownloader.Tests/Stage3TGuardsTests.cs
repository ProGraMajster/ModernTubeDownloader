using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Views;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3TPolicy")]
    public void ClientEditorPreservesUnrelatedTokensAndQuoting()
    {
        const string prefix = "  --print 'id'  ";
        const string suffix = " -- \"https://example.invalid/x?q=--impersonate\"";
        foreach (var spelling in new[] { ProfileCommand, "--impersonate\t'" + ChromeProfile + "'",
                     "'--impersonate=" + ChromeProfile + "'", "\"--impersonate\"  \"" + ChromeProfile + "\"" })
        {
            var text = prefix + spelling + suffix;
            Assert.Equal(prefix + "--impersonate " + FirefoxProfile + suffix, YtDlpExpertForm.EditClient(text, FirefoxProfile));
            Assert.Equal(prefix + suffix[1..], YtDlpExpertForm.EditClient(text, null));
        }
        Assert.Equal(suffix, YtDlpExpertForm.EditClient(suffix, null));
        Assert.Equal(ProfileCommand, YtDlpExpertForm.EditClient("--help", ChromeProfile));
        Assert.Throws<ArgumentException>(() => YtDlpExpertForm.EditClient("'unfinished", ChromeProfile));
    }

    private static void CheckClientTable(string version, string table)
    {
        var release = YtDlpReviewedReleases.Windows.Single(r => r.Version == version);
        var lines = table.ReplaceLineEndings("\n").Trim().Split('\n');
        var normalized = string.Join("\r\n", lines.Select(line => line.Replace(" ", "\t  ")));
        var clients = Assert.IsType<YtDlpClientCatalog>(YtDlpClientCatalog.Read(release, normalized));
        Assert.Equal(47, clients.Rows.Length);
        Assert.All(clients.Rows, row => Assert.Equal("curl_cffi", row.Provider));
        Assert.Null(YtDlpClientCatalog.Read(release with { Withdrawn = true }, table));
        Assert.Null(YtDlpClientCatalog.Read(release with { Sha256 = new string('0', 64) }, table));
        foreach (var malformed in new[] { "", table[..^10], string.Join('\n', lines[..^1]), table + "\n" + lines[^1],
                     table.Replace("Source", "Provider"), table.Replace("curl_cffi", "curl_cffi (unavailable)"),
                     table.Replace("curl_cffi", "other"), table.Replace("Chrome-133", "Chrome-999"),
                     table.Replace("Chrome-133", "Chrome"), table.Replace("Chrome-133", "Chrome-13.3."),
                     table.Replace("Chrome-133", "cHrome-133"),
                     table.Replace("Chrome-133", "Chrome-133\u001b[0m"), table.Replace(lines[^1], lines[^2]) })
            Assert.Null(YtDlpClientCatalog.Read(release, malformed));
    }

    private static async Task CheckClientScopeAsync(string home, string version, string table, CancellationToken token)
    {
        var release = YtDlpReviewedReleases.Windows.Single(r => r.Version == version);
        var clients = Assert.IsType<YtDlpClientCatalog>(YtDlpClientCatalog.Read(release, table));
        const string url = "https://example.invalid/x?private=CANARY";
        const string analysis = " --simulate --print id --print format_id -- " + url;
        YtDlpExpertPlan Prepare(string line) => YtDlpExpertService.Prepare(line, version, clients: clients);
        foreach (var row in clients.Rows)
        {
            var selected = Prepare("--impersonate=" + row.Value + analysis);
            Assert.Equal(row, selected.Client);
            Assert.DoesNotContain(url, selected.Preview);
            selected.VerifyRestrictions(selected.Arguments);
        }
        var plan = Prepare(ProfileCommand + analysis);
        Assert.Throws<ArgumentException>(() => plan.VerifyRestrictions(plan.Arguments.Select(v => v == ChromeProfile ? FirefoxProfile : v).ToArray()));
        Assert.Throws<ArgumentException>(() => plan.VerifyRestrictions(["--js-runtimes", "deno:path", .. plan.Arguments]));
        Assert.Throws<ArgumentException>(() => plan.VerifyClientEnvironment(true, false));
        Assert.Throws<ArgumentException>(() => plan.VerifyClientEnvironment(false, true));
        Prepare("--no-cache-dir " + ProfileCommand + analysis).VerifyClientEnvironment(true, false);
        var other = YtDlpReviewedReleases.Windows.Single(r => r.Version != version);
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(ProfileCommand + analysis, other.Version, clients: clients));
        foreach (var bad in new[] { "--impersonate", "--impersonate ''", "--impersonate=", "--impersonate chrome",
                     "--impersonate chrome-152", "--impersonate :windows-10", "--impersonate CHROME-152:WINDOWS-10",
                     "--impersonate any", "--impersonate unknown", "--impersonat " + ChromeProfile,
                     ProfileCommand + " " + ProfileCommand, "--impersonate unknown " + ProfileCommand,
                     ProfileCommand + " --impersonate " + FirefoxProfile, ProfileCommand + " --impersonate unknown" })
            Assert.Throws<ArgumentException>(() => Prepare(bad + analysis));
        foreach (var mix in new[] { "--exec echo", "--mark-watched", "--cookies c", "--cookies-from-browser chrome",
                     "--check-all-formats", "--check-formats", "--write-info-json", "--download-archive x",
                     "--print-to-file id " + YtDlpExpertPolicy.ReportName, "--print title", "-J", "-t mp4", "--color never",
                     "-F", "--load-pages", "--user-agent TEST", "--proxy TEST", "--js-runtimes deno", "--cache-dir x", ProfileListing })
            Assert.Throws<ArgumentException>(() => Prepare(ProfileCommand + " " + mix + analysis));
        foreach (var end in new[] { "", " --help", " --version", " -F", " --simulate -- file:///x", analysis + " " + url })
            Assert.Throws<ArgumentException>(() => Prepare(ProfileCommand + end));
        var file = Path.Combine(home, "profile.conf");
        foreach (var raw in new[] { ProfileCommand, "--impersonate=" + ChromeProfile,
                     "--alias --mtd-http '" + ProfileCommand + "'", "--alias --mtd-http --impersonate\n--mtd-http" })
        {
            await File.WriteAllTextAsync(file, raw, token);
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                YtDlpExpertConfiguration.PrepareAsync(file, analysis, token, version, clients));
        }
    }

    private sealed class AnalysisOutput(ProcessRunResult output) : IProcessRunner
    {
        internal int Calls;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Contains("--", request.Arguments);
            Assert.DoesNotContain(ProfileListing, request.Arguments);
            Assert.Contains(ChromeProfile, request.Arguments);
            Interlocked.Increment(ref Calls);
            return Task.FromResult(output);
        }
    }

    // Hold a real, complete result until the UI has cancelled it or changed the runtime.
    private sealed class DelayedTable : IProcessRunner
    {
        internal TaskCompletionSource<ProcessRunResult> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Assert.Contains(ProfileListing, request.Arguments);
            Assert.DoesNotContain("--", request.Arguments);
            Interlocked.Increment(ref Calls);
            return Response.Task;
        }
    }

    [HttpProfileTheory, Trait("Fixture", "Stage3TGuards")]
    [InlineData("--list-impersonate-targets")]
    public async Task ClientTableIntegrityScopeAndLateResults(string command)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "guards");
        var paths = await MakeProfileAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var version = app.Tools.YtDlp.InstalledVersion!;
            var native = new YtDlpExpertService(paths, app.Tools, utilityRunner: new ClientProcesses(home));
            var listing = await native.RunAsync(command, version, null, token);
            Assert.NotNull(listing.Clients);
            var ok = listing.Process;
            CheckClientTable(version, ok.StandardOutputText);
            await CheckClientScopeAsync(home, version, ok.StandardOutputText, token);
            // Even a byte-identical table in source output is not a listing. Never retry a failed request.
            foreach (var code in new[] { 0, 1 })
            {
                var source = new AnalysisOutput(ok with { ExitCode = code });
                var service = new YtDlpExpertService(paths, app.Tools, utilityRunner: source);
                var result = await service.RunAsync(ProfileCommand + " --simulate -- http://127.0.0.1/probe.html",
                    version, null, token, clients: listing.Clients);
                Assert.False(result.ListsClients);
                Assert.Null(result.Clients);
                Assert.Equal(code, result.Process.ExitCode);
                Assert.Equal(1, source.Calls);
            }
            var runner = new DelayedTable();
            using var host = ModernFormsTestHost.Create();
            using var form = new YtDlpExpertForm(app, service: new(paths, app.Tools, utilityRunner: runner));
            host.Show(form, 980, 820);
            var root = Root(form);
            var runtime = Find<ComboBox>(root, "ExpertRuntime");
            var editor = Find<TextBox>(root, "ExpertArguments");
            var facts = Find<Label>(root, "ExpertFacts");
            var rows = Find<ComboBox>(root, "ExpertClients");
            var run = Find<Button>(root, "ExpertRun");
            var stdout = Find<TextBox>(root, "ExpertStdout");
            var index = runtime.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(version);
            Ui(host, () => runtime.SelectedIndex = index);
            var text = ProfileCommand + " --simulate -- http://127.0.0.1/probe.html";
            Ui(host, () => editor.Text = text);
            var calls = 0;
            void Hold()
            {
                runner.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Click(host, root, "ExpertReadClients");
                calls++;
                WaitForTool(host, () => Volatile.Read(ref runner.Calls) == calls);
                Assert.False(run.Enabled);
                Assert.False(editor.Enabled);
                Assert.True(runtime.Enabled);
            }
            void Release(ProcessRunResult result, string key)
            {
                runner.Response.SetResult(result);
                WaitForTool(host, () => editor.Enabled);
                Assert.Equal(text, editor.Text);
                Assert.Contains(app.Localization[key], facts.Text);
                Assert.Empty(rows.Items.Cast<object>());
                Assert.False(run.Enabled);
                Assert.Equal(calls, runner.Calls);
            }
            Hold();
            Ui(host, () => runtime.SelectedIndex = 1 - index);
            Ui(host, () => runtime.SelectedIndex = index);
            Release(ok, "Expert.ClientListNeeded");
            Assert.Empty(stdout.Text);
            Hold();
            Click(host, root, "ExpertCancel");
            Release(ok, "Expert.Cancelled");
            Assert.Empty(stdout.Text);
            foreach (var invalid in new[] { ok with { ExitCode = 1 }, ok with { OutputTruncated = true },
                         ok with { StandardError = ok.StandardOutput, StandardOutput = [] },
                         ok with { StandardOutput = ok.StandardOutput.SkipLast(1).ToArray() },
                         ok with { StandardOutput = [ok.StandardOutputText.Replace("curl_cffi", "curl_cffi (unavailable)")] } })
            {
                Hold();
                Release(invalid, "Expert.ClientInvalid");
                Assert.Equal(invalid.StandardOutputText.ReplaceLineEndings("\n"), stdout.Text.ReplaceLineEndings("\n"));
                Assert.Equal(invalid.StandardErrorText.ReplaceLineEndings("\n"),
                    Find<TextBox>(root, "ExpertStderr").Text.ReplaceLineEndings("\n"));
            }
            Ui(host, form.Close);
        }
        finally { await app.ShutdownAsync(); }
    }
}
