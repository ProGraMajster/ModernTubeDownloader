using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteApiContractTests
{
    private const string Versions = "X-MTD-API-Versions";
    private const string Capabilities = "/api/v1/capabilities";
    private const string Status = "/api/v1/status";
    private const string QueuePage = "/api/v1/queue/page?page=0";
    private const string LivePage = "/api/v1/live/page?page=0";
    private static readonly string[] Protected = [Capabilities, Status, QueuePage, LivePage];

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.1", false)]
    [InlineData("192.168.10.2", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("10.0.0.1", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("203.0.113.1", false)]
    public void OnlyCanonicalPrivateAddressesCanBindAndLanRequiresHttpsWithPairing(string address, bool valid)
    {
        var ip = IPAddress.Parse(address);
        Assert.False(WebRemoteHost.ValidBind(ip, address, []));
        Assert.Equal(valid, WebRemoteHost.ValidBind(ip, address, [address]));
        if (!valid) return;
        foreach (var tls in new[] { false, true })
        foreach (var auth in new[] { false, true })
            Assert.Equal(address == "127.0.0.1" || tls && auth, WebRemoteHost.AllowedTransport(ip, tls, auth));
    }

    [Fact]
    public Task UnsavedAuthenticationChangeCannotOpenAnAnonymousWindow() =>
        WithHostAsync(async (app, client) =>
        {
            Assert.True(app.WebRemote.IsPairingRequired);
            await ExpectAsync(client, "/api/status", HttpStatusCode.Unauthorized);
            app.Settings.Current.WebRemoteRequireAuthentication = false;
            await ExpectAsync(client, "/api/status", HttpStatusCode.ServiceUnavailable);
            Assert.True(app.WebRemote.IsPairingRequired);
            await app.WebRemote.ReconcileAsync();
            await ExpectAsync(client, "/api/status", HttpStatusCode.OK);
            app.Settings.Current.WebRemoteRequireAuthentication = true;
            await ExpectAsync(client, "/api/status", HttpStatusCode.ServiceUnavailable);
            await app.WebRemote.ReconcileAsync();
            await ExpectAsync(client, "/api/status", HttpStatusCode.Unauthorized);
        });

    [Fact]
    public Task BearerCannotBypassPairingOriginAndOneRevocationLeavesTheOtherDevice() =>
        WithHostAsync(async (app, client) =>
        {
            var pairing = app.WebRemote.Pairing;
            var code = pairing.Snapshot.Code;
            var origin = client.BaseAddress!.GetLeftPart(UriPartial.Authority);
            Authorize(app, client);
            client.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/pair", new { code })).StatusCode);
            client.DefaultRequestHeaders.Remove("X-MTD-Request");
            client.DefaultRequestHeaders.Add("Origin", origin);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/pair", new { code })).StatusCode);
            client.DefaultRequestHeaders.Authorization = null;
            client.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/pair?legacy=1", new { code })).StatusCode);
            Assert.Equal(code, pairing.Snapshot.Code);
            (await client.PostAsJsonAsync("/api/pair", new { code })).EnsureSuccessStatusCode();
            var first = Assert.Single(pairing.Sessions);
            pairing.Regenerate();
            using var second = new HttpClient { BaseAddress = client.BaseAddress };
            second.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            second.DefaultRequestHeaders.Add("Origin", origin);
            (await second.PostAsJsonAsync("/api/pair", new { code = pairing.Snapshot.Code })).EnsureSuccessStatusCode();
            Assert.True(pairing.RevokeSession(first.Id));
            await ExpectAsync(client, Status, HttpStatusCode.Unauthorized);
            await ExpectAsync(second, Status, HttpStatusCode.OK);
            Assert.NotEqual(first.Id, Assert.Single(pairing.Sessions).Id);
        });

    private sealed class FutureClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddYears(2);
    }

    [Theory]
    [InlineData("address")]
    [InlineData("expiry")]
    [InlineData("rotation")]
    [InlineData("replaced")]
    public Task RunningIdentityChangesInvalidateTheOldSessionAndBearer(string failure) =>
        WithHostAsync(async (app, client) =>
        {
            var host = app.WebRemote;
            app.Settings.Current.WebRemoteUseHttps = true;
            await host.ReconcileAsync();
            Assert.False(host.IsRunning);
            Assert.Null(host.Address);
            await host.GenerateCertificateAsync();
            Assert.True(host.IsRunning, host.LastError);
            var prior = host.Token;
            var first = host.Certificates.Fingerprint(IPAddress.Loopback);
            var session = host.Pairing.Pair(host.Pairing.Snapshot.Code, "fixture").Session;
            Assert.True(host.Pairing.Authenticate(session));
            if (failure == "rotation")
            {
                await host.GenerateCertificateAsync();
                Assert.True(host.IsRunning, host.LastError);
                Assert.NotEqual(first, host.Certificates.Fingerprint(IPAddress.Loopback));
            }
            else
            {
                if (failure == "replaced")
                {
                    host.Certificates.Generate(IPAddress.Loopback);
                    await host.ReconcileAsync();
                }
                else
                {
                    if (failure == "expiry") host.IdentityClock = new FutureClock();
                    else host.ActiveAddresses = () => [];
                    await host.RevalidateIdentityAsync();
                }
                Assert.False(host.IsRunning);
                Assert.Null(host.Address);
                Assert.Null(host.Pairing.Snapshot.Code);
                Assert.NotNull(host.LastError);
            }
            Assert.False(host.Pairing.Authenticate(session));
            Assert.Empty(host.Pairing.Sessions);
            Assert.NotEqual(prior, host.Token);
        });

    private sealed class BrowserFactAttribute : FactAttribute
    {
        public BrowserFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MTD_PWA_BROWSER")))
                Skip = "Set MTD_PWA_BROWSER to an installed Chromium executable for isolated browser qualification.";
        }
    }

    [BrowserFact, Trait("Fixture", "PwaBrowser")]
    public Task StaticWorkerInIsolatedBrowser() =>
        WithHostAsync(async (app, client) =>
        {
            var browser = Environment.GetEnvironmentVariable("MTD_PWA_BROWSER")!;
            var script = Path.Combine(AppContext.BaseDirectory, "Test-WebRemoteHeadless.cjs");
            Assert.True(Path.IsPathFullyQualified(browser) && File.Exists(browser) && File.Exists(script),
                "Check the copied script and absolute browser path.");
            var start = new System.Diagnostics.ProcessStartInfo("node")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { script, browser, client.BaseAddress!.GetLeftPart(UriPartial.Authority) }
            };
            using var process = System.Diagnostics.Process.Start(start)!;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
                var error = process.StandardError.ReadToEndAsync(deadline.Token);
                await process.StandardInput.WriteLineAsync(app.WebRemote.Pairing.Snapshot.Code);
                process.StandardInput.Close();
                await process.WaitForExitAsync(deadline.Token);
                Assert.True(process.ExitCode == 0, await error);
                Assert.Contains("public shell 13/13, offline reload, reconnect and logout passed", await output);
                Assert.Empty(app.Queue.Snapshot());
            }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        });

    [Fact]
    public Task PublicShellRevisionCoversStaticResourcesOnly() =>
        WithHostAsync(async (app, client) =>
        {
            const string revisionHeader = "X-MTD-Public-Revision";
            using var worker = await client.GetAsync("/sw.js");
            worker.EnsureSuccessStatusCode();
            Assert.True(worker.Headers.CacheControl?.NoCache);
            Assert.Equal("text/javascript", worker.Content.Headers.ContentType?.MediaType);
            var source = await worker.Content.ReadAsStringAsync();
            Assert.DoesNotContain("__MTD_PUBLIC_REVISION__", source);
            var revision = System.Text.RegularExpressions.Regex.Match(source, "const revision = \"([0-9a-f]{64})\";").Groups[1].Value;
            Assert.Equal(64, revision.Length);
            string[] assets = ["/", "/app.css", "/remote-queue.css", "/time-input.css", "/time-input.js",
                "/i18n.js", "/support.js", "/app.js", "/locales.json", "/manifest.webmanifest",
                "/icon-192.png", "/icon-512.png", "/icon-maskable-512.png"];
            foreach (var path in assets)
            {
                using var response = await client.GetAsync(path);
                response.EnsureSuccessStatusCode();
                Assert.Equal(revision, Assert.Single(response.Headers.GetValues(revisionHeader)));
                Assert.True(response.Headers.CacheControl?.Public);
                Assert.True(response.Headers.CacheControl?.MustRevalidate);
                Assert.False(response.Headers.Contains("Set-Cookie"));
                Assert.Contains($"[\"{path}\", \"{response.Content.Headers.ContentType?.MediaType}\"]", source);
                if (!path.EndsWith(".png", StringComparison.Ordinal)) continue;
                using var image = SkiaSharp.SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
                Assert.NotNull(image);
                Assert.Equal(path == "/icon-192.png" ? 192 : 512, image.Width);
                Assert.Equal(image.Width, image.Height);
                if (path.Contains("maskable", StringComparison.Ordinal)) Assert.Equal(255, image.GetPixel(0, 0).Alpha);
            }
            Authorize(app, client);
            foreach (var path in new[] { "/api/auth-mode", Status, QueuePage, "/app.js?hint=1", "/missing" })
            {
                using var response = await client.GetAsync(path);
                Assert.False(response.Headers.Contains(revisionHeader));
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
        });

    [Fact]
    public Task BootstrapPreservesLegacyShapeAndAllVersionedReadsEnforceSessionAndOrigin() =>
        WithHostAsync(async (app, client) =>
        {
            using var bootstrap = await client.GetAsync("/api/auth-mode");
            Assert.Equal("1", Assert.Single(bootstrap.Headers.GetValues(Versions)));
            var mode = await bootstrap.Content.ReadFromJsonAsync<JsonElement>();
            AssertFields(mode, "authenticationRequired", "desktopLanguage");
            Assert.True(mode.GetProperty("authenticationRequired").GetBoolean());
            foreach (var route in Protected)
                await ExpectAsync(client, route, HttpStatusCode.Unauthorized);

            var origin = client.BaseAddress!.GetLeftPart(UriPartial.Authority);
            client.DefaultRequestHeaders.Add("Origin", origin);
            client.DefaultRequestHeaders.Add("X-MTD-Request", "1");
            using var paired = await client.PostAsJsonAsync("/api/pair", new { code = app.WebRemote.Pairing.Snapshot.Code });
            paired.EnsureSuccessStatusCode();
            foreach (var route in Protected)
            {
                using var result = await client.GetAsync(route);
                result.EnsureSuccessStatusCode();
                Assert.True(result.Headers.CacheControl?.NoStore);
                Assert.Equal(1, (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("apiVersion").GetInt32());
            }
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", "https://different.example");
            foreach (var route in Protected)
                await ExpectAsync(client, route, HttpStatusCode.Forbidden);
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", origin);
            using var logout = await client.PostAsync("/api/logout", null);
            logout.EnsureSuccessStatusCode();
            foreach (var route in Protected)
                await ExpectAsync(client, route, HttpStatusCode.Unauthorized);

            Authorize(app, client);
            await ExpectAsync(client, Status, HttpStatusCode.OK);
            app.Settings.Current.EnableWebRemote = false;
            await app.WebRemote.ReconcileAsync();
            app.Settings.Current.EnableWebRemote = true;
            await app.WebRemote.ReconcileAsync();
            Assert.True(app.WebRemote.IsRunning, app.WebRemote.LastError);
            await ExpectAsync(client, Status, HttpStatusCode.Unauthorized);
            Authorize(app, client);
            await ExpectAsync(client, Status, HttpStatusCode.OK);
            app.Settings.Current.WebRemoteRequireAuthentication = false;
            await app.WebRemote.ReconcileAsync();
            client.DefaultRequestHeaders.Authorization = null;
            using var anonymous = await client.GetAsync("/api/auth-mode");
            Assert.False(anonymous.Headers.Contains(Versions));
            await ExpectAsync(client, "/api/status", HttpStatusCode.OK);
            foreach (var route in Protected)
                await ExpectAsync(client, route, HttpStatusCode.Forbidden);
        });

    [Fact]
    public Task NegotiationRejectsUnsupportedFeaturesAndInvalidOrOversizedReadsBeforeAnyMutation() =>
        WithHostAsync(async (app, client) =>
        {
            Authorize(app, client);
            var negotiated = await client.GetFromJsonAsync<JsonElement>(Capabilities + "?require=live.page&require=queue.page");
            AssertFields(negotiated, "apiVersion", "capabilities", "limits");
            Assert.Equal(new[] { "status.read", "queue.page", "live.page", "queue.add" },
                negotiated.GetProperty("capabilities").EnumerateArray().Select(value => value.GetString()));
            var limits = negotiated.GetProperty("limits");
            Assert.Equal(30, limits.GetProperty("defaultPageSize").GetInt32());
            Assert.Equal(30, limits.GetProperty("maxPageSize").GetInt32());
            Assert.Equal(120, limits.GetProperty("maxQueryLength").GetInt32());
            Assert.Equal(512, limits.GetProperty("maxTitleLength").GetInt32());
            await ExpectAsync(client, Capabilities + "?require=queue.page&require=raw.logs", HttpStatusCode.NotAcceptable);
            await ExpectAsync(client, Capabilities + "?require=", HttpStatusCode.BadRequest);
            await ExpectAsync(client, "/api/v2/status", HttpStatusCode.NotFound);
            await ExpectAsync(client, "/api/v1/queue", HttpStatusCode.NotFound);
            await ExpectAsync(client, Status + "?path=local", HttpStatusCode.BadRequest);
            foreach (var collection in new[] { "queue", "live" })
            {
                var route = $"/api/v1/{collection}/page";
                foreach (var query in new[] { "", "?page=-1", "?page=0&page=1", "?page=71582789&pageSize=30",
                             "?page=0&pageSize=0", "?page=0&pageSize=31", "?page=0&pageSize=2&pageSize=1",
                             "?page=0&q=x&q=y", "?page=0&q=" + new string('a', 121), "?page=0&unknown=true" })
                    await ExpectAsync(client, route + query, HttpStatusCode.BadRequest);
                await ExpectAsync(client, route + "?page=2147483647&pageSize=1", HttpStatusCode.OK);
                await ExpectAsync(client, route + "?page=0&q=" + new string('a', 120), HttpStatusCode.OK);
            }
            await ExpectAsync(client, QueuePage + "&status=scheduled", HttpStatusCode.BadRequest);
            await ExpectAsync(client, LivePage + "&status=queued", HttpStatusCode.BadRequest);
            foreach (var size in new[] { 1, 8193 })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, QueuePage) { Content = new ByteArrayContent(new byte[size]) };
                using var result = await client.SendAsync(request);
                Assert.Equal(size == 1 ? 400 : 413, (int)result.StatusCode);
                Assert.True(result.Headers.ConnectionClose);
            }
            using var write = await client.PostAsJsonAsync("/api/v1/queue/add", new { url = "https://example.test/" });
            Assert.Equal(HttpStatusCode.BadRequest, write.StatusCode);
            using var unknown = await client.PostAsJsonAsync("/api/v1/queue/execute", new { });
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.Live.Snapshot());
        });

    [Fact]
    public Task BoundedPagesUseDesktopIdsAndExposeOnlyTheDisplayedFieldsToSearch() =>
        WithHostAsync(async (app, client) =>
        {
            Authorize(app, client);
            client.DefaultRequestHeaders.Add("X-MTD-Language", "en");
            const string privateMarker = "private-marker-123";
            var jobs = Enumerable.Range(0, 33).Select(index => new DownloadQueueItem
            {
                VideoId = $"contract-{index}", Title = $"Needle {index}",
                SourceUrl = $"https://example.test/{index}?token={privateMarker}",
                ThumbnailUrl = $"https://example.test/{privateMarker}", OutputDirectory = Path.Combine(app.Paths.RootDirectory, privateMarker),
                FailureMessageKey = privateMarker, Status = index % 2 == 0 ? DownloadStatus.Failed : DownloadStatus.Queued
            }).ToArray();
            jobs[0].Title = new string('a', 511) + "🎬" + privateMarker;
            Assert.Equal(33, app.Queue.AddRangeSkippingDuplicates(jobs).Added);
            var first = await client.GetFromJsonAsync<JsonElement>(QueuePage);
            AssertFields(first, "apiVersion", "page", "pageSize", "total", "items");
            Assert.Equal(33, first.GetProperty("total").GetInt32());
            Assert.Equal(30, first.GetProperty("items").GetArrayLength());
            Assert.DoesNotContain(privateMarker, first.GetRawText());
            var head = first.GetProperty("items")[0];
            Assert.Equal(new string('a', 511), head.GetProperty("title").GetString());
            Assert.True(head.GetProperty("hasThumbnail").GetBoolean());
            AssertFields(head, "id", "position", "title", "status", "statusText", "progress", "speed", "etaSeconds",
                "quality", "container", "range", "retryAttempt", "maximumAttempts", "priority", "priorityText", "error", "hasThumbnail");
            var filtered = await client.GetFromJsonAsync<JsonElement>("/api/v1/queue/page?page=1&pageSize=2&status=queued&q=%20needle%20");
            Assert.Equal(16, filtered.GetProperty("total").GetInt32());
            Assert.Equal(2, filtered.GetProperty("pageSize").GetInt32());
            Assert.Equal(jobs[5].Id, filtered.GetProperty("items")[0].GetProperty("id").GetGuid());
            Assert.Equal(6, filtered.GetProperty("items")[0].GetProperty("position").GetInt32());
            var legacy = await client.GetFromJsonAsync<JsonElement>("/api/queue/page?page=0");
            AssertFields(legacy, "page", "pageSize", "total", "items");
            Assert.Equal(30, legacy.GetProperty("items").GetArrayLength());

            var pending = app.Live.Add($"https://www.youtube.com/live/fixture?token={privateMarker}", null,
                "720", LiveStartPolicy.FromNow, waiting: true);
            var live = await client.GetFromJsonAsync<JsonElement>(LivePage + "&pageSize=1&status=scheduled");
            var session = Assert.Single(live.GetProperty("items").EnumerateArray());
            AssertFields(session, "id", "title", "state", "stateText", "recordedSeconds", "bytes", "speed", "nextCheckAt",
                "retryAt", "scheduledStartAt", "partsCount", "startPolicy", "canResume", "isActive", "retryCount", "quality",
                "container", "error");
            Assert.Equal(pending.Id, session.GetProperty("id").GetGuid());
            Assert.DoesNotContain(privateMarker, live.GetRawText());
            Assert.DoesNotContain("youtube.com", live.GetRawText());
            foreach (var route in new[] { "/api/live", "/api/live/page?page=0" })
            {
                var legacyLive = await client.GetStringAsync(route);
                Assert.DoesNotContain(privateMarker, legacyLive);
                Assert.DoesNotContain("youtube.com", legacyLive);
                Assert.Contains(pending.Id.ToString(), legacyLive);
            }
            foreach (var route in new[] { LivePage, QueuePage, "/api/live/page?page=0" })
            {
                var hidden = await client.GetFromJsonAsync<JsonElement>(route + "&q=" + privateMarker);
                Assert.Equal(0, hidden.GetProperty("total").GetInt32());
            }
            app.Live.Update(pending.Id, item => item.Title = "Visible programme", persist: false);
            var updated = await client.GetFromJsonAsync<JsonElement>(LivePage + "&q=PROGRAMME");
            Assert.Equal(pending.Id, Assert.Single(updated.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

            var cancelled = new DefaultHttpContext { RequestAborted = new CancellationToken(canceled: true) };
            cancelled.Request.QueryString = new QueryString("?page=0");
            Assert.Throws<OperationCanceledException>(() => app.WebRemote.ReadVersionedQueuePage(cancelled));
            Assert.Throws<OperationCanceledException>(() => app.WebRemote.ReadVersionedLivePage(cancelled));
        });

    [Fact]
    public Task ConditionalReadsTrackLanguageDesktopChangesAndRevocation() =>
        WithHostAsync(async (app, client) =>
        {
            Authorize(app, client);
            var job = new DownloadQueueItem { VideoId = "contract-validator", Title = "Initial title" };
            app.Queue.Add(job);
            var status = await client.GetFromJsonAsync<JsonElement>(Status);
            AssertFields(status, "apiVersion", "paused", "count", "language", "authenticationRequired",
                "remainingAdmissionSeconds", "readiness");
            Assert.Equal(JsonValueKind.Null, status.GetProperty("readiness").ValueKind);
            app.Settings.Current.WebRemoteShareReadiness = true;
            Assert.Equal(JsonValueKind.Object, (await client.GetFromJsonAsync<JsonElement>(Status)).GetProperty("readiness").ValueKind);

            client.DefaultRequestHeaders.Add("X-MTD-Language", "en");
            using var first = await client.GetAsync(QueuePage);
            var validator = Assert.IsType<EntityTagHeaderValue>(first.Headers.ETag);
            client.DefaultRequestHeaders.IfNoneMatch.Add(validator);
            using var unchanged = await client.GetAsync(QueuePage);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
            Assert.Equal(validator, unchanged.Headers.ETag);
            Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());
            client.DefaultRequestHeaders.Remove("X-MTD-Language");
            client.DefaultRequestHeaders.Add("X-MTD-Language", "pl");
            await ExpectAsync(client, QueuePage, HttpStatusCode.OK);
            client.DefaultRequestHeaders.Remove("X-MTD-Language");
            client.DefaultRequestHeaders.Add("X-MTD-Language", "en");
            var polls = Enumerable.Range(0, 5).Select(_ => client.GetAsync(QueuePage)).ToArray();
            app.Queue.Update(job.Id, item => item.Title = "Desktop edit");
            foreach (var poll in await Task.WhenAll(polls))
            {
                using (poll) Assert.Contains(poll.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotModified });
            }
            using var changed = await client.GetAsync(QueuePage);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.NotEqual(validator, changed.Headers.ETag);
            var row = Assert.Single((await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
            Assert.Equal(job.Id, row.GetProperty("id").GetGuid());
            Assert.Equal("Desktop edit", row.GetProperty("title").GetString());
            client.DefaultRequestHeaders.IfNoneMatch.Clear();
            client.DefaultRequestHeaders.IfNoneMatch.Add(changed.Headers.ETag!);
            app.WebRemote.RegenerateToken();
            await ExpectAsync(client, QueuePage, HttpStatusCode.Unauthorized);
        });

    private static void AssertFields(JsonElement value, params string[] fields) =>
        Assert.Equal(fields.Order(), value.EnumerateObject().Select(property => property.Name).Order());

    private static void Authorize(AppServices app, HttpClient client) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.WebRemote.Token);

    private static async Task ExpectAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path);
        Assert.True(response.StatusCode == status, $"{path} expected {(int)status} but got {(int)response.StatusCode}.");
    }

    private static async Task WithHostAsync(Func<AppServices, HttpClient, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-remote-contract", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        try
        {
            await WebRemoteIntegrationTests.ConfigureFakeToolsAsync(paths);
            using var app = AppServices.Create(paths, deferWorkStart: true);
            try
            {
                app.Queue.SetPaused(true);
                app.Settings.Current.WebRemoteBindAddress = "127.0.0.1";
                app.Settings.Current.WebRemotePort = WebRemoteIntegrationTests.FreeLoopbackPort();
                app.Settings.Current.EnableWebRemote = true;
                await app.WebRemote.ReconcileAsync();
                Assert.True(app.WebRemote.IsRunning, app.WebRemote.LastError);
                using var client = new HttpClient { BaseAddress = new Uri(app.WebRemote.Address!), Timeout = TimeSpan.FromSeconds(15) };
                await test(app, client);
            }
            finally { await app.ShutdownAsync(); }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
