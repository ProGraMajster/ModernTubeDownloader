using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed class PendingRemoteTests
{
    private static async Task WithHost(bool https, Func<AppServices, Task> exercise)
    {
        var root = Directory.CreateTempSubdirectory("mtd-remote-pending-");
        try
        {
            var paths = AppPaths.Create(root.FullName);
            await WebRemoteIntegrationTests.ConfigureFakeToolsAsync(paths);
            using var app = AppServices.Create(paths, deferWorkStart: true);
            try
            {
                app.Settings.Current.WebRemoteBindAddress = IPAddress.Loopback.ToString();
                app.Settings.Current.WebRemotePort = WebRemoteIntegrationTests.FreeLoopbackPort();
                app.Settings.Current.EnableWebRemote = true;
                app.Settings.Current.WebRemoteUseHttps = https;
                app.Settings.Current.FinalOutputDirectory = Path.Combine(root.FullName, "output");
                app.Settings.Current.TemporaryDirectory = Path.Combine(root.FullName, "temp");
                if (https) app.WebRemote.Certificates.Generate(IPAddress.Loopback);
                await app.WebRemote.ReconcileAsync();
                Assert.True(app.WebRemote.IsRunning, app.WebRemote.LastError);
                await app.Tools.Initialization;
                await exercise(app);
            }
            finally { await app.ShutdownAsync(); }
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public Task SixteenFirstRateLimitRefusalsLeaveNoAdmissionOrQueueEntry() =>
        WithHost(false, async app =>
        {
            using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(app.WebRemote.Address!), Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.WebRemote.Token);
            const string route = "/api/v1/queue/add";
            // Exhaust the real fixed mutation window without making any valid admission.
            for (var i = 0; i < 20; i++)
            {
                using var invalid = await client.PostAsJsonAsync(route, new { });
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            }
            var body = new WebRemoteHost.AddRequest("https://www.youtube.com/watch?v=fixture-preset",
                "best", "Auto", "full", null, null);
            for (var i = 0; i < 16; i++)
            {
                var id = Guid.CreateVersion7();
                var key = WebRemoteAdmission.Key(id, body);
                using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
                request.Headers.Add("Idempotency-Key", id.ToString("D"));
                using var refused = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
                Assert.Empty(await refused.Content.ReadAsByteArrayAsync());
                Assert.Equal(QueueAdmissionState.New, app.Queue.CheckAdmission(key, () => true).State);
            }
            Assert.Empty(app.Queue.Snapshot());
        });

    private sealed class BrowserFactAttribute : FactAttribute
    {
        public BrowserFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MTD_PWA_BROWSER")))
                Skip = "Set MTD_PWA_BROWSER to run the isolated HTTPS browser test.";
        }
    }

    private static string ProbePath()
    {
        if (Environment.GetEnvironmentVariable("MTD_PENDING_PROBE") is { Length: > 0 } script) return script;
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var local = Path.Combine(folder.FullName, "docs", "stabilization", "1.5.0", "02", "remote", "pending-kestrel.cjs");
            if (File.Exists(local)) return local;
        }
        throw new FileNotFoundException("Set MTD_PENDING_PROBE to the absolute path of pending-kestrel.cjs.");
    }

    [BrowserFact, Trait("Fixture", "PwaBrowser")]
    public Task BrowserConfirmsOneLostReceiptAfterPairingAgainOverPinnedLoopback() =>
        WithHost(true, async app =>
        {
            var browser = Environment.GetEnvironmentVariable("MTD_PWA_BROWSER")!;
            var script = ProbePath();
            Assert.True(Path.IsPathFullyQualified(browser) && File.Exists(browser));
            Assert.True(Path.IsPathFullyQualified(script) && File.Exists(script));
            using var certificate = app.WebRemote.Certificates.Load(IPAddress.Loopback);
            var pin = Convert.ToBase64String(SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo()));
            var start = new ProcessStartInfo("node")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { script, browser, app.WebRemote.Address!, pin }
            };
            using var process = Process.Start(start)!;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                var errors = process.StandardError.ReadToEndAsync(deadline.Token);
                await process.StandardInput.WriteLineAsync(app.WebRemote.Pairing.Snapshot.Code);
                var phase = await process.StandardOutput.ReadLineAsync(deadline.Token);
                Assert.True(phase == "revoke", phase is null ? await errors : "Unexpected browser phase.");
                var first = Assert.Single(app.Queue.Snapshot()).Id;
                app.WebRemote.RegenerateToken();
                await process.StandardInput.WriteLineAsync(app.WebRemote.Pairing.Snapshot.Code);
                process.StandardInput.Close();
                var result = process.StandardOutput.ReadToEndAsync(deadline.Token);
                await process.WaitForExitAsync(deadline.Token);
                Assert.True(process.ExitCode == 0, await errors);
                Assert.Equal("receipt replayed, expiry reconciled, four widths passed", (await result).Trim());
                Assert.Equal(first, Assert.Single(app.Queue.Snapshot()).Id);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
            }
        });
}
