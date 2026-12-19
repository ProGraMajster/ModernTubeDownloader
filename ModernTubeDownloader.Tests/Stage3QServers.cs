using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;

namespace ModernTubeDownloader.Tests;

internal sealed class Stage3QServers : IAsyncDisposable
{
    internal const string A = "https://a.example.com", B = "https://b.example.com";
    internal readonly ConcurrentQueue<string> Calls = new();
    private readonly Dictionary<string, WebApplication> servers = [];
    private readonly X509Certificate2 certificate;
    internal string? Fault;
    internal bool DefaultOnly;
    internal bool Trust = true;

    internal Stage3QServers()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=a.example.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("sponsor.ajay.app");
        names.AddDnsName("a.example.com");
        names.AddDnsName("b.example.com");
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
    }

    internal static string Body(int start) => JsonSerializer.Serialize(new[] { Id.ToUpperInvariant(), Id }.Select(video =>
        new { videoID = video, segments = new[] { new { category = "sponsor", actionType = "skip",
            videoDuration = 24, segment = video == Id ? new[] { start, start + 4 } : [1, 3] } } }));

    internal async Task StartAsync(CancellationToken token)
    {
        foreach (var address in DefaultOnly ? [SponsorServer.DefaultOrigin] : new[] { A, B })
        {
            var builder = WebApplication.CreateSlimBuilder([]);
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
            var app = builder.Build();
            app.Run(async context =>
            {
                var request = context.Request;
                var url = request.Path + request.QueryString.ToString();
                if (request.Method != "GET" || "https://" + request.Host != address ||
                    request.Headers.Keys.Except(["Host", "Accept-Encoding"], StringComparer.OrdinalIgnoreCase).Any() ||
                    url != "/api/skipSegments/627c?service=YouTube&categories=%5B%22sponsor%22%5D&actionTypes=%5B%22skip%22%5D")
                {
                    Calls.Enqueue("unexpected " + url + " " + string.Join(",", request.Headers.Keys));
                    context.Response.StatusCode = 400;
                    return;
                }
                Calls.Enqueue(address);
                switch (Fault)
                {
                    case "html": context.Response.StatusCode = 404; await context.Response.WriteAsync("<html>Error</html>"); return;
                    case "redirect": context.Response.Redirect(B); return;
                    case "404": context.Response.StatusCode = 404; await context.Response.WriteAsync("[]"); return;
                    case "delay": await Task.Delay(TimeSpan.FromSeconds(15), context.RequestAborted); return;
                    case "zip":
                        context.Response.Headers.ContentEncoding = "gzip";
                        await using (var gzip = new System.IO.Compression.GZipStream(context.Response.Body, System.IO.Compression.CompressionLevel.Fastest))
                            await gzip.WriteAsync(new byte[SponsorApi.MaximumBytes + 1], context.RequestAborted);
                        return;
                }
                await context.Response.WriteAsync(Fault ?? Body(address == B ? 14 : 4));
            });
            await app.StartAsync(token);
            servers.Add(new Uri(address).Host, app);
        }
    }

    internal SponsorApi Api => new(CreateHandler);
    internal SocketsHttpHandler CreateHandler()
    {
        var handler = SponsorApi.Handler();
        handler.ConnectCallback = async (context, token) =>
        {
            var port = new Uri(servers[context.DnsEndPoint.Host].Urls.Single()).Port;
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(IPAddress.Loopback, port, token);
            return new NetworkStream(socket, true);
        };
        if (Trust)
            handler.SslOptions.CertificateChainPolicy = new()
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                CustomTrustStore = { certificate }, RevocationMode = X509RevocationMode.NoCheck
            };
        return handler;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var app in servers.Values) await app.DisposeAsync();
        certificate.Dispose();
    }
}
