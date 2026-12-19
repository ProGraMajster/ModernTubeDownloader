using System.Net;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;
using static ModernTubeDownloader.Tests.Stage3QServers;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3Q")]
    public async Task ConfigAndPortablePresetsCannotAuthorizeServers()
    {
        Directory.CreateDirectory(root);
        const string command = "--simulate -- " + Url;
        const string flag = "--sponsorblock-api " + A;
        var config = Path.Combine(root, "first.conf");
        foreach (var value in new[] { flag, $"--alias --server '{flag}'\n--server", "--sponsorblock-ap=" + A })
        {
            await File.WriteAllTextAsync(config, value);
            await Assert.ThrowsAnyAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, command, default));
        }
        var preset = Path.Combine(root, "preset.json");
        await File.WriteAllTextAsync(preset, JsonSerializer.Serialize(new
            { schemaVersion = 1, name = "Untrusted", options = new { localSponsor = Stage3QPolicyTests.Choice } }));
        await Assert.ThrowsAsync<JsonException>(() => DownloadPresetLibrary.ReadPortableAsync(preset, default));
        foreach (var source in new[] { "https://www.youtube.com/playlist?list=PLabc", "ytsearch10:Example", Url })
            Assert.DoesNotContain(YtDlpMetadataService.BuildArguments(source, null), arg => arg.Contains("sponsorblock"));
    }
}

