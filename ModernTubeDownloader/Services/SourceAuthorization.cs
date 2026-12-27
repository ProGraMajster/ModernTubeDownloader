using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ModernTubeDownloader.Authentication;

namespace ModernTubeDownloader.Services;

internal enum SourceAuthorizationKind { Basic, Netrc, PeerTube, Certificate }
internal enum SourceAccessResult { Available, Denied, Redirect, Unavailable, Failed, Blocked, Public, Expired, TimedOut }

// A source check never hands a credential to an extractor, redirect, player or queue.
// Its only output is a result code. The calling window owns the explicit confirmation.
internal sealed class SourceAuthorization : IDisposable
{
    internal Uri Target { get; }
    internal SourceAuthorizationKind Kind { get; }
    private string? user;
    private string? password;
    private ClientCertificateSelection? certificate;
    private NetrcSelection? netrc;
    private int used;
    private readonly TimeProvider clock;
    private readonly long issued;
    internal bool Expired => clock.GetElapsedTime(issued) >= TimeSpan.FromMinutes(2);

    private SourceAuthorization(Uri target, SourceAuthorizationKind kind, TimeProvider? clock)
    {
        Target = target;
        Kind = kind;
        this.clock = clock ?? TimeProvider.System;
        issued = this.clock.GetTimestamp();
    }
    public override string ToString() => Kind.ToString();

