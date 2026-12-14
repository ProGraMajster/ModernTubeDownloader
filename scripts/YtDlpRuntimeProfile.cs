using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
if (args is ["generate", var catalogPath, var signer, var generationText, var output] &&
    long.TryParse(generationText, out var generation) && generation > 0)
{
    using var catalog = JsonDocument.Parse(File.ReadAllBytes(catalogPath));
    var now = DateTimeOffset.UtcNow;
    Create(output, JsonSerializer.SerializeToUtf8Bytes(new
    {
        schemaVersion = 1, keyId = signer, generation, issuedAt = now, expiresAt = now.AddDays(30),
        catalog = new { schemaVersion = 1, upstreamCommit = catalog.RootElement.GetProperty("upstreamCommit"),
            parserSha256 = catalog.RootElement.GetProperty("sourceSha256") },
        releases = Array.Empty<object>(), withdrawnSha256 = Array.Empty<string>(), withdrawnVersions = Array.Empty<string>()
    }, json));
    return 0;
}
if (args is ["sign", var draft, var privatePem, var envelopeFile])
{
    var payload = File.ReadAllBytes(draft);
    if (payload.Length > 128 * 1024) throw new InvalidDataException("Profile payload exceeds 128 KiB.");
    using var parsed = JsonDocument.Parse(payload);
    var id = parsed.RootElement.GetProperty("keyId").GetString();
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(privatePem));
    RequireP256(key);
    var signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    Create(envelopeFile, JsonSerializer.SerializeToUtf8Bytes(new { keyId = id, payload, signature }, json));
    return 0;
}
if (args is ["verify", var envelope, var publicPem])
{
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(publicPem));
    RequireP256(key);
    using var parsed = JsonDocument.Parse(File.ReadAllBytes(envelope));
    var fields = parsed.RootElement;
    var payload = fields.GetProperty("payload").GetBytesFromBase64();
    using var manifest = JsonDocument.Parse(payload);
    var valid = key.VerifyData(payload, fields.GetProperty("signature").GetBytesFromBase64(), HashAlgorithmName.SHA256,
        DSASignatureFormat.IeeeP1363FixedFieldConcatenation) && fields.GetProperty("keyId").GetString() ==
        manifest.RootElement.GetProperty("keyId").GetString();
    Console.WriteLine(valid ? "Signature valid. Runtime acceptance also checks schema, trust generation, expiry and policy." : "Invalid signature.");
    return valid ? 0 : 1;
}
Console.Error.WriteLine("Use generate <catalog.json> <key-id> <generation> <draft.json>, sign <draft> <private.pem> <envelope>, or verify <envelope> <public.pem>.");
return 2;

static void RequireP256(ECDsa key)
{
    if (key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
        throw new InvalidDataException("Use an existing ECDSA P-256 key.");
}

static void Create(string path, byte[] bytes)
{
    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    output.Write(bytes);
    output.Flush(flushToDisk: true);
}