[Trait("Fixture", "Stage3Q")]
public sealed class Stage3QPolicyTests
{
    [Fact]
    public void EveryActiveLanguageHasTheServerAndSharedPostprocessingFields()
    {
        var catalog = new Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("SponsorServer.", StringComparison.Ordinal))
            .Concat(["PostOptions.SponsorChapterName", "PostOptions.SponsorTitle", "PostOptions.NoSponsor", "PostOptions.FfmpegFailed"]).ToArray();
        Assert.Equal(24, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)));
        }
    }

    internal static readonly SponsorServer Server = new("A", A, Guid.NewGuid());
    internal static readonly SponsorSelection Choice = new(Server, true, true, false);
    internal static DownloadQueueItem Job(SponsorSelection? choice = null, YtDlpMediaIntent? media = null) =>
        DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
            sponsorBlock: new() { Mode = SponsorBlockMode.Remove }, media: media, hasExplicitMedia: true, localSponsor: choice ?? Choice);

    [Fact]
    public void StrictOriginsAndAddressFamilies()
    {
        Assert.Equal(A, SponsorServer.Validate("HTTPS://A.Example.COM:443/"));
        foreach (var address in new[] { "http://a.example.com", "https://u@a.example.com", A + ":444", A + "/api", A + "?x", A + "#",
            A + "/..", A + "%2f", "https://127.0.0.1", "https://[::1]", "https://internal", "https://x.local", "https://x.lan",
            "https://x.localhost", "https://example.com.", "https://x..org", "https://x\\y.com", "https://xn--p.com" })
            Assert.Throws<ArgumentException>(() => SponsorServer.Validate(address));
        foreach (var ip in new[] { "127.0.0.1", "10.0.0.1", "172.20.1.1", "192.168.0.1", "169.254.169.254", "100.64.1.1",
            "240.0.0.1", "192.0.2.1", "198.18.1.1", "::ffff:8.8.8.8", "::1", "fe80::1", "fc00::1", "2001:db8::1", "2002::1" })
            Assert.False(SponsorApi.Public(IPAddress.Parse(ip)), ip);
        Assert.True(SponsorApi.Public(IPAddress.Parse("8.8.8.8")));
        Assert.True(SponsorApi.Public(IPAddress.Parse("2606:4700:4700::1111")));
        Assert.Throws<ArgumentException>(() => Job(media: new(Workflow: new(Network: new(YtDlpProxyMode.Explicit,
            "http://proxy.example.com", WithoutCredentials: true)))));
        Assert.Throws<ArgumentException>(() => Job(media: new(Workflow: new(Network: new(IpFamily: YtDlpIpFamily.IPv4)))));
    }

    [Fact]
    public void ApprovalAndIdentityCannotBeRebound()
    {
        Assert.Throws<ArgumentException>(() => Job(Choice with { Consent = false }));
        Assert.Throws<ArgumentException>(() => Job(Choice with { Reencode = false }));
        Assert.Throws<ArgumentException>(() => Job(media: new(Postprocess: new(SplitChapters: true))));
        var legacy = new LegacyYtDlpConfiguration("", Guid.Empty);
        var job = Job();
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
        var json = JsonSerializer.Serialize(job, JsonDefaults.Options);
        Assert.DoesNotContain(A, json);
        Assert.Equal(13, YtDlpJobOptions.Read(job, legacy)!.SchemaVersion);
        foreach (var edit in new Action<DownloadQueueItem>[] { j => j.Id = Guid.NewGuid(), j => j.SourceUrl += "x",
            j => j.VideoId = Id.ToUpperInvariant(), j => j.LocalSponsor = null, j => j.YtDlpOptionSnapshot = null,
            j => j.SponsorBlockOptions.Mode = SponsorBlockMode.Remove, j => j.LocalSponsor = j.LocalSponsor! with { KeepFull = true },
            j => j.LocalSponsor = j.LocalSponsor! with { OriginHash = SponsorGrant.Hash(B) },
            j => j.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(YtDlpJobOptions.Read(j, legacy)! with { SchemaVersion = 12 }, JsonDefaults.Options) })
        {
            var copy = JsonSerializer.Deserialize<DownloadQueueItem>(json, JsonDefaults.Options)!;
            edit(copy);
            Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(copy, legacy));
        }
        var disabled = Job(Choice with { Consent = false }, new(YtDlpFormatMode.Native, "b", Postprocess: new(DisableSponsorBlock: true)));
        Assert.Null(disabled.LocalSponsor);
        Assert.Equal(SponsorBlockMode.Off, disabled.SponsorBlockOptions.Mode);
    }

    [Fact]
    public void OnlyExactBoundedSkipsAreAccepted()
    {
        SponsorInterval[] Parse(string body) => SponsorApi.Parse(Encoding.UTF8.GetBytes(body), Id, ["sponsor"], 24);
        Assert.Empty(Parse("[]"));
        Assert.Equal(new SponsorInterval(4, 8, "sponsor"), Assert.Single(Parse(Body(4))));
        string Rows(params double[][] ranges) => JsonSerializer.Serialize(new[] { new { videoID = Id, segments =
            ranges.Select(segment => new { category = "sponsor", actionType = "skip", videoDuration = 24, segment }) } });
        Assert.Single(Parse(Rows([4, 8], [4, 8])));
        Assert.Equal(.7, Parse(Rows([.7, 2], [22, 23.2]))[0].Start);
        foreach (var invalid in new[] { "{", "null", "[{}]", Body(4).Replace(Id, Id.ToUpperInvariant()), Body(4).Replace("skip","poi"),
            Body(4).Replace("sponsor","intro"), Body(4).Replace("24","45"), Rows([0,24]), Rows([-1,1]), Rows([4,8],[6,9]),
            Rows([3,3]), Rows([9,7]), Rows([20,25]), Rows([1,2,3]), Rows(Enumerable.Repeat(new double[] { 4,8 }, 9).ToArray()),
            "[" + string.Join(",", Enumerable.Repeat("{}",65)) + "]", Body(4).Replace("\"segment\":", "\"segment\":[],\"segment\":") })
            Assert.Throws<InvalidDataException>(() => Parse(invalid));
    }

    [Fact]
    public async Task IsolatedHttpsRejectsWrongTrustRedirectAndDecompressedOverflow()
    {
        await using var servers = new Stage3QServers();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await servers.StartAsync(limit.Token);
        var grant = Job().LocalSponsor!;
        Task<SponsorInterval[]> Read(CancellationToken token) => servers.Api.ReadAsync(Server, grant, Id, 24, null, token);
        servers.Trust = false;
        await Assert.ThrowsAsync<IOException>(() => Read(limit.Token));
        Assert.Empty(servers.Calls);
        servers.Trust = true;
        servers.Fault = "redirect";
        using (var probe = new HttpClient(servers.CreateHandler()))
            Assert.Equal(HttpStatusCode.Redirect, (await probe.GetAsync(A + "/api/skipSegments/627c?service=YouTube&categories=%5B%22sponsor%22%5D&actionTypes=%5B%22skip%22%5D", limit.Token)).StatusCode);
        Assert.Equal([A], servers.Calls);
        await Assert.ThrowsAsync<IOException>(() => Read(limit.Token));
        servers.Fault = "zip";
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(limit.Token));
        servers.Fault = "404";
        Assert.Empty(await Read(limit.Token));
        servers.Fault = "delay";
        var timeout = await Assert.ThrowsAsync<IOException>(() => Read(limit.Token));
        Assert.Equal("SponsorServer.Unavailable", timeout.Message);
        Assert.All(servers.Calls, server => Assert.Equal(A, server));
    }
}
