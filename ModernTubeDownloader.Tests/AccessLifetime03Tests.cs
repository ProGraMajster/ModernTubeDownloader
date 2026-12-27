using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact, Trait("Fixture", "Stage3X")]
    public void AccessLifetime03NoPromptOrImplicitAccountWhenDataIsMissing()
    {
        const string address = "https://check.example.test/clip.mp4";
        const string video = "https://check.example.test/api/v1/videos/7dd33df8-e8f2-4c7f-9f7b-77453e31ace3";
        var marker = Guid.NewGuid().ToString("N");
        void Reject(Func<SourceAuthorization> create)
        {
            var error = Assert.Throws<InvalidDataException>(() => { using var unused = create(); });
            Assert.DoesNotContain(marker, error.ToString());
        }
        Reject(() => SourceAuthorization.Basic(address, marker, ""));
        Reject(() => SourceAuthorization.Basic(address, "", marker));
        Reject(() => SourceAuthorization.Basic(address, "wrong:user", marker));
        Reject(() => SourceAuthorization.Basic(address, "user", marker + "\n"));
        Reject(() => SourceAuthorization.Machine(address, ""));
        Reject(() => SourceAuthorization.MutualTls(address, "", null, marker));
        Reject(() => SourceAuthorization.VideoPassword(address, marker));
        Reject(() => SourceAuthorization.VideoPassword(video, " " + marker));
        Reject(() => SourceAuthorization.VideoPassword(video + "/comments", marker));
        Reject(() => SourceAuthorization.VideoPassword(video.Replace("7dd33df8-e8f2-4c7f-9f7b-77453e31ace3", Guid.Empty.ToString()), marker));
    }

    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData("pl", false)]
    [InlineData("en", false)]
    [InlineData("pl", true)]
    [InlineData("en", true)]
    public async Task AccessLifetime03LateConfirmationClearsCredentialsAndRequiresNewInput(string language, bool modern)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            app.Localization.SetLanguage(language);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1250, 900);
            var clock = new DeadlineTestClock();
            using var dialog = new SourceAccessForm(app) { Clock = clock };
            host.ShowDialog(dialog, shell);
            var panel = Root(dialog);
            var url = Find<TextBox>(panel, "AccessUrl");
            var user = Find<TextBox>(panel, "AccessUser");
            var secret = Find<TextBox>(panel, "AccessSecret");
            var status = Find<Label>(panel, "AccessResult");
            var marker = Guid.NewGuid().ToString("N");
            var notices = new List<string>();
            var calls = 0;
            dialog.Confirm = prompt =>
            {
                notices.Add(prompt.Message);
                clock.Advance(TimeSpan.FromSeconds(notices.Count == 1 ? 120 : 119));
                return Task.FromResult(DialogResult.Yes);
            };
            dialog.Execute = (_, _, _) => Task.FromResult(++calls == 1 ? SourceAccessResult.Public : SourceAccessResult.TimedOut);
            void Check(string key)
            {
                Ui(host, () => { url.Text = "https://check.example.test/clip.mp4"; user.Text = "user"; secret.Text = marker; });
                Click(host, panel, "AccessCheck");
                Pump(host, () => secret.Text.Length == 0);
                Assert.Empty(user.Text);
                Assert.Equal(app.Localization[key], status.Text);
                Assert.DoesNotContain(marker, notices[^1]);
                Assert.Contains(app.Localization["Access.Lifetime"], notices[^1]);
            }
            Check("Access.Expired");
            Assert.Equal(0, calls);
            Click(host, panel, "AccessCheck");
            Assert.Single(notices);
            Assert.Equal(0, calls);
            Check("Access.Public");
            Check("Access.TimedOut");
            Assert.Equal(2, calls);
            Assert.Equal(3, notices.Count);
            foreach (var languageCode in app.Localization.AvailableLanguages)
                foreach (var key in new[] { "Access.Lifetime", "Access.Public", "Access.Expired", "Access.TimedOut" })
                    Assert.False(string.IsNullOrWhiteSpace(app.Localization.GetResources(languageCode)[key]));
            Ui(host, dialog.Close);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        finally { await app.ShutdownAsync(); }
    }

    [Fact, Trait("Fixture", "Stage3X")]
    public async Task AccessLifetime03TimeoutIsolatedFromAnalysis135RemoteAndExport()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        var clock = new DeadlineTestClock();
        var login = Guid.NewGuid().ToString("N");
        var secret = Guid.NewGuid().ToString("N");
        var encoded = Convert.ToBase64String(Encoding.ASCII.GetBytes(login + ":" + secret));
        const string address = AnalysisUrl + "secret";
        var logs = app.Paths.LogDirectory;
        void Check(string value)
        {
            Assert.False(value.Contains(secret) || value.Contains(login) || value.Contains(encoded) || value.Contains(AnalysisCanary));
        }
        try
        {
            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var token = watchdog.Token;
            using var expired = SourceAuthorization.Basic(address, login, secret, clock);
            clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Equal(SourceAccessResult.Expired, await app.Authentication.CheckLocalSourceAsync(expired, address, token,
                () => throw new InvalidOperationException("Expired consent reached transport.")));
            Assert.Equal(SourceAccessResult.Blocked, await app.Authentication.CheckLocalSourceAsync(expired, address, token,
                () => throw new InvalidOperationException("Consent was reused.")));
            using var attempt = SourceAuthorization.Basic(address, login, secret, clock);
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var checks = 0;
            var pending = app.Authentication.CheckLocalSourceAsync(attempt, address, token, () => new SocketsHttpHandler
            {
                ConnectCallback = async (_, cancel) =>
                {
                    Interlocked.Increment(ref checks);
                    connected.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
                    throw new InvalidOperationException();
                }
            });
            await connected.Task.WaitAsync(token);
            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.False(pending.IsCompleted);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(SourceAccessResult.TimedOut, await pending.WaitAsync(token));
            Assert.Equal(1, checks);
            Assert.Equal(AuthenticationSource.None, app.Authentication.Source);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());

            var process = new AsyncProcessRunner(app.Logger);
            var probe = new AccessInvocationProbe(process, Check);
            var runner = new YtDlpProcessRunner(process, app.Tools, app.Logger, app.Authentication) { Invocations = probe };
            var metadata = new YtDlpMetadataService(runner, app.Settings, app.Logger);
            var error = await Assert.ThrowsAsync<ExternalProcessException>(() => metadata.AnalyzeLocalAsync(address, token));
            Assert.Equal(DownloadFailureCategory.Authentication, DownloadFailureClassifier.Classify(error).Category);
            Assert.Equal(1, probe.Starts);
            Check(error + error.Result!.StandardErrorText);

            using var port = new TcpListener(IPAddress.Loopback, 0);
            port.Start();
            var number = ((IPEndPoint)port.LocalEndpoint).Port;
            port.Stop();
            var settings = app.Settings.Current;
            settings.WebRemoteBindAddress = "127.0.0.1";
            settings.WebRemotePort = number;
            settings.WebRemoteRequireAuthentication = true;
            settings.EnableWebRemote = true;
            await app.WebRemote.ReconcileAsync();
            Assert.True(app.WebRemote.IsRunning);
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
                { BaseAddress = new Uri($"http://127.0.0.1:{number}/") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.WebRemote.Token);
            foreach (var route in new[] { "/api/v1/capabilities", "/api/v1/status", "/api/v1/queue/page?page=0", "/api/v1/live/page?page=0" })
                Check(await client.GetStringAsync(route, token));
            foreach (var route in new[] { "/api/source/access", "/api/expert/run" })
            {
                using var refused = await client.PostAsync(route, new StringContent("{}"), token);
                Assert.Contains(refused.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            }
            await app.WebRemote.StopAsync();
            Assert.Empty(app.History.Snapshot());
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(await app.Archives.SearchAsync("default", "", 20, token));
            var export = Path.Combine(fixture.Root, "diagnostics.zip");
            await app.Diagnostics.ExportAsync(export, true, token);
            using var zip = ZipFile.OpenRead(export);
            Assert.NotEmpty(zip.Entries);
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                Check(await reader.ReadToEndAsync(token));
            }
        }
        finally { await app.ShutdownAsync(); app.Dispose(); }
        foreach (var path in Directory.EnumerateFiles(logs, "*", SearchOption.AllDirectories)) Check(await File.ReadAllTextAsync(path));
    }

    private sealed class AccessInvocationProbe(IProcessRunner inner, Action<string> check) : IProcessRunner
    {
        public int Starts { get; private set; }
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Starts++;
            Assert.True(request.StandardInputBytes.IsEmpty);
            foreach (var argument in request.Arguments)
            {
                check(argument);
                Assert.DoesNotContain(argument, new[] { "--cookies", "--cookies-from-browser", "--username", "--password",
                    "--netrc", "--netrc-location", "--client-certificate", "--client-certificate-key",
                    "--client-certificate-password", "--video-password" });
            }
            foreach (var item in request.EnvironmentOverrides?.Values ?? []) check(item);
            return inner.RunAsync(request, token);
        }
    }
}
