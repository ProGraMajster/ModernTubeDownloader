using System.Formats.Asn1;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

/// <summary>One local PEM selection. No store lookup, persisted key, ambient identity or password retention.</summary>
internal sealed class ClientCertificateSelection : IDisposable
{
    private const string InvalidKey = "Authentication.ClientCertificateInvalid";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";
    private readonly Lock gate = new();
    private Pin? certificateFile;
    private Pin? keyFile;
    private X509Certificate2? selected;

    private ClientCertificateSelection(X509Certificate2 selected, Pin certificateFile, Pin? keyFile)
    {
        this.selected = selected;
        this.certificateFile = certificateFile;
        this.keyFile = keyFile;
    }

    internal static ClientCertificateSelection Select(string certificatePath, string? keyPath = null,
        ReadOnlySpan<char> password = default)
    {
        try
        {
            if (password.Length > 1024 || password.Contains('\0')) throw Invalid();
            using var certificate = new Input(certificatePath);
            using var key = keyPath is null ? null : new Input(keyPath);
            var combined = key is null;
            ValidatePem(certificate.Text, expectCertificate: true, expectKey: combined, encrypted: !password.IsEmpty);
            if (key is not null)
                ValidatePem(key.Text, expectCertificate: false, expectKey: true, encrypted: !password.IsEmpty);
            // These span-based APIs check that the private key matches the certificate.
            var identity = password.IsEmpty
                ? X509Certificate2.CreateFromPem(certificate.Text, (key ?? certificate).Text)
                : X509Certificate2.CreateFromEncryptedPem(certificate.Text, (key ?? certificate).Text, password);
            try
            {
                ValidateIdentity(identity);
                return new(identity, certificate.Capture(), key?.Capture());
            }
            catch { identity.Dispose(); throw; }
        }
        catch (Exception error) when (IsInputFailure(error)) { throw Invalid(); }
    }

    // Transfer ownership once. A failed check also consumes the selection.
    internal X509Certificate2 Open()
    {
        lock (gate)
        {
            if (selected is null || certificateFile is null) throw Invalid();
            try
            {
                using var certificate = new Input(certificateFile.Path, certificateFile);
                using var key = keyFile is null ? null : new Input(keyFile.Path, keyFile);
                ValidateIdentity(selected);
                var identity = selected;
                selected = null;
                return identity;
            }
            catch (Exception error) when (IsInputFailure(error)) { throw Invalid(); }
            finally { Clear(); }
        }
    }

    public void Dispose()
    {
        lock (gate) Clear();
    }

    private void Clear()
    {
        selected?.Dispose();
        selected = null;
        if (certificateFile is not null) CryptographicOperations.ZeroMemory(certificateFile.Hash);
        if (keyFile is not null) CryptographicOperations.ZeroMemory(keyFile.Hash);
        certificateFile = keyFile = null;
    }