    internal static Uri ValidateTarget(string input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > 2048 || input != input.Trim() ||
            input.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '@' or '#' or '?' or > '\x7e') ||
            !Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.IsLoopback || uri.HostNameType != UriHostNameType.Dns || uri.Port != 443 ||
            uri.UserInfo.Length != 0 || !uri.Host.Contains('.') || uri.Host.EndsWith('.') ||
            !string.Equals(input, uri.AbsoluteUri, StringComparison.Ordinal))
            throw Invalid();
        return uri;
    }

    private static bool Printable(string? value) =>
        value is { Length: > 0 and <= 1024 } && value.All(c => c is >= ' ' and <= '~');

    internal static SourceAuthorization Basic(string address, string user, string password, TimeProvider? clock = null)
    {
        if (!Printable(user) || user.Contains(':') || !Printable(password)) throw Invalid();
        return new(ValidateTarget(address), SourceAuthorizationKind.Basic, clock) { user = user, password = password };
    }

    internal static SourceAuthorization VideoPassword(string address, string password, TimeProvider? clock = null)
    {
        var url = ValidateTarget(address);
        const string prefix = "/api/v1/videos/";
        if (!url.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(url.AbsolutePath[prefix.Length..], "D", out var video) || video == Guid.Empty ||
            !Printable(password) || password != password.Trim()) throw Invalid();
        return new(url, SourceAuthorizationKind.PeerTube, clock) { password = password };
    }

    internal static SourceAuthorization Machine(string address, string file, TimeProvider? clock = null)
    {
        var url = ValidateTarget(address);
        return new(url, SourceAuthorizationKind.Netrc, clock) { netrc = NetrcSelection.Select(file, url.IdnHost) };
    }

    internal static SourceAuthorization MutualTls(string address, string pem, string? key, ReadOnlySpan<char> password, TimeProvider? clock = null)
    {
        var url = ValidateTarget(address);
        return new(url, SourceAuthorizationKind.Certificate, clock) { certificate = ClientCertificateSelection.Select(pem, key, password) };
    }

    private static InvalidDataException Invalid() => new("Authentication.InvalidSourceAuthorization");

    // Schannel refused the ephemeral PEM key. Acquire a temporary current-user
    // container for this attempt only, without adding the certificate to a store.
    // Windows may back this container on disk. Disclose this before approval.
    internal static X509Certificate2 OpenForSchannel(ClientCertificateSelection selection)
    {
        using var pem = selection.Open();
        var buffer = pem.Export(X509ContentType.Pkcs12);
        try { return X509CertificateLoader.LoadPkcs12(buffer, null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    internal async Task<SourceAccessResult> CheckAsync(string approvedAddress, Func<bool> permitted,
        CancellationToken token, Func<SocketsHttpHandler>? testTransport, Action<string>? testError)
    {
        if (Interlocked.Exchange(ref used, 1) != 0) return SourceAccessResult.Blocked;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30), clock);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        try
        {
            if (approvedAddress != Target.AbsoluteUri || !permitted()) return SourceAccessResult.Blocked;
            limit.Token.ThrowIfCancellationRequested();
            if (Expired) return SourceAccessResult.Expired;
            using var identity = certificate is null ? null : OpenForSchannel(certificate);
            netrc?.Verify(Target.IdnHost);

            using var handler = testTransport?.Invoke() ?? new SocketsHttpHandler
            {
                SslOptions = { CertificateRevocationCheckMode = X509RevocationMode.Online }
            };
            handler.AllowAutoRedirect = false;
            handler.UseCookies = false;
            handler.UseProxy = false;
            handler.Credentials = null;
            handler.MaxResponseHeadersLength = 32;
            handler.MaxResponseDrainSize = 0;
            handler.ConnectTimeout = TimeSpan.FromSeconds(10);
            handler.SslOptions.AllowTlsResume = false;
            if (identity is not null)
                handler.SslOptions.ClientCertificateContext = System.Net.Security.SslStreamCertificateContext.Create(
                    identity, null, offline: true);

            using var client = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
            var basic = Kind is SourceAuthorizationKind.Basic or SourceAuthorizationKind.Netrc;
            for (var attempt = 0; attempt < (basic ? 2 : 1); attempt++)
            {
                limit.Token.ThrowIfCancellationRequested();
                if (Expired) return SourceAccessResult.Expired;
                if (!permitted()) return SourceAccessResult.Blocked;
                using var request = new HttpRequestMessage(Kind == SourceAuthorizationKind.PeerTube ? HttpMethod.Get : HttpMethod.Head, Target);
                if (Kind == SourceAuthorizationKind.PeerTube)
                    request.Headers.Add("X-PeerTube-Video-Password", password);
                if (attempt == 1)
                {
                    if (netrc is not null) (user, password) = netrc.Open(Target.IdnHost);
                    if (!Printable(user) || user!.Contains(':') || !Printable(password)) return SourceAccessResult.Blocked;
                    var bytes = Encoding.ASCII.GetBytes(user + ":" + password);
                    try { request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(bytes)); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                    .ConfigureAwait(false);
                limit.Token.ThrowIfCancellationRequested();
                if (basic && attempt == 0 && response.StatusCode == HttpStatusCode.Unauthorized &&
                    response.Headers.WwwAuthenticate.Any(h => h.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)))
                    continue;
                return (int)response.StatusCode switch
                {
                    >= 200 and < 300 when basic && attempt == 0 => SourceAccessResult.Public,
                    >= 200 and < 300 => SourceAccessResult.Available,
                    >= 300 and < 400 => SourceAccessResult.Redirect,
                    401 or 403 => SourceAccessResult.Denied,
                    _ => SourceAccessResult.Unavailable
                };
            }
            return SourceAccessResult.Denied;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException) { return SourceAccessResult.TimedOut; }
        catch (Exception ex) when (ex is HttpRequestException or AuthenticationException or CryptographicException or
            InvalidDataException or IOException or UnauthorizedAccessException or FormatException)
        {
            if (testTransport is not null && testError is not null)
                for (Exception? cause = ex; cause is not null; cause = cause.InnerException)
                    testError($"{cause.GetType().Name} {(cause is System.ComponentModel.Win32Exception win ? win.NativeErrorCode : cause.HResult):X8}");
            return SourceAccessResult.Failed;
        }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref used, 1);
        user = password = null;
        certificate?.Dispose();
        netrc?.Dispose();
    }
}

public sealed partial class YtDlpAuthenticationProvider
{
    internal Task<SourceAccessResult> CheckLocalSourceAsync(SourceAuthorization approval, string approvedAddress,
        CancellationToken token, Func<SocketsHttpHandler>? testTransport = null, Action<string>? testError = null) =>
        approval.CheckAsync(approvedAddress, () => active.Value is null && Source == AuthenticationSource.None, token, testTransport, testError);
}
