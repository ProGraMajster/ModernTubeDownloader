using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.AspNetCore.DataProtection;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteCertificateProfileTests : IDisposable
{
    private const string Corrupt = "Settings.RemoteCertificateCorrupt";
    private const string Mismatch = "Settings.RemoteCertificateMismatch";
    private readonly string root = Directory.CreateTempSubdirectory("mtd-remote-profile-").FullName;
    private readonly WebRemoteCertificateStore store;
    private string Keys => Path.Combine(store.DirectoryPath, "keys");
    private static IPAddress Address => IPAddress.Loopback;

    public WebRemoteCertificateProfileTests() => store = new WebRemoteCertificateStore(AppPaths.Create(root));

    [Fact]
    public void ExistingDpapiEnvelopeLoadsAndRotationRemainsCompatibleWithTheOriginalProtector()
    {
        var protector = CreateOriginalProtector();
        using var key = RSA.Create(2048);
        using var certificate = CreateCertificate(key, "valid");
        Install(protector, certificate);
        var before = store.Fingerprint(Address);
        Assert.Equal(certificate.GetCertHashString(HashAlgorithmName.SHA256), before);
        Assert.Equal(certificate.RawData, store.ExportPublic(Address));
        store.Generate(Address);
        var after = store.Fingerprint(Address);
        Assert.NotEqual(before, after);
        var raw = protector.Unprotect(File.ReadAllBytes(store.CertificatePath));
        try
        {
            using var rotated = X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.EphemeralKeySet);
            Assert.Equal(after, rotated.GetCertHashString(HashAlgorithmName.SHA256));
        }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    [Theory]
    [InlineData("client-only")]
    [InlineData("missing-eku")]
    [InlineData("ca")]
    [InlineData("missing-constraints")]
    [InlineData("missing-usage")]
    [InlineData("no-signature")]
    [InlineData("key-signing")]
    [InlineData("second-ip")]
    [InlineData("no-san")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("weak-key")]
    public void AProtectedEnvelopeWithTheWrongServerProfileCannotBeUsedOrAdvertised(string problem)
    {
        var protector = CreateOriginalProtector();
        using var key = RSA.Create(problem == "weak-key" ? 1024 : 2048);
        using var certificate = CreateCertificate(key, problem);
        Install(protector, certificate);
        Reject(() => store.Load(Address), Mismatch);
        Reject(() => store.Fingerprint(Address), Mismatch);
        Reject(() => store.ExportPublic(Address), Mismatch);
    }

    [Fact]
    public void AnOversizedEnvelopeOrKeyRingEntryBlocksUseAndReadingDoesNotReplaceMissingKeys()
    {
        store.Generate(Address);
        var original = File.ReadAllBytes(store.CertificatePath);
        File.WriteAllBytes(store.CertificatePath, new byte[65_537]);
        Reject(() => store.Load(Address));
        File.WriteAllBytes(store.CertificatePath, original);
        var keyFile = Assert.Single(Directory.GetFiles(Keys, "*.xml"));
        File.WriteAllBytes(keyFile, new byte[65_537]);
        Reject(() => store.Load(Address));
        Reject(() => store.Generate(Address));
        Assert.Equal(original, File.ReadAllBytes(store.CertificatePath));
        File.Delete(keyFile);
        Reject(() => store.Load(Address));
        Assert.Empty(Directory.GetFiles(Keys));
    }

    [Fact]
    public void RotationIgnoresTheLegacyTemporaryNameAndPreservesTheCurrentCertificateOnFailure()
    {
        store.Generate(Address);
        var foreign = Path.Combine(root, "unrelated");
        File.WriteAllText(foreign, "preserve");
        Assert.True(CreateHardLinkW(store.CertificatePath + ".tmp", foreign, IntPtr.Zero));
        var first = store.Fingerprint(Address);
        store.Generate(Address);
        Assert.NotEqual(first, store.Fingerprint(Address));
        Assert.Equal("preserve", File.ReadAllText(foreign));
        Assert.Equal("preserve", File.ReadAllText(store.CertificatePath + ".tmp"));
        var original = File.ReadAllBytes(store.CertificatePath);
        var files = Directory.GetFiles(store.DirectoryPath).Order().ToArray();
        using (File.Open(store.CertificatePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Reject(() => store.Generate(Address));
        Assert.Equal(original, File.ReadAllBytes(store.CertificatePath));
        Assert.Equal(files, Directory.GetFiles(store.DirectoryPath).Order().ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkedEnvelopeOrKeyRingEntryIsRejectedWithoutReplacingTheOriginal(bool keyFile)
    {
        store.Generate(Address);
        var original = File.ReadAllBytes(store.CertificatePath);
        var path = keyFile ? Assert.Single(Directory.GetFiles(Keys, "*.xml")) : store.CertificatePath;
        var other = Path.Combine(root, "alias");
        Assert.True(CreateHardLinkW(other, path, IntPtr.Zero));
        Reject(() => store.Load(Address));
        Reject(() => store.Generate(Address));
        Assert.Equal(original, File.ReadAllBytes(store.CertificatePath));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(other));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectoryJunctionsCannotRedirectStorageOrChangeTheTargetsAcl(bool keyDirectory)
    {
        store.Generate(Address);
        var link = keyDirectory ? Keys : store.DirectoryPath;
        Directory.Move(link, Path.Combine(root, "original"));
        var target = Directory.CreateDirectory(Path.Combine(root, "other"));
        var acl = target.GetAccessControl().GetSecurityDescriptorBinaryForm();
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "New-Item -ItemType Junction -Path $env:MTD_LINK -Target $env:MTD_TARGET -ErrorAction Stop | Out-Null" }
        };
        start.Environment["MTD_LINK"] = link;
        start.Environment["MTD_TARGET"] = target.FullName;
        using var child = Process.Start(start)!;
        await child.WaitForExitAsync();
        Assert.Equal(0, child.ExitCode);
        try
        {
            Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
            Reject(() => store.Load(Address));
            Reject(() => store.Generate(Address));
            Assert.Empty(target.GetFileSystemInfos());
            Assert.Equal(acl, target.GetAccessControl().GetSecurityDescriptorBinaryForm());
        }
        finally { Directory.Delete(link, recursive: false); }
    }

    // Reproduce the original store format independently of the new writer.
    private IDataProtector CreateOriginalProtector()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new DirectorySecurity();
        acl.SetOwner(identity.User!);
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { identity.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(store.DirectoryPath).SetAccessControl(acl);
        return DataProtectionProvider.Create(new DirectoryInfo(Keys), options =>
            options.SetApplicationName("ModernTubeDownloader.WebRemote").ProtectKeysWithDpapi()).CreateProtector("certificate.v1");
    }

    private void Install(IDataProtector protector, X509Certificate2 certificate)
    {
        var raw = certificate.Export(X509ContentType.Pkcs12);
        try { File.WriteAllBytes(store.CertificatePath, protector.Protect(raw)); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    private static X509Certificate2 CreateCertificate(RSA key, string problem)
    {
        var request = new CertificateRequest("CN=synthetic-server", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(Address);
        san.AddDnsName("localhost");
        if (problem == "second-ip") san.AddIpAddress(IPAddress.Parse("192.168.10.1"));
        if (problem != "no-san") request.CertificateExtensions.Add(san.Build());
        if (problem != "missing-constraints")
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(problem == "ca", false, 0, true));
        var usage = X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.DigitalSignature;
        if (problem == "no-signature") usage &= ~X509KeyUsageFlags.DigitalSignature;
        if (problem == "key-signing") usage |= X509KeyUsageFlags.KeyCertSign;
        if (problem != "missing-usage") request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        if (problem != "missing-eku")
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new(problem == "client-only" ? "1.3.6.1.5.5.7.3.2" : "1.3.6.1.5.5.7.3.1") }, true));
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddHours(problem == "future" ? 1 : -2), now.AddHours(problem == "expired" ? -1 : 2));
    }

    private static void Reject(Action operation, string key = Corrupt)
    {
        var error = Assert.Throws<WebRemoteCertificateException>(operation);
        Assert.Equal(key, error.MessageKey);
        Assert.Null(error.InnerException);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
