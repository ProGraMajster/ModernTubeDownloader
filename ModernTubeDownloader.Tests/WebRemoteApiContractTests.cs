using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteApiContractTests
{
    private const string Versions = "X-MTD-API-Versions";
    private const string Capabilities = "/api/v1/capabilities";
    private const string Status = "/api/v1/status";
    private const string QueuePage = "/api/v1/queue/page?page=0";
    private const string LivePage = "/api/v1/live/page?page=0";
    private static readonly string[] Protected = [Capabilities, Status, QueuePage, LivePage];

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
