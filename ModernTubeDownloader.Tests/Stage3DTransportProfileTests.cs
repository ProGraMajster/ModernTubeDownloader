using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("MTD_STAGE3D_OLD", "2026.12.06")]
    [InlineData("MTD_STAGE3D_NEW", "2026.12.12")]
    [Trait("Fixture", "Stage3DTransportProfiles")]
    public async Task Stage3DTransportProfilesUseIpv6AndBothSocksAddressModes(string toolVariable, string version)
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3D_TRANSPORT") is not { Length: > 0 } evidence) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var token = limit.Token;
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = Assert.IsType<string>(Environment.GetEnvironmentVariable(toolVariable));
        settings.Current.CustomFfmpegPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG");
        settings.Current.CustomFfprobePath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE");
        settings.Current.CustomDenoPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO");
        await settings.SaveAsync(token);
        using var services = AppServices.Create(paths);
        await services.Tools.Initialization.WaitAsync(token);

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://[::1]:0");
        await using var ipv6 = builder.Build();
        var family = AddressFamily.Unknown;
        ipv6.MapGet("/ipv6.mp4", (HttpContext http) =>
        {
            family = http.Connection.RemoteIpAddress?.AddressFamily ?? AddressFamily.Unknown;
            return Results.Bytes(new byte[64], "video/mp4");
        });
        await ipv6.StartAsync(token);
        var fallback = new YtDlpNetworkIntent(Proxy: YtDlpProxyMode.Direct, SocketTimeout: 5, WithoutCredentials: true,
            Extractor: YtDlpExtractorProfile.Generic);
        var local = await services.Metadata.AnalyzeJobAsync(ipv6.Urls.Single() + "/ipv6.mp4", "", token,
            fallback with { IpFamily = YtDlpIpFamily.IPv6, SourceAddress = "::1" });
        Assert.Equal("ipv6", local.Id);
        Assert.Equal(AddressFamily.InterNetworkV6, family);

        var observations = new List<string> { "IPv6 source address ::1 accepted by origin." };
        foreach (var (scheme, address, type) in new[] { ("socks5", "127.0.0.1", (byte)1), ("socks5h", "fixture.invalid", (byte)3) })
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var observed = ReplyAsync(listener, token);
            var proxied = await services.Metadata.AnalyzeJobAsync($"http://{address}:8019/proxied.mp4", "", token,
                fallback with { Proxy = YtDlpProxyMode.Explicit, ProxyEndpoint = $"{scheme}://127.0.0.1:{port}" });
            Assert.Equal("proxied", proxied.Id);
            Assert.Equal((type, address), await observed);
            observations.Add($"{scheme}: address type {type}, host {address}.");
        }
        Directory.CreateDirectory(evidence);
        await File.WriteAllLinesAsync(Path.Combine(evidence, $"transport-{version}.txt"), observations, token);
        await services.ShutdownAsync();

        static async Task<(byte Type, string Host)> ReplyAsync(TcpListener listener, CancellationToken token)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var stream = client.GetStream();
            var greeting = new byte[2];
            await stream.ReadExactlyAsync(greeting, token);
            Assert.Equal(5, greeting[0]);
            var methods = new byte[greeting[1]];
            await stream.ReadExactlyAsync(methods, token);
            Assert.Contains((byte)0, methods);
            await stream.WriteAsync(new byte[] { 5, 0 }, token);
            var request = new byte[4];
            await stream.ReadExactlyAsync(request, token);
            Assert.Equal(new byte[] { 5, 1, 0 }, request[..3]);
            var type = request[3];
            Assert.Contains(type, new byte[] { 1, 3 });
            if (type == 3) await stream.ReadExactlyAsync(greeting.AsMemory(0, 1), token);
            var hostBytes = new byte[type == 1 ? 4 : greeting[0]];
            await stream.ReadExactlyAsync(hostBytes, token);
            var host = type == 1 ? new IPAddress(hostBytes).ToString() : Encoding.ASCII.GetString(hostBytes);
            await stream.ReadExactlyAsync(greeting, token);
            await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, token);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            Assert.StartsWith("GET /proxied.mp4", await reader.ReadLineAsync(token));
            for (var index = 0; index < 64; index++)
                if (string.IsNullOrEmpty(await reader.ReadLineAsync(token))) break;
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: 64\r\nConnection: close\r\n\r\n"u8.ToArray(), token);
            await stream.WriteAsync(new byte[64], token);
            return (type, host);
        }
    }
}
