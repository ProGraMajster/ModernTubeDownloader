using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.WebRemote;

/// <summary>Explicitly generated LAN server certificate, protected by per-user DPAPI and a restricted directory ACL.</summary>
public sealed class WebRemoteCertificateStore(AppPaths paths)
{
    private const string Corrupt = "Settings.RemoteCertificateCorrupt";
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const X509KeyUsageFlags ServerUsage = X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment;
    private const int FileLimit = 64 * 1024;
    private const int KeyLimit = 128;
    private readonly object sync = new();
    public string DirectoryPath => Path.Combine(paths.RootDirectory, "WebRemote");
    public string CertificatePath => Path.Combine(DirectoryPath, "certificate.protected");

    public X509Certificate2 Load(IPAddress address)
    {
        lock (sync)
        {
            try
            {
                if (OrganizerPathSafety.CheckAncestors(OrganizerPathSafety.LocalPath(CertificatePath)) is null)
                    throw new WebRemoteCertificateException("Settings.RemoteCertificateMissing");
                using var directory = OrganizerPathSafety.HoldDirectory(DirectoryPath, false, Corrupt);
                VerifyAccess(DirectoryPath, requireProtected: true);
                var raw = Transform(ReadBounded(CertificatePath), protect: false);
                X509Certificate2 certificate;
                // Windows Schannel needs a per-user key container during the TLS listener lifetime.
                // Do not use PersistKeySet: disposing the certificate removes this temporary imported key.
                // The stored certificate remains DPAPI-protected; no plaintext PFX is written to disk.
                try
                {
                    certificate = X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.UserKeySet,
                        new Pkcs12LoaderLimits { MaxCertificates = 1, MaxKeys = 1 });
                }
                finally { CryptographicOperations.ZeroMemory(raw); }
                try
                {
                    if (!MatchesProfile(certificate, address))
                        throw new WebRemoteCertificateException("Settings.RemoteCertificateMismatch");
                    return certificate;
                }
                catch { certificate.Dispose(); throw; }
            }
            catch (Exception ex) when (StorageFailure(ex)) { throw new WebRemoteCertificateException(Corrupt); }
        }
    }

    private static bool MatchesProfile(X509Certificate2 certificate, IPAddress address)
    {
        var now = DateTime.UtcNow;
        if (!certificate.HasPrivateKey || now < certificate.NotBefore.ToUniversalTime() || now >= certificate.NotAfter.ToUniversalTime() ||
            !certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData) ||
            certificate.Extensions.OfType<X509BasicConstraintsExtension>().SingleOrDefault() is not { CertificateAuthority: false } ||
            certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault()?.KeyUsages != ServerUsage ||
            certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().SingleOrDefault()?.EnhancedKeyUsages is not { Count: 1 } eku ||
            eku[0].Value != ServerAuth || certificate.Extensions["2.5.29.17"] is not { } extension)
            return false;
        var san = new X509SubjectAlternativeNameExtension(extension.RawData, extension.Critical);
        if (!san.EnumerateIPAddresses().SequenceEqual([address]) ||
            san.EnumerateDnsNames().Any(name => !IPAddress.IsLoopback(address) || name != "localhost"))
            return false;
        using var key = certificate.GetRSAPrivateKey();
        using var publicKey = certificate.GetRSAPublicKey();
        return key is { KeySize: >= 2048 } && publicKey is not null &&
            publicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Replaces the certificate only on an explicit user action. Never changes trust stores or firewall rules.</summary>
    internal void Generate(IPAddress address)
    {
        lock (sync)
        {
            if (!WebRemoteHost.AvailableAddresses().Contains(address.ToString(), StringComparer.Ordinal))
                throw new WebRemoteCertificateException("Settings.RemoteInvalidBind");
            try
            {
                using var root = OrganizerPathSafety.HoldDirectory(paths.RootDirectory, true, Corrupt);
                if (OrganizerPathSafety.CheckAncestors(DirectoryPath, directoriesOnly: true) is null)
                    CreatePrivateDirectory();
                using var directory = OrganizerPathSafety.HoldDirectory(DirectoryPath, false, Corrupt);
                VerifyAccess(DirectoryPath, requireProtected: true);
                using var key = RSA.Create(2048);
                var request = new CertificateRequest("CN=ModernTubeDownloader Web Remote", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                san.AddIpAddress(address);
                if (IPAddress.IsLoopback(address)) san.AddDnsName("localhost");
                request.CertificateExtensions.Add(san.Build());
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(ServerUsage, true));
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new(ServerAuth) }, true));
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(365));
                var raw = certificate.Export(X509ContentType.Pkcs12);
                try { Publish(CertificatePath, Transform(raw, protect: true), replace: true); }
                finally { CryptographicOperations.ZeroMemory(raw); }
            }
            catch (Exception ex) when (StorageFailure(ex)) { throw new WebRemoteCertificateException(Corrupt); }
        }
    }

    public byte[] ExportPublic(IPAddress address)
    {
        using var certificate = Load(address);
        return certificate.Export(X509ContentType.Cert); // Public certificate only; never exports the private key.
    }

    public string Fingerprint(IPAddress address)
    {
        using var certificate = Load(address);
        return certificate.GetCertHashString(HashAlgorithmName.SHA256);
    }

    // Keep the original application discriminator, key XML and purpose. A read
    // never initializes a new key ring in place of a lost or inaccessible one.
    private byte[] Transform(byte[] input, bool protect)
    {
        var keys = Path.Combine(DirectoryPath, "keys");
        using var directory = OrganizerPathSafety.HoldDirectory(keys, create: protect, Corrupt);
        VerifyAccess(keys, requireProtected: false);
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("ModernTubeDownloader.WebRemote").ProtectKeysWithDpapi()
            .AddKeyManagementOptions(options =>
            {
                options.AutoGenerateKeys = protect;
                options.XmlRepository = new KeyFiles(keys, protect);
            });
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("certificate.v1");
        return protect ? protector.Protect(input) : protector.Unprotect(input);
    }

    // Both the envelope and the DPAPI key XML must be opened by a pinned,
    // single-link handle. Checking lengths before a second path-based read is unsafe.
    private static byte[] ReadBounded(string path)
    {
        using var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
        using var stream = new FileStream(handle, FileAccess.Read);
        var length = stream.Length;
        if (length is < 1 or > FileLimit || !ToolCleanupFile.HasSingleLink(handle)) throw new InvalidDataException();
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private sealed class KeyFiles(string directory, bool writable) : IXmlRepository
    {
        public IReadOnlyCollection<XElement> GetAllElements()
        {
            var elements = new List<XElement>();
            foreach (var path in Directory.EnumerateFiles(directory, "*.xml"))
            {
                if (elements.Count == KeyLimit) throw new InvalidDataException();
                using var stream = new MemoryStream(ReadBounded(path), writable: false);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                elements.Add(XElement.Load(reader));
            }
            return elements;
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            if (!writable || Directory.EnumerateFiles(directory, "*.xml").Take(KeyLimit).Count() == KeyLimit)
                throw new InvalidDataException();
            using var stream = new MemoryStream();
            element.Save(stream);
            Publish(Path.Combine(directory, $"key-{Guid.NewGuid():D}.xml"), stream.ToArray(), replace: false);
        }
    }

    private static void Publish(string destination, byte[] bytes, bool replace)
    {
        if (bytes.Length is < 1 or > FileLimit) throw new InvalidDataException();
        using var output = ToolCleanupFile.CreateExclusive(Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName()));
        try
        {
            output.Write(bytes);
            output.Flush(flushToDisk: true);
            if (replace && OrganizerPathSafety.CheckAncestors(destination) is not null)
            {
                using var existing = ToolCleanupFile.Open(destination, directory: false, deleteAccess: false);
                if (!ToolCleanupFile.HasSingleLink(existing)) throw new InvalidDataException();
            }
            // FILE_RENAME_INFO names the destination only. Never resolve the
            // source again after closing the temporary file, even for cleanup.
            var name = Encoding.Unicode.GetBytes(destination);
            var offset = 2 * IntPtr.Size;
            var rename = new byte[offset + sizeof(int) + name.Length + sizeof(char)];
            rename[0] = replace ? (byte)1 : (byte)0;
            BitConverter.TryWriteBytes(rename.AsSpan(offset), name.Length);
            name.CopyTo(rename, offset + sizeof(int));
            if (!SetFileInformationByHandle(output.SafeFileHandle, 3, rename, (uint)rename.Length))
                throw new IOException(Corrupt);
        }
        catch
        {
            ToolCleanupFile.MarkForDeletion(output.SafeFileHandle);
            throw;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, byte[] info, uint length);

    private void CreatePrivateDirectory()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException();
        var acl = new DirectorySecurity();
        acl.SetOwner(user);
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(DirectoryPath).Create(acl);
    }

    private static void VerifyAccess(string directory, bool requireProtected)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new DirectoryInfo(directory).GetAccessControl();
        if (requireProtected && !acl.AreAccessRulesProtected) throw new UnauthorizedAccessException();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && !rule.IdentityReference.Equals(identity.User) &&
                !rule.IdentityReference.Equals(system)) throw new UnauthorizedAccessException();
    }

    private static bool StorageFailure(Exception error) => error is IOException or InvalidDataException or
        UnauthorizedAccessException or CryptographicException or NotSupportedException or InvalidOperationException or
        ArgumentException or FormatException or XmlException or System.Security.SecurityException;
}

public sealed class WebRemoteCertificateException(string messageKey, Exception? inner = null) : Exception(messageKey, inner)
{
    public string MessageKey { get; } = messageKey;
}