    private static void ValidateIdentity(X509Certificate2 certificate)
    {
        var now = DateTime.UtcNow;
        var usage = certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault();
        var eku = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().SingleOrDefault();
        var constraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().SingleOrDefault();
        if (!certificate.HasPrivateKey || now < certificate.NotBefore.ToUniversalTime() ||
            now >= certificate.NotAfter.ToUniversalTime() || constraints?.CertificateAuthority == true ||
            eku is null || !eku.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == ClientAuth) ||
            usage is not null && (!usage.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature) ||
                (usage.KeyUsages & (X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign)) != 0))
            throw Invalid();
    }

    private static void ValidatePem(ReadOnlySpan<char> text, bool expectCertificate, bool expectKey, bool encrypted)
    {
        text = text.Trim();
        while (!text.IsEmpty)
        {
            if (!PemEncoding.TryFind(text, out var fields) || fields.Location.Start.Value != 0) throw Invalid();
            var label = text[fields.Label];
            if (expectCertificate && label is "CERTIFICATE") expectCertificate = false;
            else if (expectKey && encrypted && label is "ENCRYPTED PRIVATE KEY")
            {
                ValidateKeyCost(text[fields.Base64Data], fields.DecodedDataLength);
                expectKey = false;
            }
            else if (expectKey && !encrypted && label is "PRIVATE KEY" or "RSA PRIVATE KEY" or "EC PRIVATE KEY")
                expectKey = false;
            else throw Invalid();
            text = text[fields.Location.End..].TrimStart();
        }
        if (expectCertificate || expectKey) throw Invalid();
    }

    // A small encrypted PKCS#8 file can still request unbounded work. Admit only
    // PBES2 with bounded PBKDF2, then leave all key decoding to the platform.
    private static void ValidateKeyCost(ReadOnlySpan<char> base64, int size)
    {
        var data = new byte[size];
        try
        {
            if (!Convert.TryFromBase64Chars(base64, data, out var written) || written != size) throw Invalid();
            var algorithm = new AsnReader(data, AsnEncodingRules.DER).ReadSequence().ReadSequence();
            if (algorithm.ReadObjectIdentifier() != "1.2.840.113549.1.5.13") throw Invalid();
            var kdf = algorithm.ReadSequence().ReadSequence();
            if (kdf.ReadObjectIdentifier() != "1.2.840.113549.1.5.12") throw Invalid();
            var parameters = kdf.ReadSequence();
            if (!parameters.TryReadPrimitiveOctetString(out var salt) || salt.Length > 1024 ||
                !parameters.TryReadInt32(out var iterations) || iterations is < 1 or > 1_000_000) throw Invalid();
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private sealed class Pin(string path, PublicationFileIdentity identity, byte[] hash)
    {
        internal string Path { get; } = path;
        internal PublicationFileIdentity Identity { get; } = identity;
        internal byte[] Hash { get; } = hash;
    }

    // Hold ancestors and both files against substitution through validation.
    private sealed class Input : IDisposable
    {
        private readonly string path;
        private readonly IDisposable directory;
        private readonly SafeFileHandle? handle;
        private readonly PublicationFileIdentity identity;
        private readonly byte[] bytes = [];
        private char[]? text;

        internal Input(string source, Pin? pin = null)
        {
            path = OrganizerPathSafety.LocalPath(source);
            directory = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path) ?? throw Invalid(), false, InvalidKey);
            try
            {
                handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
                identity = PublicationFileIdentity.Read(handle) ?? throw Invalid();
                var length = RandomAccess.GetLength(handle);
                if (!ToolCleanupFile.HasSingleLink(handle) || length is < 1 or > 65536 ||
                    pin is not null && pin.Identity != identity) throw Invalid();
                bytes = new byte[(int)length];
                for (var offset = 0; offset < bytes.Length;)
                {
                    var count = RandomAccess.Read(handle, bytes.AsSpan(offset), offset);
                    if (count == 0) throw Invalid();
                    offset += count;
                }
                if (pin is not null)
                {
                    Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                    SHA256.HashData(bytes, digest);
                    var unchanged = CryptographicOperations.FixedTimeEquals(pin.Hash, digest);
                    CryptographicOperations.ZeroMemory(digest);
                    if (!unchanged) throw Invalid();
                }
                if (!ToolCleanupFile.HasSingleLink(handle)) throw Invalid();
            }
            catch { Dispose(); throw; }
        }

        internal Pin Capture() => new(path, identity, SHA256.HashData(bytes));
        internal ReadOnlySpan<char> Text
        {
            get
            {
                if (text is null)
                {
                    if (!Ascii.IsValid(bytes) || bytes.AsSpan().Contains((byte)0)) throw Invalid();
                    text = Encoding.ASCII.GetChars(bytes);
                }
                return text;
            }
        }

        public void Dispose()
        {
            if (text is not null) CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text.AsSpan()));
            CryptographicOperations.ZeroMemory(bytes);
            handle?.Dispose();
            directory.Dispose();
        }
    }

    private static InvalidDataException Invalid() => new(InvalidKey);
    private static bool IsInputFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or CryptographicException or NotSupportedException or
        FormatException or AsnContentException or System.Security.SecurityException;
}
