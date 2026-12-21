using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3UEntryTests
{
    [Theory]
    [InlineData("--xff never", true)]
    [InlineData("--geo-verification-proxy=http://127.0.0.1:8123", true)]
    [InlineData("--geo-bypass", false)]
    [InlineData("--no-geo-bypass", false)]
    [InlineData("--geo-bypass-country DE", false)]
    [InlineData("--geo-bypass-ip-block 192.0.2.0/24", false)]
    [InlineData("--add-headers X-Forwarded-For:dummy", true)]
    [InlineData("--add-header Ytdl-Request-Proxy:dummy", true)]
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
        future["schemaVersion"] = 15;
        future["future"] = true;
        item.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(future);
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, new("", Guid.Empty)));
        Assert.True(item.YtDlpOptionSnapshot.Value.GetProperty("future").GetBoolean());
    }
}
