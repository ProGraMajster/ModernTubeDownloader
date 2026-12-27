using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class ClientCertificateSelectionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("mtd-client-pem-").FullName;
    private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
    private string Certificate => Path.Combine(root, "local-client.pem");
    private string Key => Path.Combine(root, "local-private-key.pem");

    public ClientCertificateSelectionTests() => AuthenticationFiles.EnsurePrivateDirectory(root);

    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccessLifetime03SchannelFailureAfterImportReleasesTemporaryKey(bool combined)
    {
        WritePair(combined: combined, encrypted: true);
        var originals = Directory.GetFiles(root).ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        using var selection = ClientCertificateSelection.Select(Certificate, combined ? null : Key, password);
        CngProvider? provider = null;
        string? keyName = null;
        void FailAfterImport()
        {
            using var imported = SourceAuthorization.OpenForSchannel(selection);
            using var privateKey = Assert.IsType<ECDsaCng>(imported.GetECDsaPrivateKey());
            provider = privateKey.Key.Provider;
            keyName = privateKey.Key.KeyName;
            Assert.NotNull(provider);
            Assert.NotNull(keyName);
            Assert.True(CngKey.Exists(keyName, provider));
            throw new IOException("Synthetic failure after import.");
        }
        Assert.Throws<IOException>(FailAfterImport);
        Assert.False(CngKey.Exists(keyName!, provider!));
        Refused(() => selection.Open());

        const string address = "https://check.example.test/clip.mp4";
        using var identity = SourceAuthorization.MutualTls(address, Certificate, combined ? null : Key, password);
        var calls = 0;
        SocketsHttpHandler FailTransport()
        {
            calls++;
            throw new IOException(password);
        }
        var messages = new List<string>();
        Assert.Equal(SourceAccessResult.Failed, await identity.CheckAsync(address, () => true, default, FailTransport, messages.Add));
        Assert.Equal(SourceAccessResult.Blocked, await identity.CheckAsync(address, () => true, default, FailTransport, messages.Add));
        Assert.Equal(1, calls);
        Assert.DoesNotContain(messages, message => message.Contains(password) || message.Contains(root));
        Assert.Equal(originals.Keys.Order(), Directory.GetFiles(root).Order());
        foreach (var (file, digest) in originals) Assert.Equal(digest, SHA256.HashData(await File.ReadAllBytesAsync(file)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void EphemeralCombinedOrSeparatePairOpensWithoutPersistingAnotherFile(bool combined, bool encrypted)
    {
        var thumbprint = WritePair(combined: combined, encrypted: encrypted);
        var original = Directory.GetFiles(root).ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        using var selection = ClientCertificateSelection.Select(Certificate, combined ? null : Key, encrypted ? password : "");
        Assert.Equal("{}", System.Text.Json.JsonSerializer.Serialize(selection));
        Assert.DoesNotContain(root, selection.ToString());
        using var opened = selection.Open();
        Refused(() => selection.Open());
        selection.Dispose();
        Refused(() => selection.Open());
        Assert.Equal(thumbprint, opened.Thumbprint);
        Assert.True(opened.HasPrivateKey);
        using var privateKey = opened.GetECDsaPrivateKey();
        Assert.NotNull(privateKey);
        if (privateKey is ECDsaCng cng) Assert.True(cng.Key.IsEphemeral);
        Assert.Equal(original.Keys.Order(), Directory.GetFiles(root).Order());
        foreach (var (file, digest) in original)
            Assert.Equal(digest, SHA256.HashData(File.ReadAllBytes(file)));
    }

    [Fact]
    public void RsaPemWithAnEmbeddedTraditionalKeyIsAccepted()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=synthetic-client", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = Create(request);
        File.WriteAllText(Certificate, key.ExportRSAPrivateKeyPem() + "\n" + certificate.ExportCertificatePem());
        using var selection = ClientCertificateSelection.Select(Certificate);
        using var opened = selection.Open();
        using var rsa = opened.GetRSAPrivateKey();
        Assert.NotNull(rsa);
        Assert.Equal(certificate.Thumbprint, opened.Thumbprint);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("ca")]
    [InlineData("no-eku")]
    [InlineData("server-only")]
    [InlineData("no-signature")]
    [InlineData("cert-signing")]
    public void RejectsUnusableOrAmbiguousClientUsage(string problem)
    {
        WritePair(problem);
        Refused(() => ClientCertificateSelection.Select(Certificate, Key));
    }

    [Fact]
    public void RequiresMatchingCompleteInputsAndOnlyTheExpectedPemBlocks()
    {
        WritePair();
        var leaf = File.ReadAllText(Certificate);
        var privateKey = File.ReadAllText(Key);
        Refused(() => ClientCertificateSelection.Select(Certificate));
        Refused(() => ClientCertificateSelection.Select(Key));
        Refused(() => ClientCertificateSelection.Select(Certificate, Key, password));
        Refused(() => ClientCertificateSelection.Select("local-client.pem", Key));
        Refused(() => ClientCertificateSelection.Select(Certificate, Key + ":alternate"));
        Refused(() => ClientCertificateSelection.Select(Certificate, Path.Combine(root, "missing.pem")));
        foreach (var invalid in new[] { "", leaf + "\n" + leaf, leaf + "\n" + privateKey, "unexpected\n" + leaf,
                     leaf + "\n-----BEGIN PRIVATE KEY-----", leaf + "\0", leaf + new string(' ', 65536) })
        {
            File.WriteAllText(Certificate, invalid);
            Refused(() => ClientCertificateSelection.Select(Certificate, Key));
        }
        File.WriteAllText(Certificate, leaf);
        File.WriteAllText(Key, privateKey + "\n" + privateKey);
        Refused(() => ClientCertificateSelection.Select(Certificate, Key));
        using var different = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(Key, different.ExportPkcs8PrivateKeyPem());
        Refused(() => ClientCertificateSelection.Select(Certificate, Key));
    }

    [Fact]
    public void EncryptedInputNeedsTheRightPasswordAndBoundedWork()
    {
        WritePair(encrypted: true);
        Refused(() => ClientCertificateSelection.Select(Certificate, Key));
        Refused(() => ClientCertificateSelection.Select(Certificate, Key, password + "x"));
        Refused(() => ClientCertificateSelection.Select(Certificate, Key, new string('x', 1025)));
        WritePair(encrypted: true, iterations: 1_000_001);
        Refused(() => ClientCertificateSelection.Select(Certificate, Key, password));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RechecksIdentityAndContentsEvenWhenLengthAndTimestampArePreserved(bool changeKey)
    {
        WritePair();
        var file = changeKey ? Key : Certificate;
        File.AppendAllText(file, "\n");
        var original = File.ReadAllBytes(file);
        var timestamp = File.GetLastWriteTimeUtc(file);
        using var selection = ClientCertificateSelection.Select(Certificate, Key);
        using (var writer = File.OpenWrite(file))
        {
            writer.Position = original.Length - 1;
            writer.WriteByte((byte)' ');
        }
        File.SetLastWriteTimeUtc(file, timestamp);
        Refused(() => selection.Open());
        File.WriteAllBytes(file, original);
        Refused(() => selection.Open());
        using var missing = ClientCertificateSelection.Select(Certificate, Key);
        using var replacement = ClientCertificateSelection.Select(Certificate, Key);
        File.Move(file, file + ".original");
        Refused(() => missing.Open());
        File.WriteAllBytes(file, original);
        File.SetLastWriteTimeUtc(file, timestamp);
        Refused(() => replacement.Open());
    }

    [Fact]
    public void RevokedReadAccessAndAdditionalHardLinksBlockAnApprovedKey()
    {
        WritePair();
        using var selection = ClientCertificateSelection.Select(Certificate, Key);
        using var user = WindowsIdentity.GetCurrent();
        var file = new FileInfo(Key);
        var rules = file.GetAccessControl();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.ReadData, AccessControlType.Deny);
        rules.AddAccessRule(deny);
        file.SetAccessControl(rules);
        try
        {
            Refused(() => ClientCertificateSelection.Select(Certificate, Key));
            Refused(() => selection.Open());
        }
        finally
        {
            rules.RemoveAccessRuleSpecific(deny);
            file.SetAccessControl(rules);
        }
        Refused(() => selection.Open());
        using var restored = ClientCertificateSelection.Select(Certificate, Key);
        Assert.True(CreateHardLinkW(Key + ".alias", Key, IntPtr.Zero));
        Refused(() => restored.Open());
        Refused(() => ClientCertificateSelection.Select(Certificate, Key));
    }

    [Fact]
    public async Task ReparsePointCannotRedirectTheSelectedKey()
    {
        WritePair();
        var current = Directory.CreateDirectory(Path.Combine(root, "input")).FullName;
        var moved = Path.Combine(root, "moved");
        var selectedKey = Path.Combine(current, "identity.key");
        File.Move(Key, selectedKey);
        using var selection = ClientCertificateSelection.Select(Certificate, selectedKey);
        Directory.Move(current, moved);
        // A junction works even on Windows hosts without symbolic-link privileges.
        var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "New-Item -ItemType Junction -Path $env:MTD_LINK -Target $env:MTD_TARGET -ErrorAction Stop | Out-Null" } };
        start.Environment["MTD_LINK"] = current;
        start.Environment["MTD_TARGET"] = moved;
        using var child = Process.Start(start)!;
        await child.WaitForExitAsync();
        Assert.Equal(0, child.ExitCode);
        try
        {
            Assert.True(File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint));
            Refused(() => selection.Open());
            Refused(() => ClientCertificateSelection.Select(Certificate, selectedKey));
        }
        finally { Directory.Delete(current, false); }
    }

    private string WritePair(string? problem = null, bool combined = false, bool encrypted = false, int iterations = 10_000)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = Create(new CertificateRequest("CN=synthetic-client", key, HashAlgorithmName.SHA256), problem);
        var privateKey = encrypted
            ? key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, iterations))
            : key.ExportPkcs8PrivateKeyPem();
        File.WriteAllText(Certificate, certificate.ExportCertificatePem() + (combined ? "\n" + privateKey : ""));
        if (!combined) File.WriteAllText(Key, privateKey);
        return certificate.Thumbprint;
    }

    private static X509Certificate2 Create(CertificateRequest request, string? problem = null)
    {
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(problem == "ca", false, 0, true));
        if (problem != "no-eku")
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid(problem == "server-only" ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2") }, false));
        var usage = problem switch
        {
            "no-signature" => X509KeyUsageFlags.NonRepudiation,
            "cert-signing" => X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign,
            _ => X509KeyUsageFlags.DigitalSignature
        };
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddHours(problem == "future" ? 1 : -2), now.AddHours(problem == "expired" ? -1 : 2));
    }

    private static void Refused(Action operation)
    {
        var error = Assert.Throws<InvalidDataException>(operation);
        Assert.Equal("Authentication.ClientCertificateInvalid", error.Message);
        Assert.Null(error.InnerException);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    public void Dispose() => Directory.Delete(root, true);
}
