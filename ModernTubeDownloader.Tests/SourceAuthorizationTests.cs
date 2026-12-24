using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    private const string SourceOrigin = "https://check.example.test/";
    private const string VideoSource = SourceOrigin + "api/v1/videos/7dd33df8-e8f2-4c7f-9f7b-77453e31ace3";

    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData("http://check.example.test/")]
    [InlineData("https://check.example.test:8443/")]
    [InlineData("https://check.example.test/../")]
    [InlineData("https://check.example.test/#")]
    [InlineData("https://check.example.test/?tag=private")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://fixture@check.example.test/")]
    [InlineData("https://check.example.test/ ")]
    [InlineData("https://check.example.test/\\other")]
    public void SourceCheckRejectsAmbiguousTargets(string address) =>
        Assert.Throws<InvalidDataException>(() => SourceAuthorization.ValidateTarget(address));

    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData("basic")]
    [InlineData("netrc")]
    [InlineData("video")]
    [InlineData("certificate")]
    [InlineData("redirect")]
    [InlineData("denied")]
    [InlineData("untrusted")]
    [InlineData("conflict")]
    [InlineData("cancel")]
    [InlineData("changed")]
    public async Task SingleSourceCheckUsesOnlyConfirmedIdentity(string mode)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync(limit.Token);
        var owner = new YtDlpAuthenticationProvider(paths, settings);
        var marker = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
        var target = mode == "video" ? VideoSource : SourceOrigin + "clip.mp4";
        var mutual = mode == "certificate";
        using var key = RSA.Create(2048);
        using var serverKey = RSA.Create(2048);
        var now = DateTimeOffset.UtcNow;
        var serverRequest = new CertificateRequest("CN=check.example.test", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("check.example.test");
        serverRequest.CertificateExtensions.Add(names.Build());
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var generated = serverRequest.CreateSelfSigned(now.AddMinutes(-2), now.AddHours(1));
        using var server = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        var clientRequest = new CertificateRequest("CN=synthetic-client", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        clientRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        clientRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.2") }, true));
        clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        using var certificate = clientRequest.CreateSelfSigned(now.AddMinutes(-2), now.AddHours(1));
        var pem = Path.Combine(root, "identity.pem");
        var machine = Path.Combine(root, "machine.txt");
        if (mutual)
            File.WriteAllText(pem, certificate.ExportCertificatePem() + "\n" +
                key.ExportEncryptedPkcs8PrivateKeyPem(marker, new(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 20000)));
        if (mode == "netrc")
            File.WriteAllText(machine, $"machine check.example.test login test password {marker}\n");

        if (mutual)
        {
            using var selected = ClientCertificateSelection.Select(pem, null, marker);
            string keyName;
            CngProvider provider;
            using (var imported = SourceAuthorization.OpenForSchannel(selected))
            using (var rsa = Assert.IsType<RSACng>(imported.GetRSAPrivateKey()))
            {
                provider = rsa.Key.Provider!;
                keyName = rsa.Key.KeyName!;
                Assert.True(CngKey.Exists(keyName, provider));
            }
            Assert.False(CngKey.Exists(keyName, provider));
        }

        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(https =>
            {
                https.ServerCertificate = server;
                https.ClientCertificateMode = mutual ? ClientCertificateMode.RequireCertificate : ClientCertificateMode.NoCertificate;
                https.ClientCertificateValidation = (presented, _, _) =>
                    presented.RawData.AsSpan().SequenceEqual(certificate.RawData);
            })));
        await using var app = builder.Build();
        var calls = new ConcurrentQueue<string>();
        var challenge = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("test:" + marker));
        app.Run(context =>
        {
            var request = context.Request;
            var headers = request.Headers;
            if (request.Host.Value != "check.example.test" || headers.ContainsKey("Cookie") ||
                request.Path.Value != new Uri(target).AbsolutePath || request.Method != (mode == "video" ? "GET" : "HEAD"))
                calls.Enqueue("invalid");
            else if (mutual && context.Connection.ClientCertificate is not null && !headers.ContainsKey("Authorization"))
                calls.Enqueue("certificate");
            else if (mode == "video" && headers["X-PeerTube-Video-Password"] == marker && !headers.ContainsKey("Authorization"))
                calls.Enqueue("video");
            else if (headers.Authorization == challenge) calls.Enqueue("credentials");
            else if (headers.ContainsKey("Authorization") || headers.ContainsKey("X-PeerTube-Video-Password"))
                calls.Enqueue("invalid");
            else
            {
                calls.Enqueue("bare");
                if (mode == "redirect")
                    context.Response.Redirect("https://foreign.example.test/data");
                else
                {
                    context.Response.StatusCode = 401;
                    context.Response.Headers.WWWAuthenticate = mode == "denied" ? "Bearer" : "Basic realm=\"example\"";
                    context.Response.Headers.SetCookie = "ignored=1";
                }
            }
            return Task.CompletedTask;
        });
        await app.StartAsync(limit.Token);
        SocketsHttpHandler Transport()
        {
            var handler = new SocketsHttpHandler();
            handler.ConnectCallback = async (endpoint, token) =>
            {
                Assert.Equal("check.example.test", endpoint.DnsEndPoint.Host);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(IPAddress.Loopback, new Uri(app.Urls.Single()).Port, token);
                    return new NetworkStream(socket, true);
                }
                catch { socket.Dispose(); throw; }
            };
            if (mode != "untrusted")
                handler.SslOptions.CertificateChainPolicy = new()
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { server },
                    RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true
                };
            return handler;
        }

        using var identity = mode switch
        {
            "certificate" => SourceAuthorization.MutualTls(target, pem, null, marker),
            "netrc" => SourceAuthorization.Machine(target, machine),
            "video" => SourceAuthorization.VideoPassword(target, marker),
            _ => SourceAuthorization.Basic(target, "test", marker)
        };
        Assert.DoesNotContain(marker, identity.ToString());
        if (mode == "conflict") settings.Current.CookieSource = AuthenticationSource.ManualFile;
        if (mode == "cancel")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner.CheckLocalSourceAsync(identity, target, new(true), Transport));
        else
        {
            var outcome = await owner.CheckLocalSourceAsync(identity, mode == "changed" ? target + "2" : target, limit.Token, Transport,
                message => output.WriteLine(message));
            Assert.Equal(mode switch
            {
                "changed" or "conflict" => SourceAccessResult.Blocked,
                "redirect" => SourceAccessResult.Redirect,
                "denied" => SourceAccessResult.Denied,
                "untrusted" => SourceAccessResult.Failed,
                _ => SourceAccessResult.Available
            }, outcome);
        }
        Assert.Equal(SourceAccessResult.Blocked, await owner.CheckLocalSourceAsync(identity, target, limit.Token, Transport));
        string[] expected = mode switch
        {
            "video" or "certificate" => [mode],
            "basic" or "netrc" => ["bare", "credentials"],
            "denied" or "redirect" => ["bare"],
            _ => []
        };
        Assert.Equal(expected, calls.ToArray());
        foreach (var file in Directory.EnumerateFiles(paths.RootDirectory, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(file);
            Assert.False(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)) >= 0);
            Assert.False(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(marker)) >= 0);
        }
    }
}
