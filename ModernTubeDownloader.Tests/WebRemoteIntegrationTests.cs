using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Views;
using ModernTubeDownloader.WebRemote;
using QRCoder;
using SkiaSharp;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteIntegrationTests
{
    [Theory]
    [InlineData(false, "720", PreferredVideoContainer.Mp4)]
    [InlineData(true, "1080", PreferredVideoContainer.Mkv)]
    public async Task EquivalentDesktopBatchAndRemoteInputsPrepareTheSameMediaJob(
        bool modern, string quality, PreferredVideoContainer container)
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-admission-parity", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        await ConfigureFakeToolsAsync(paths);
        using var services = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            const string url = "https://www.youtube.com/watch?v=admission-parity";
            var settings = services.Settings.Current;
            settings.EnableWebRemote = true;
            settings.WebRemoteBindAddress = "127.0.0.1";
            settings.WebRemotePort = FreeLoopbackPort();
            settings.FinalOutputDirectory = Path.Combine(root, "output");
            settings.SubtitleDefaults = new() { Enabled = true, Languages = ["en"] };
            await services.Settings.SaveAsync();
            await services.Tools.Initialization;

            DownloadQueueItem desktop;
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Initialize();
                var view = new DownloadsView(services, useDashboard: modern);
                host.Show(view, 1280, 900);
#pragma warning disable xUnit1031 // Keep the presentation fixture on its owning thread.
                view.AcceptExternalRequestAsync(new(url, AutoAnalyze: true, AutoQueue: true,
                    RequestedQualityPresetId: quality, RequestedContainer: container)).GetAwaiter().GetResult();
#pragma warning restore xUnit1031
                desktop = Assert.Single(services.Queue.Snapshot());
            }
            Assert.True(services.Queue.Remove(desktop.Id));

            var session = await services.Batch.ImportTextAsync(url, quality, container);
            await services.Batch.SetDestinationAsync(session, settings.FinalOutputDirectory, "admission", false);
            await services.Batch.StartAsync(session);
            var entry = Assert.Single(session.Snapshot());
            Assert.Equal(0, await services.Batch.AddReadyAsync(session, new HashSet<Guid>()));
            Assert.Equal(1, await services.Batch.AddReadyAsync(session, new HashSet<Guid> { entry.Id }));
            var batch = Assert.Single(services.Queue.Snapshot());
            Assert.Equal(entry.Id, batch.Id);
            Assert.Equal(settings.FinalOutputDirectory, batch.OutputDirectory);
            Assert.True(services.Queue.Remove(batch.Id));

            await WaitUntilAsync(() => services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{settings.WebRemotePort}/") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);
            using var response = await client.PostAsJsonAsync("/api/queue/add", new
            {
                url, quality, container = container.ToString(), rangeMode = "full", useSubtitleDefaults = true
            });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var remote = Assert.Single(services.Queue.Snapshot());

            Assert.Equal(quality, desktop.QualityPresetId);
            Assert.Equal(container, desktop.PreferredVideoContainer);
            Assert.Equal(["en"], desktop.SubtitleOptions.Languages);
            Assert.Equal(EffectiveMedia(desktop), EffectiveMedia(batch));
            Assert.Equal(EffectiveMedia(desktop), EffectiveMedia(remote));
            await services.Queue.SaveAsync();
            var durable = new QueuePersistenceService(paths, new NullAppLogger());
            Assert.Equal(remote.Id, Assert.Single(await durable.LoadAsync()).Id);
        }
        finally
        {
            try { await services.ShutdownAsync(); }
            finally
            {
                services.Dispose();
                Directory.Delete(root, true);
            }
        }

        static string EffectiveMedia(DownloadQueueItem item) => JsonSerializer.Serialize(new
        {
            item.VideoId, item.SourceUrl, item.Title, item.DurationSeconds, item.QualityPresetId,
            item.PreferredVideoContainer, item.SelectedFormats, item.RequestedRange, item.SubtitleOptions,
            item.SponsorBlockOptions
        });
    }

    [Fact]
    public async Task RemotePresetsAndPriorityUseGuardedCanonicalStateAndLivePaging()
    {
        var root = Path.Combine(Path.GetTempPath(), "mtd-remote-workflows", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        await ConfigureFakeToolsAsync(paths);
        using var services = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            services.Queue.SetPaused(true);
            services.Settings.Current.EnableWebRemote = true;
            services.Settings.Current.WebRemoteBindAddress = "127.0.0.1";
            services.Settings.Current.WebRemotePort = FreeLoopbackPort();
            services.Settings.Current.FinalOutputDirectory = Path.Combine(root, "output");
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{services.Settings.Current.WebRemotePort}/") };
            var id = Guid.NewGuid();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/queue/presets")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"/api/queue/{id}/priority", new { priority = "High" })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/live/page?page=0")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);

            foreach (var option in new[] { "--no-exec", "--no-mark-watched", "--mark-watched", "--exec",
                         "--impersonate chrome-152:windows-10", "--list-impersonate-targets",
                         "--xff never", "--geo-verification-proxy http://127.0.0.1:8123" })
            {
                using var denied = await client.PostAsJsonAsync("/api/expert/run", new { arguments = option + " --simulate" });
                Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            }
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            var directory = Path.Combine(root, "named");
            var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b[height<=720]/b", "+res", Remux: YtDlpMediaContainer.Mkv);
            var preset = await services.DownloadPresets.SaveAsync(null, "Synthetic videos", new("480", PreferredVideoContainer.Mkv,
                StoreMetadata: true, IncludeThumbnail: false, Directory: directory, Media: intent));
            var local = await services.DownloadPresets.SaveAsync(null, "Desktop comments",
                new(Media: new(Output: new(Metadata: true) { Comments = true, CommentOptions = new(YtDlpCommentOrder.Top, 25, 2) })));
            using (var blocked = await client.PostAsJsonAsync("/api/queue/add", new
                   { url = "https://www.youtube.com/watch?v=mtd3o000001", presetId = local.Id, rangeMode = "full" }))
                Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Empty(services.Queue.Snapshot());
            using (var list = JsonDocument.Parse(await client.GetStringAsync("/api/queue/presets")))
            {
                var row = Assert.Single(list.RootElement.EnumerateArray());
                Assert.Equal(preset.Id, row.GetProperty("id").GetGuid());
                Assert.Equal(new[] { "id", "name" }, row.EnumerateObject().Select(member => member.Name).Order().ToArray());
            }
            using (var wrongSource = await client.PostAsJsonAsync("/api/queue/add", new
                   { url = "https://example.test/a", presetId = preset.Id, rangeMode = "full" }))
                Assert.Equal(HttpStatusCode.BadRequest, wrongSource.StatusCode);
            await services.Tools.Initialization;
            using (var request = await client.PostAsJsonAsync("/api/queue/add", new
                   { url = "https://www.youtube.com/watch?v=fixture-preset", presetId = preset.Id, rangeMode = "full", quality = "720" }))
                Assert.True(request.IsSuccessStatusCode, await request.Content.ReadAsStringAsync());
            var job = Assert.Single(services.Queue.Snapshot());
            Assert.Equal("720", job.QualityPresetId);
            Assert.Equal(PreferredVideoContainer.Mkv, job.PreferredVideoContainer);
            Assert.Equal(directory, job.OutputDirectory);
            Assert.True(job.OutputOptions?.StoreMetadata);
            Assert.False(job.OutputOptions?.IncludeThumbnail);
            var snapshot = YtDlpJobOptions.Read(job, services.Settings.Current.LegacyArguments);
            Assert.Equal(intent, snapshot?.Media);
            Assert.Equal(YtDlpConfigurationLevel.Preset, snapshot?.MediaProvenance);
            var route = $"/api/queue/{job.Id}/priority";
            using (var foreign = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(new { priority = "High" }) })
            {
                foreign.Headers.TryAddWithoutValidation("Origin", "https://attacker.example");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreign)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(route, new { priority = "9" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(route, new { priority = "High" })).StatusCode);
            Assert.True(services.Queue.IsPaused);
            var durable = new QueuePersistenceService(paths, new NullAppLogger());
            Assert.Equal(DownloadPriority.High, Assert.Single(await durable.LoadAsync()).Priority);
            using (var queue = JsonDocument.Parse(await client.GetStringAsync("/api/queue/page?page=0")))
                Assert.Equal("High", queue.RootElement.GetProperty("items")[0].GetProperty("priority").GetString());
            services.Queue.Update(job.Id, item => item.Status = DownloadStatus.Waiting);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(route, new { priority = "Low" })).StatusCode);
            Assert.Equal(DownloadPriority.High, services.Queue.Find(job.Id)?.Priority);
            await services.DownloadPresets.RemoveAsync(preset.Id);
            Assert.Equal(directory, services.Queue.Find(job.Id)?.OutputDirectory);
            Assert.Equal(intent, YtDlpJobOptions.Read(services.Queue.Find(job.Id)!, services.Settings.Current.LegacyArguments)?.Media);

            for (var index = 0; index < 35; index++)
                services.Live.Add($"https://www.youtube.com/live/scheduled-{index}", new VideoMetadata { Title = $"Fixture session {index}", LiveStatus = "is_upcoming" },
                    "720", LiveStartPolicy.FromNow, waiting: true);
            using (var first = JsonDocument.Parse(await client.GetStringAsync("/api/live/page?page=0&status=scheduled&q=fixture")))
            {
                Assert.Equal(35, first.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(30, first.RootElement.GetProperty("items").GetArrayLength());
            }
            using (var last = JsonDocument.Parse(await client.GetStringAsync("/api/live/page?page=1&status=scheduled&q=fixture")))
                Assert.Equal(5, last.RootElement.GetProperty("items").GetArrayLength());
            using (var none = JsonDocument.Parse(await client.GetStringAsync("/api/live/page?page=0&status=active&q=fixture")))
                Assert.Equal(0, none.RootElement.GetProperty("total").GetInt32());
        }
        finally
        {
            await services.ShutdownAsync();
            services.Dispose();
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("Could not copy Chrome cookie database", "cookie-database-locked")]
    [InlineData("Failed to decrypt with DPAPI", "cookie-unavailable")]
    [InlineData("Could not find browser profile", "cookie-profile-unavailable")]
    [InlineData("Generic extraction failure", "analysis-failed")]
    public void AddErrorCode_ExposesOnlyStableSafeCookieDiagnostics(string diagnostic, string expected)
    {
        var result = new ProcessRunResult(1, [], [diagnostic], TimeSpan.Zero);
        Assert.Equal(expected, WebRemoteHost.AddErrorCode(new ExternalProcessException("yt-dlp failed", result)));
    }

    [Fact]
    public void AddressOnlyQr_IsGeneratedLocallyWithoutToken()
    {
        const string address = "http://192.168.1.50:18765/";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(address, QRCodeGenerator.ECCLevel.Q);
        using var qr = new PngByteQRCode(data);
        using var bitmap = SKBitmap.Decode(qr.GetGraphic(5));
        Assert.NotNull(bitmap);
        Assert.True(bitmap.Width > 100);
    }

    [Fact]
    public async Task LiveApi_IsSeparateSafeAndUsesCentralSessionActions()
    {
        var paths = AppPaths.Create(Path.Combine(Path.GetTempPath(), "MTD.LiveRemote.Tests", Guid.NewGuid().ToString("N")));
        await ConfigureFakeToolsAsync(paths);
        using var services = AppServices.Create(paths);
        try
        {
            services.Queue.SetPaused(true);
            services.Settings.Current.EnableWebRemote = true;
            services.Settings.Current.WebRemoteBindAddress = "127.0.0.1";
            services.Settings.Current.WebRemotePort = FreeLoopbackPort();
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{services.Settings.Current.WebRemotePort}/") };
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/live")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/live/analyze", new { url = "https://www.youtube.com/live/upcoming" })).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);
            using (var foreign = new HttpRequestMessage(HttpMethod.Get, "/api/live"))
            {
                foreign.Headers.TryAddWithoutValidation("Origin", "https://attacker.example");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreign)).StatusCode);
            }
            var waitingLive = services.Live.Add("https://www.youtube.com/live/upcoming", null,
                "720", LiveStartPolicy.FromNow, waiting: true);
            using (var liveQueue = JsonDocument.Parse(await client.GetStringAsync("/api/queue")))
                Assert.DoesNotContain(liveQueue.RootElement.EnumerateArray(),
                    row => row.GetProperty("id").GetGuid() == waitingLive.Id);
            using (var liveSessions = JsonDocument.Parse(await client.GetStringAsync("/api/live")))
            {
                var row = Assert.Single(liveSessions.RootElement.EnumerateArray());
                Assert.Equal("WaitingForLive", row.GetProperty("state").GetString());
                Assert.Equal(waitingLive.Id, row.GetProperty("id").GetGuid());
                foreach (var forbidden in new[] { "workspacePath", "sourceUrl", "rawMetadataJson", "manifestUrl", "cookieFilePath", "rawArguments" })
                    Assert.False(row.TryGetProperty(forbidden, out _));
            }
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/queue/{waitingLive.Id}/cancel", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/live/{waitingLive.Id}/cancel", null)).StatusCode);
            Assert.Equal(LiveSessionState.Cancelled, services.Live.Find(waitingLive.Id)!.State);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/live/{Guid.NewGuid()}/stop", null)).StatusCode);
            using (var analysis = await client.PostAsJsonAsync("/api/live/analyze", new { url = "https://www.youtube.com/live/upcoming" }))
            {
                Assert.Equal(HttpStatusCode.OK, analysis.StatusCode);
                Assert.DoesNotContain("formats", await analysis.Content.ReadAsStringAsync());
            }

            Assert.Empty(services.Queue.Snapshot());
        }
        finally { await services.ShutdownAsync(); }
    }

    [Fact]
    public async Task OptInAuthQueueActionsValidationAndShutdown_WorkOverHttp()
    {
        var root = Path.Combine(Path.GetTempPath(), "ModernTubeDownloader.Tests", Guid.NewGuid().ToString("N"));
        var paths = AppPaths.Create(root);
        AppServices? services = null;
        try
        {
            await ConfigureFakeToolsAsync(paths);
            services = AppServices.Create(paths);
            Assert.False(services.WebRemote.IsRunning);
            var port = int.TryParse(Environment.GetEnvironmentVariable("MTD_WEB_REMOTE_VISUAL_PORT"), out var visualPort)
                ? visualPort : FreeLoopbackPort();
            services.Queue.SetPaused(true);
            services.Settings.Current.WebRemoteBindAddress = "127.0.0.1";
            services.Settings.Current.WebRemotePort = port;
            services.Settings.Current.EnableWebRemote = true;
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            if (int.TryParse(Environment.GetEnvironmentVariable("MTD_WEB_REMOTE_VISUAL_HOLD_MS"), out var holdMilliseconds))
                await Task.Delay(Math.Clamp(holdMilliseconds, 0, 120000));

            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(15) };
            var shell = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
            var html = await shell.Content.ReadAsStringAsync();
            Assert.DoesNotContain(services.WebRemote.Token, html);
            Assert.Contains("<details id=\"completedSection\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<details id=\"completedSection\" open", html, StringComparison.Ordinal);
            Assert.Contains("<label class=\"optionToggle\"><input id=\"useSubtitleDefaults\" type=\"checkbox\">", html, StringComparison.Ordinal);
            Assert.Contains("<label class=\"optionToggle\"><input id=\"useSponsorBlockDefaults\" type=\"checkbox\">", html, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"from\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"to\"", html, StringComparison.Ordinal);
            foreach (var bound in new[] { "from", "to" })
                foreach (var unit in new[] { "Hours", "Minutes", "Seconds" })
                    Assert.Contains($"id=\"{bound}{unit}\" type=\"text\" inputmode=\"numeric\"", html, StringComparison.Ordinal);
            Assert.True(html.IndexOf("/time-input.js", StringComparison.Ordinal) < html.IndexOf("/app.js", StringComparison.Ordinal));
            var timeScript = await client.GetAsync("/time-input.js");
            Assert.Equal(HttpStatusCode.OK, timeScript.StatusCode);
            Assert.Equal("text/javascript", timeScript.Content.Headers.ContentType?.MediaType);
            Assert.Contains("MTDTimeInput", await timeScript.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            var timeCss = await client.GetStringAsync("/time-input.css");
            Assert.Contains("grid-template-columns:repeat(3,minmax(0,1fr))", timeCss, StringComparison.Ordinal);
            Assert.Contains("font-size:16px;min-height:48px", timeCss, StringComparison.Ordinal);
            var queueCss = await client.GetStringAsync("/remote-queue.css");
            Assert.Contains(".optionToggle input[type=checkbox]{width:18px;height:18px;min-height:18px;flex:0 0 18px", queueCss, StringComparison.Ordinal);
            using (var mode = JsonDocument.Parse(await client.GetStringAsync("/api/auth-mode")))
                Assert.True(mode.RootElement.GetProperty("authenticationRequired").GetBoolean());
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/queue/page?page=0")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            var oldToken = services.WebRemote.Token;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/status")).StatusCode);
            using (var disabled = JsonDocument.Parse(await client.GetStringAsync("/api/status")))
                Assert.Equal(JsonValueKind.Null, disabled.RootElement.GetProperty("readiness").ValueKind);
            services.Settings.Current.WebRemoteShareReadiness = true;
            await services.Settings.SaveAsync();
            await services.Tools.Initialization;
            using (var enabled = JsonDocument.Parse(await client.GetStringAsync("/api/status")))
            {
                var readiness = enabled.RootElement.GetProperty("readiness");
                Assert.Equal(new[] { "active", "deno", "engine", "ffmpeg", "queueBlock", "storageBlocked", "ytDlp" },
                    readiness.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
                Assert.Equal("paused", readiness.GetProperty("queueBlock").GetString());
                Assert.True(readiness.GetProperty("ytDlp").GetBoolean());
                Assert.False(readiness.GetProperty("storageBlocked").GetBoolean());
                Assert.DoesNotContain(paths.RootDirectory, enabled.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
            }
            client.DefaultRequestHeaders.Authorization = null;
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
            using (var foreignOrigin = new HttpRequestMessage(HttpMethod.Get, "/api/status"))
            {
                foreignOrigin.Headers.TryAddWithoutValidation("Origin", "http://attacker.example");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreignOrigin)).StatusCode);
            }
            using (var foreignHost = new HttpRequestMessage(HttpMethod.Get, "/api/status"))
            {
                foreignHost.Headers.Host = "attacker.example";
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreignHost)).StatusCode);
            }
            services.WebRemote.RegenerateToken();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/queue")).StatusCode);

            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", Add("file:///secret"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", Add("http://127.0.0.1/secret"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", Add("https://www.youtube.com/watch?v=test", quality: "raw-yt-dlp"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", Add("https://www.youtube.com/watch?v=test", container: "Exe"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", Add("https://www.youtube.com/watch?v=test", rangeMode: "custom", from: "00:10:00", to: "00:05:00"))).StatusCode);
            using (var oversized = new StringContent(new string('x', 10000), System.Text.Encoding.UTF8, "application/json"))
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync("/api/queue/add", oversized)).StatusCode);

            await services.Tools.Initialization;
            var remoteLive = await client.PostAsJsonAsync("/api/queue/add",
                Add("https://www.youtube.com/live/active"));
            Assert.Equal(HttpStatusCode.BadRequest, remoteLive.StatusCode);
            Assert.Contains("live-open-in-app", await remoteLive.Content.ReadAsStringAsync());
            Assert.Empty(services.Queue.Snapshot());
            var added = await client.PostAsJsonAsync("/api/queue/add", Add("https://www.youtube.com/watch?v=remote-test", rangeMode: "custom", from: "00:00:02", to: "00:00:10"));
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
            var item = Assert.Single(services.Queue.Snapshot());
            Assert.Equal(new MediaTimeRange(MediaRangeMode.Custom, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)), item.RequestedRange);
            services.Settings.Current.SubtitleDefaults = new SubtitleOptions { Enabled = true, Languages = ["en"] };
            services.Settings.Current.SponsorBlockDefaults = new SponsorBlockOptions { Mode = SponsorBlockMode.Mark, Categories = ["intro"] };
            var cookieFile = Path.Combine(paths.RootDirectory, "test cookies.txt");
            await File.WriteAllTextAsync(cookieFile, "# Netscape HTTP Cookie File\n");
            services.Settings.Current.UseCookieFile = true;
            services.Settings.Current.CookieFilePath = cookieFile;
            await services.Settings.SaveAsync();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/queue/add", new
            {
                url = "https://www.youtube.com/watch?v=remote-test&id=range-conflict",
                quality = "best", container = "Auto", rangeMode = "custom", from = "00:00:02", to = "00:00:10",
                useSubtitleDefaults = true, useSponsorBlockDefaults = true
            })).StatusCode);
            var unsupportedMark = await client.PostAsJsonAsync("/api/queue/add", new
            {
                url = "https://www.youtube.com/watch?v=remote-test&id=enhancement-defaults",
                quality = "best", container = "Auto", rangeMode = "full",
                useSubtitleDefaults = true, useSponsorBlockDefaults = true
            });
            Assert.Equal(HttpStatusCode.BadRequest, unsupportedMark.StatusCode);
            Assert.Contains("sponsorblock-mark-requires-mkv", await unsupportedMark.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/queue/add", new
            {
                url = "https://www.youtube.com/watch?v=remote-test&id=enhancement-defaults",
                quality = "best", container = "Mkv", rangeMode = "full",
                useSubtitleDefaults = true, useSponsorBlockDefaults = true
            })).StatusCode);
            var enhanced = Assert.Single(services.Queue.Snapshot(), value => value.VideoId == "enhancement-defaults");
            Assert.True(enhanced.SubtitleOptions.Enabled);
            Assert.Equal(["en"], enhanced.SubtitleOptions.Languages);
            Assert.Equal(SponsorBlockMode.Mark, enhanced.SponsorBlockOptions.Mode);
            using (var queueResponse = JsonDocument.Parse(await client.GetStringAsync("/api/queue")))
            {
                var json = queueResponse.RootElement.GetRawText();
                Assert.DoesNotContain(cookieFile, json);
                Assert.DoesNotContain("cookieFilePath", json, StringComparison.OrdinalIgnoreCase);
                var row = queueResponse.RootElement.EnumerateArray().Single(value => value.GetProperty("id").GetGuid() == item.Id);
                Assert.Equal(services.Localization[$"Status.{item.Status}"], row.GetProperty("statusText").GetString());
                Assert.Equal(services.Localization["Quality.best"], row.GetProperty("quality").GetString());
            }
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/queue/{enhanced.Id}")).StatusCode);
            services.Settings.Current.SubtitleDefaults = new SubtitleOptions();
            services.Settings.Current.SponsorBlockDefaults = new SponsorBlockOptions { Mode = SponsorBlockMode.Remove, Categories = ["intro"] };
            var removeResult = await client.PostAsJsonAsync("/api/queue/add", new
            {
                url = "https://www.youtube.com/watch?v=remote-test&id=remove-warning",
                quality = "best", container = "Mp4", rangeMode = "full",
                useSubtitleDefaults = false, useSponsorBlockDefaults = true
            });
            Assert.Equal(HttpStatusCode.OK, removeResult.StatusCode);
            Assert.Contains("sponsorblock-remove-experimental", await removeResult.Content.ReadAsStringAsync());
            var removeItem = Assert.Single(services.Queue.Snapshot(), value => value.VideoId == "remove-warning");
            Assert.Equal(SponsorBlockMode.Remove, removeItem.SponsorBlockOptions.Mode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/queue/{removeItem.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/queue/resume", null)).StatusCode);
            Assert.False(services.Queue.IsPaused);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/queue/pause", null)).StatusCode);
            Assert.True(services.Queue.IsPaused);

            var failed = new DownloadQueueItem { VideoId = "failed", Title = "Failed", SourceUrl = "https://www.youtube.com/watch?v=failed", Status = DownloadStatus.Failed, FailureMessageKey = "Error.Download.Network" };
            services.Queue.Add(failed);
            using (var queueResponse = JsonDocument.Parse(await client.GetStringAsync("/api/queue")))
            {
                var row = queueResponse.RootElement.EnumerateArray().Single(value => value.GetProperty("id").GetGuid() == failed.Id);
                Assert.Equal(services.Localization["Error.Download.Network"], row.GetProperty("error").GetString());
            }
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/queue/{failed.Id}/retry", null)).StatusCode);
            Assert.Equal(DownloadStatus.Queued, services.Queue.Find(failed.Id)?.Status);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/queue/{failed.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/queue/{Guid.NewGuid()}/cancel", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/queue/{item.Id}/down", null)).StatusCode); // A single item cannot move.

            var sample = Enumerable.Range(0, 65).Select(index => new DownloadQueueItem
            {
                VideoId = $"page-{index}", Title = $"Needle {index}",
                Status = index % 2 == 0 ? DownloadStatus.Failed : DownloadStatus.Queued
            }).ToArray();
            Assert.Equal(65, services.Queue.AddRangeSkippingDuplicates(sample).Added);
            using (var first = JsonDocument.Parse(await client.GetStringAsync("/api/queue/page?page=0&status=failed&q=needle")))
            using (var second = JsonDocument.Parse(await client.GetStringAsync("/api/queue/page?page=1&status=failed&q=needle")))
            {
                Assert.Equal(33, first.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(30, first.RootElement.GetProperty("items").GetArrayLength());
                var tail = second.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(3, tail.Length);
                Assert.Equal(sample[60].Id, tail[0].GetProperty("id").GetGuid());
                Assert.Equal(62, tail[0].GetProperty("position").GetInt32());
                Assert.Equal("Failed", tail[0].GetProperty("status").GetString());
                Assert.False(tail[0].TryGetProperty("sourceUrl", out _));
                Assert.False(tail[0].TryGetProperty("finalFile", out _));
            }
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/queue/page?page=-1")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/queue/page?page=0&status=unrecognized")).StatusCode);
            using (var foreignPage = new HttpRequestMessage(HttpMethod.Get, "/api/queue/page?page=0"))
            {
                foreignPage.Headers.TryAddWithoutValidation("Origin", "http://untrusted.example");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreignPage)).StatusCode);
            }

            services.Settings.Current.WebRemoteRequireAuthentication = false;
            await services.Settings.SaveAsync();
            // Save notifies the serialized listener lifecycle. A pending policy
            // change deliberately refuses requests until old sessions are gone.
            await WaitUntilAsync(() => services.WebRemote.IsRunning && !services.WebRemote.IsPairingRequired,
                TimeSpan.FromSeconds(10));
            client.DefaultRequestHeaders.Authorization = null;
            using (var mode = JsonDocument.Parse(await client.GetStringAsync("/api/auth-mode")))
                Assert.False(mode.RootElement.GetProperty("authenticationRequired").GetBoolean());
            using (var status = JsonDocument.Parse(await client.GetStringAsync("/api/status")))
            {
                Assert.False(status.RootElement.GetProperty("authenticationRequired").GetBoolean());
                Assert.True(status.RootElement.TryGetProperty("remainingAdmissionSeconds", out _));
            }
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/queue")).StatusCode);
            using (var foreignOriginWithoutAuth = new HttpRequestMessage(HttpMethod.Get, "/api/status"))
            {
                foreignOriginWithoutAuth.Headers.TryAddWithoutValidation("Origin", "http://attacker.example");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreignOriginWithoutAuth)).StatusCode);
            }
            using (var foreignHostWithoutAuth = new HttpRequestMessage(HttpMethod.Get, "/api/status"))
            {
                foreignHostWithoutAuth.Headers.Host = "attacker.example";
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreignHostWithoutAuth)).StatusCode);
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("MTD_WEB_REMOTE_NO_AUTH_VISUAL_HOLD_MS"), out var noAuthHoldMilliseconds))
            {
                services.Queue.Add(new DownloadQueueItem { VideoId = "completed-visual", Title = "Completed sample", Status = DownloadStatus.Completed });
                await Task.Delay(Math.Clamp(noAuthHoldMilliseconds, 0, 120000));
            }
            services.Settings.Current.WebRemoteRequireAuthentication = true;
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => services.WebRemote.IsPairingRequired &&
                services.WebRemote.Pairing.Snapshot.Code is not null, TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/status")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", services.WebRemote.Token);

            HttpStatusCode limited = HttpStatusCode.OK;
            for (var attempt = 0; attempt < 25; attempt++)
                limited = (await client.PostAsync("/api/queue/pause", null)).StatusCode;
            Assert.Equal(HttpStatusCode.TooManyRequests, limited);

            services.Settings.Current.EnableWebRemote = false;
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => !services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            services.Settings.Current.EnableWebRemote = true;
            await services.Settings.SaveAsync();
            await WaitUntilAsync(() => services.WebRemote.IsRunning, TimeSpan.FromSeconds(10));
            await services.ShutdownAsync();
            Assert.False(services.WebRemote.IsRunning);
        }
        finally
        {
            if (services is not null)
            {
                await services.ShutdownAsync();
                services.Dispose();
            }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static object Add(string url, string quality = "best", string container = "Auto", string rangeMode = "full", string? from = null, string? to = null)
        => new { url, quality, container, rangeMode, from, to };

    internal static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(50);
        Assert.True(condition());
    }

    internal static async Task ConfigureFakeToolsAsync(AppPaths paths)
    {
        paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        settings.Current.UseCustomYtDlp = true;
        settings.Current.CustomYtDlpPath = CoreTests.FakeToolPath();
        settings.Current.UseCustomFfmpeg = true;
        settings.Current.CustomFfmpegPath = CoreTests.FakeToolPath();
        settings.Current.CustomFfprobePath = CoreTests.FakeToolPath();
        var denoDirectory = Path.Combine(paths.RootDirectory, "custom-deno");
        Directory.CreateDirectory(denoDirectory);
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "ModernTubeDownloader.FakeTool*"))
            File.Copy(source, Path.Combine(denoDirectory, Path.GetFileName(source)), true);
        var denoPath = Path.Combine(denoDirectory, "deno.exe");
        File.Copy(CoreTests.FakeToolPath(), denoPath, true);
        settings.Current.UseCustomDeno = true;
        settings.Current.CustomDenoPath = denoPath;
        await settings.SaveAsync();
    }
}
