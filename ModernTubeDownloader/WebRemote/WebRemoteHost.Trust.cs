using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace ModernTubeDownloader.WebRemote;

public sealed partial class WebRemoteHost
{
    private Timer? identityChecks;
    internal Func<IReadOnlyList<string>> ActiveAddresses { get; set; } = AvailableAddresses;
    internal TimeProvider IdentityClock { get; set; } = TimeProvider.System;

    internal static bool ValidBind(IPAddress address, string configured, IReadOnlyList<string> available) =>
        (address.Equals(IPAddress.Loopback) || IsPrivateLanAddress(address)) &&
        address.ToString() == configured && available.Contains(configured, StringComparer.Ordinal);

    internal static bool AllowedTransport(IPAddress address, bool https, bool paired) =>
        address.Equals(IPAddress.Loopback) || IsPrivateLanAddress(address) && https && paired;

    private bool InLifetime(X509Certificate2 certificate)
    {
        var now = IdentityClock.GetUtcNow().UtcDateTime;
        return certificate.NotBefore.ToUniversalTime() <= now && now < certificate.NotAfter.ToUniversalTime();
    }

    private void StartIdentityChecks()
    {
        if (stopping || (runningAddress == IPAddress.Loopback.ToString() && !runningHttps)) return;
        var interval = TimeSpan.FromSeconds(30);
        identityChecks = new Timer(state => { _ = RevalidateIdentityAsync(); }, null, interval, interval);
    }

    // Expiration and interface loss can occur without a settings event. A failed
    // check stops the listener and credentials. Only reconciliation may start it.
    internal async Task RevalidateIdentityAsync()
    {
        if (!await lifecycle.WaitAsync(0).ConfigureAwait(false)) return;
        var changed = false;
        try
        {
            if (stopping || application is null || runningAddress is null) return;
            string reason;
            try
            {
                if (!ValidBind(IPAddress.Parse(runningAddress), runningAddress, ActiveAddresses()))
                    reason = "Settings.RemoteInvalidBind";
                else if (runningHttps && (serverCertificate is null || !InLifetime(serverCertificate)))
                    reason = "Settings.RemoteCertificateMismatch";
                else return;
            }
            catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or
                System.Security.Cryptography.CryptographicException or ObjectDisposedException)
            {
                reason = "Settings.RemoteStartFailed";
            }
            LastError = services.Localization[reason];
            changed = true;
            await StopCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            services.Logger.Error("Web remote identity check could not stop the listener.", ex);
        }
        finally
        {
            lifecycle.Release();
            if (changed) Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
