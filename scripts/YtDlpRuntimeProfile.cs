using System.Security.Cryptography;
using System.Text.Json;

if (args is ["generate", var catalogPath, var signer, var generationText, var output] &&
    long.TryParse(generationText, out var generation) && generation > 0)
{
    using var catalog = JsonDocument.Parse(File.ReadAllBytes(catalogPath));
    var now = DateTimeOffset.UtcNow;
    var commit = catalog.RootElement.GetProperty("upstreamCommit").GetString();
    var parserSha256 = catalog.RootElement.GetProperty("sourceSha256").GetString();
    Create(output, writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("keyId", signer);
        writer.WriteNumber("generation", generation);
        writer.WriteString("issuedAt", now);
        writer.WriteString("expiresAt", now.AddDays(30));
        writer.WriteStartObject("catalog");
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("upstreamCommit", commit);
        writer.WriteString("parserSha256", parserSha256);
        writer.WriteEndObject();
        foreach (var name in new[] { "releases", "withdrawnSha256", "withdrawnVersions" })
        {
            writer.WriteStartArray(name);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    });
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
    Create(envelopeFile, writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("keyId", id);
        writer.WriteBase64String("payload", payload);
        writer.WriteBase64String("signature", signature);
        writer.WriteEndObject();
    });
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

static void Create(string path, Action<Utf8JsonWriter> write)
{
    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
    write(writer);
    writer.Flush();
    output.Flush(flushToDisk: true);
}
