using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3UEntryTests
{
    private const string M = "http://127.0.0.1:8123", G = "http://127.0.0.1:8124";
    private static readonly YtDlpNetworkIntent Both = new(YtDlpProxyMode.Explicit, M, WithoutCredentials: true)
        { VerificationProxy = G, DisableAutomaticXff = true };

    [Theory]
    [InlineData("--add-header X-Forwarded-For:canary")]
    [InlineData("--add-headers=yTdL-ReQuEsT-proxy:canary")]
    [InlineData("--add-header=\" X-forwarded-FOR :canary\"")]
    [InlineData("--add-headers A:B --add-header Ytdl-Request-Proxy:canary")]
    [InlineData("--add-header Ytdl-Request-Proxy:canary --add-headers A:B")]
    public void NoUserRoutingHeaders(string raw)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(raw));
        Assert.DoesNotContain("canary", exception.Message);
        Assert.ThrowsAny<ArgumentException>(() => YtDlpInvocationComposer.Compose([], raw, [], "http://127.0.0.1/clip"));
        Assert.ThrowsAny<ArgumentException>(() => YtDlpExpertService.Prepare(raw + " --simulate -- http://127.0.0.1/clip"));
    }

    [Fact]
    public void DiscoveryStopsAtLocalVodBoundary()
    {
        const string video = "https://example.invalid/video";
        foreach (var url in new[] { "https://youtu.be/01234567890", video + ".m3u8", video + ".mpd",
            "https://example.invalid/playlist", "ytsearch:test", "https://u@example.invalid/video" })
            Assert.Throws<ArgumentException>(() => LocalRouteApproval.AnalysisSource(url, ""));
        Assert.Throws<ArgumentException>(() => LocalRouteApproval.AnalysisSource(video, "--ignore-errors"));
        foreach (var kind in new[] { "playlist", "multi_video", "url_transparent", "url" })
            Assert.Throws<ArgumentException>(() => LocalRouteApproval.CheckDiscovery(new()
                { WebpageUrl = video, Id = "single", MediaType = kind, Formats = [new()] }, video));
        foreach (var status in new[] { "is_live", "is_upcoming", "post_live" })
            Assert.Throws<ArgumentException>(() => LocalRouteApproval.CheckDiscovery(new()
                { WebpageUrl = video, Id = "single", LiveStatus = status, Formats = [new()] }, video));
        var m = Both with { VerificationProxy = null, DisableAutomaticXff = false, ReviewMainOnly = true };
        Assert.True(YtDlpNetworkPolicy.Freeze(m)!.RequiresRouteReview);
        var job = DownloadPreparation.PrepareVideo(new() { Id = "single", Title = "single", WebpageUrl = video },
            QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: new(YtDlpFormatMode.Native, "b", Workflow: new(Network: m)), hasExplicitMedia: true, localDownloads: true);
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, new("", Guid.Empty));
        var reviewed = YtDlpJobOptions.Read(job, new("", Guid.Empty))!;
        Assert.Equal(15, reviewed.SchemaVersion);
        Assert.Equal(m, reviewed.Media!.Workflow!.Network);
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(m with { WithoutCredentials = false }));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(m with { VerificationProxy = G }));
    }

    [Fact]
    public void OnlyLiteralHttpWithoutCredentials()
    {
        Assert.Equal(Both, YtDlpNetworkPolicy.Freeze(Both));
        Assert.True(YtDlpNetworkPolicy.IsHttpRoute("http://192.0.2.1:80"));
        foreach (var endpoint in new[] { "", M, " " + G, G + "\n", G + "\0", G + "/", G + "/x/..", G + "?x", G + "#",
                     G + "@canary", "http://user:canary@127.0.0.1:8", "http://user%3Acanary%40127.0.0.1:8",
                     "http://user%2540127.0.0.1:8", "http://@127.0.0.1:8", "http://127.0.0.1%2F:1", "http://127.1:8",
                     "http://127.0.0.1:0", "http://127.0.0.1:65536", "http://127.0.0.1:01", "http://127.0.0.1",
                     "http://[::1]:80", "http://0.0.0.0:80", "http://localhost:80", "https://127.0.0.1:80",
                     "socks5://127.0.0.1:80", "http://2130706433:80", "http://127.0.0.1:8\t", new string('x', 257) })
        {
            var error = Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(Both with { VerificationProxy = endpoint }));
            Assert.DoesNotContain("canary", error.Message);
        }
        foreach (var route in new[] { Both with { Proxy = YtDlpProxyMode.Direct, ProxyEndpoint = null },
                     Both with { Proxy = YtDlpProxyMode.Inherit, ProxyEndpoint = null }, Both with { WithoutCredentials = false },
                     Both with { SourceAddress = "127.0.0.1" }, Both with { IpFamily = YtDlpIpFamily.IPv4 },
                     Both with { IpFamily = YtDlpIpFamily.IPv6 }, Both with { AcceptLanguage = "en" },
                     Both with { ExtractorRetries = 1 }, Both with { SocketTimeout = 121 } })
            Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Freeze(route));
        Assert.Throws<ArgumentException>(() => YtDlpNetworkPolicy.Arguments(Both, YtDlpOperation.Subtitles));
        foreach (var raw in new[] { "--xff=default --no-geo-bypass", "--geo-bypass-country=DE --xff never",
                     "--xff=never --xff=default", "--geo-verification-proxy=" + G + " --geo-verification-proxy " + M })
            Assert.True(CommandLineArgumentTokenizer.UsesMediaOptions(raw, workflow: new(Network: Both)));
    }

    [Fact]
    public async Task LocalReviewCannotBeSavedImportedOrExportedAsAPreset()
    {
        await using var f = new OrganizerTests.Fixture();
        var library = new DownloadPresetLibrary(f.Paths);
        var file = Path.Combine(f.Paths.RootDirectory, "route-canary.json");
        var options = new DownloadPresetOptions(Media: new(Workflow: new(Network: Both)));
        var preset = new DownloadPreset(Guid.NewGuid(), "Review", 1, options);
        await Assert.ThrowsAsync<InvalidDataException>(() => library.SaveAsync(null, preset.Name, options));
        Assert.Empty(await library.ReadAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            DownloadPresetLibrary.WritePortableAsync(file, preset, CancellationToken.None));
        Assert.False(File.Exists(file));
        var input = new { preset.SchemaVersion, preset.Name, preset.Options };
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(input, JsonDefaults.Options));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            DownloadPresetLibrary.ReadPortableAsync(file, CancellationToken.None));
        Assert.DoesNotContain("8124", error.Message);
        Assert.Empty(await library.ReadAsync());
    }

    [Fact]
    public void DiscoveryTransportStateIsDroppedAndSourceIsBound()
    {
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Workflow: new(Network: Both));
        var source = new VideoMetadata
        {
            Id = "single", Title = "single", WebpageUrl = "http://127.0.0.1/video",
            RawJson = """{"http_headers":{"X-Forwarded-For":"canary"},"__x_forwarded_for_ip":"canary"}""",
            Formats = [new() { Id = "1", Extension = "mp4", VideoCodec = "h264", AudioCodec = "aac" }]
        };
        var item = DownloadPreparation.PrepareVideo(source, QualityPreset.Find("best"),
            PreferredVideoContainer.Auto, media: intent, hasExplicitMedia: true, localDownloads: true);
        Assert.Empty(item.RawMetadataJson);
        Assert.Null(item.SelectedFormats);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, new("", Guid.Empty));
        Assert.DoesNotContain("canary", JsonSerializer.Serialize(item, JsonDefaults.Options));
        item.SourceUrl = "http://127.0.0.1/other";
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("", Guid.Empty)));
        foreach (var address in new[] { "https://youtu.be/example", "https://127.0.0.1/a.mpd", "http://127.0.0.1/a.m3u8?q=1" })
            Assert.False(LocalRouteApproval.SupportsSource(address));
    }

    [Fact]
    public async Task ReopenRefusesChangesAndPreservesUnknownSnapshot()
    {
        await using var f = new OrganizerTests.Fixture();
        var store = new QueuePersistenceService(f.Paths, new NullAppLogger());
        var intent = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Workflow: new(Network: Both));
        var source = new VideoMetadata { Id = "single", Title = "single", WebpageUrl = "http://127.0.0.1/video" };
        DownloadQueueItem Prepare(bool local) => DownloadPreparation.PrepareVideo(source, QualityPreset.Find("best"),
            PreferredVideoContainer.Auto, media: intent, hasExplicitMedia: true, localDownloads: local);
        Assert.Throws<ArgumentException>(() => Prepare(false));
        var item = Prepare(true);
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, new("", Guid.Empty));
        await store.SaveAsync([item]);
        item = Assert.Single(await store.LoadAsync());
        var snapshot = YtDlpJobOptions.Read(item, new("", Guid.Empty))!;
        Assert.Equal(15, snapshot.SchemaVersion);
        Assert.Equal(Both, snapshot.Media?.Workflow?.Network);
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("--xff default", Guid.NewGuid())));
        var original = item.YtDlpOptionSnapshot!.Value;
        var proof = item.LocalRouteApproval;
        var downgrade = JsonNode.Parse(original.GetRawText())!;
        downgrade["schemaVersion"] = 6;
        var changed = JsonNode.Parse(original.GetRawText())!;
        changed["media"]!["workflow"]!["network"]!["verificationProxy"] = "http://127.0.0.1:8512";
        foreach (var modified in new[] { changed, downgrade })
        {
            item.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(modified);
            Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("", Guid.Empty)));
        }
        item.YtDlpOptionSnapshot = original;
        item.LocalRouteApproval = null;
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("", Guid.Empty)));
        item.LocalRouteApproval = proof;
        var future = JsonNode.Parse(original.GetRawText())!;
        future["schemaVersion"] = 16;
        future["future"] = new JsonObject { ["keep"] = 7 };
        item.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(future);
        await store.SaveAsync([item]);
        var loaded = Assert.Single(await store.LoadAsync());
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(loaded, new("", Guid.Empty)));
        await store.SaveAsync([loaded]);
        var saved = Assert.Single(await store.LoadAsync());
        Assert.True(JsonNode.DeepEquals(future, JsonNode.Parse(saved.YtDlpOptionSnapshot!.Value.GetRawText())));
    }

    [Fact]
    public void NoRouteOrReusedHeadersInPublicResults()
    {
        string[] args = [..YtDlpNetworkPolicy.Arguments(Both, YtDlpOperation.Vod), "--", "http://127.0.0.1/video"];
        var console = AsyncProcessRunner.RedactArguments([..args, "--proxy=" + M, "--geo-verification-proxy=" + G]);
        Assert.DoesNotContain("8123", console);
        Assert.DoesNotContain("8124", console);
        var emitted = new List<string>();
        var request = new ProcessRunRequest("test", args, StandardOutputLine: emitted.Add, StandardErrorLine: emitted.Add);
        Assert.Throws<ArgumentException>(() => LocalRouteOutput.Protect(request with { Arguments = ["--xff=default", ..args] }, Both));
        var safe = LocalRouteOutput.Protect(request, Both);
        safe.StandardOutputLine!("MTD_FILE|" + G);
        safe.StandardOutputLine("canary");
        Assert.Null(safe.StandardErrorLine);
        Assert.Empty(emitted);
        var failed = LocalRouteOutput.Filter(new(1, ["canary"], ["HTTP Error 403 " + G + " canary"], TimeSpan.Zero), Both, false);
        Assert.Equal("HTTP Error 403", failed.StandardErrorText);
        Assert.Empty(failed.StandardOutput);
        var info = JsonSerializer.Serialize(new { id = "1", http_headers = new { cookie = "canary" },
            __x_forwarded_for_ip = "canary", formats = new[] { new { format_id = "1", url = G, http_headers = new { x = "canary" } } } });
        var result = LocalRouteOutput.Filter(new(0, [info], ["canary"], TimeSpan.Zero), Both, true);
        Assert.Empty(result.StandardError);
        Assert.Equal("""{"id":"1","formats":[{"format_id":"1"}]}""", result.StandardOutputText);
        Assert.Throws<InvalidDataException>(() => LocalRouteOutput.Filter(new(0, [info.Replace("\"1\"", "\"" + M + "\"")], [], TimeSpan.Zero), Both, true));
    }

    [Fact]
    public void EachTranslationFormatsBothDestinations()
    {
        var text = new LocalizationService("en");
        Assert.Equal(16, text.AvailableLanguages.Count());
        foreach (var language in text.AvailableLanguages)
        {
            var raw = text.GetResources(language);
            foreach (var key in "AutoXff XffDefault XffNever Verification NoImportedCookies RouteConsent RouteNotice RouteScope RouteInvalid RouteJob RouteReview ForAddress Ordinary Earlier Session NoPreview AnalysisConsent".Split(' '))
            {
                var value = raw["Network." + key];
                Assert.False(string.IsNullOrWhiteSpace(value));
                Assert.Equal(value, string.Format(text.Culture, value, Array.Empty<object>()));
            }
            var summary = string.Format(text.Culture, raw["Network.RouteSummary"], M, G, "never");
            foreach (var value in new[] { M, G, "never" }) Assert.Contains(value, summary);
        }
    }

    [Theory]
    [InlineData("--xff never", true)]
    [InlineData("--geo-verification-proxy=http://127.0.0.1:8123", true)]
    [InlineData("--geo-bypass", true)]
    [InlineData("--no-geo-bypass", true)]
    [InlineData("--geo-bypass-country DE", true)]
    [InlineData("--geo-bypass-ip-block 192.0.2.0/24", true)]
    public void LegacyRoutingAndExpert(string raw, bool conflicts)
    {
        const string url = "http://127.0.0.1/probe.html";
        var argv = CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(raw);
        Assert.Equal(argv.Concat(["--", url]), YtDlpInvocationComposer.Compose([], raw, [], url));
        Assert.Equal(conflicts, CommandLineArgumentTokenizer.UsesMediaOptions(raw, workflow: new(Network: new(SocketTimeout: 4))));
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(raw + " --simulate -- " + url));
    }

    [Fact]
    public void OrdinaryProfileAndUnknownFutureSchema()
    {
        var route = new YtDlpNetworkIntent(YtDlpProxyMode.Explicit, "http://127.0.0.1:8123", WithoutCredentials: true);
        foreach (var op in new[] { YtDlpOperation.Metadata, YtDlpOperation.Vod, YtDlpOperation.Subtitles })
            Assert.Equal(["--proxy", route.ProxyEndpoint!, "--no-cookies", "--no-cookies-from-browser"],
                YtDlpNetworkPolicy.Arguments(route, op));
        var item = new DownloadQueueItem { MediaIntent = YtDlpMediaIntent.Default with { Workflow = new(Network: route) } };
        item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, new("", Guid.Empty));
        Assert.Equal(6, YtDlpJobOptions.Read(item, new("", Guid.Empty))!.SchemaVersion);
        var future = JsonNode.Parse(item.YtDlpOptionSnapshot.Value.GetRawText())!;
        future["schemaVersion"] = 16;
        future["future"] = true;
        item.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(future);
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("", Guid.Empty)));
        Assert.True(item.YtDlpOptionSnapshot.Value.GetProperty("future").GetBoolean());
    }
}
