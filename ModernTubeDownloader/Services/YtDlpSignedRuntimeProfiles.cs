using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record YtDlpProfileKey(string Id, string SubjectPublicKeyInfo, long FirstGeneration, long LastGeneration);
internal sealed record YtDlpProfileEnvelope(string KeyId, byte[] Payload, byte[] Signature);
internal sealed record YtDlpProfileRelease(string Version, string Architecture, string Variant, string Sha256,
    string[] Policies, string[] Qualification);
internal sealed record YtDlpProfileManifest(int SchemaVersion, string KeyId, long Generation,
    DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, YtDlpCatalogIdentity Catalog,
    YtDlpProfileRelease[] Releases, string[] WithdrawnSha256, string[] WithdrawnVersions);

internal sealed record YtDlpRuntimeTrust(ImmutableArray<YtDlpReviewedRelease> Releases,
    ImmutableHashSet<string> WithdrawnSha256, ImmutableHashSet<string> WithdrawnVersions)
{
    internal static YtDlpRuntimeTrust Embedded { get; } = new(YtDlpReviewedReleases.Windows,
        ImmutableHashSet<string>.Empty, ImmutableHashSet<string>.Empty);

    internal bool Withdrawn(string digest, string? version = null) =>
        WithdrawnSha256.Contains(digest) || version is not null && WithdrawnVersions.Contains(version) ||
        YtDlpReviewedReleases.IsWithdrawn(digest);

    internal IEnumerable<YtDlpReviewedRelease> Approved => Releases.Where(item => !item.Withdrawn && !Withdrawn(item.Sha256, item.Version));
}

internal sealed class YtDlpSignedRuntimeProfiles(string path, IReadOnlyList<YtDlpProfileKey> keys, TimeProvider clock)
{
    // The owner supplies the reviewed public keys before enabling production refresh.
    internal static IReadOnlyList<YtDlpProfileKey> ProductionKeys { get; } = [];
    internal const int MaximumEnvelopeBytes = 256 * 1024;
    internal static Uri ReleaseAsset { get; } = new("https://github.com/ProGraMajster/ModernTubeDownloader/releases/latest/download/yt-dlp-runtime-profile.json");
    private static readonly AtomicJsonFile.PathGateRegistry gates = new();
    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private static readonly ImmutableHashSet<string> allowedPolicies =
        [YtDlpSubtitlePolicy.Id, YtDlpMediaPolicy.Id, YtDlpNetworkPolicy.Id, YtDlpExpertPolicy.Id];

    internal async Task<YtDlpRuntimeTrust> ReadAsync(CancellationToken token)
    {
        if (keys.Count == 0) return YtDlpRuntimeTrust.Embedded;
        using var operation = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        var stored = await ReadCoreAsync(token).ConfigureAwait(false);
        if (stored is null) return YtDlpRuntimeTrust.Embedded;
        var manifest = Verify(stored);
        var additions = manifest.ExpiresAt > clock.GetUtcNow() ? manifest.Releases :
            Array.Empty<YtDlpProfileRelease>();
        return new([.. YtDlpReviewedReleases.Windows, .. additions.Select(release =>
                new YtDlpReviewedRelease(release.Version, release.Architecture, release.Variant, release.Sha256,
                    release.Policies.ToImmutableHashSet(StringComparer.Ordinal)))],
            manifest.WithdrawnSha256.ToImmutableHashSet(StringComparer.OrdinalIgnoreCase),
            manifest.WithdrawnVersions.ToImmutableHashSet(StringComparer.Ordinal));
    }

    internal async Task<bool> AcceptAsync(Stream source, CancellationToken token)
    {
        var bytes = await ReadBoundedAsync(source, token).ConfigureAwait(false);
        var next = Parse<YtDlpProfileEnvelope>(bytes);
        var manifest = Verify(next);
        using var operation = await gates.AcquireAsync(path, token).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        if (manifest.IssuedAt > now.AddMinutes(5) || manifest.ExpiresAt <= now)
            throw new InvalidDataException("Runtime profile is outside its acceptance window.");
        var previous = await ReadCoreAsync(token).ConfigureAwait(false);
        if (previous is not null)
        {
            var old = Verify(previous);
            if (old.Generation == manifest.Generation && previous.Payload.AsSpan().SequenceEqual(next.Payload))
                return false;
            if (manifest.Generation <= old.Generation || manifest.IssuedAt < old.IssuedAt ||
                old.WithdrawnSha256.Except(manifest.WithdrawnSha256, StringComparer.OrdinalIgnoreCase).Any() ||
                old.WithdrawnVersions.Except(manifest.WithdrawnVersions, StringComparer.Ordinal).Any())
                throw new InvalidDataException("Runtime profile attempts to roll back trust.");
        }
        await AtomicJsonFile.WriteRawJsonAsync(path, Encoding.UTF8.GetString(bytes), token).ConfigureAwait(false);
        return true;
    }

    private async Task<YtDlpProfileEnvelope?> ReadCoreAsync(CancellationToken token)
    {
        OrganizerPathSafety.CheckAncestors(path);
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
            return Parse<YtDlpProfileEnvelope>(await ReadBoundedAsync(file, token).ConfigureAwait(false));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal YtDlpProfileManifest Verify(YtDlpProfileEnvelope envelope)
    {
        var key = keys.SingleOrDefault(entry => entry.Id == envelope.KeyId);
        if (key is null || envelope.Payload is not { Length: > 0 and <= 128 * 1024 } ||
            envelope.Signature is not { Length: 64 })
            throw new InvalidDataException("Untrusted runtime profile signer or envelope.");
        using var ecdsa = ECDsa.Create();
        var spki = Convert.FromBase64String(key.SubjectPublicKeyInfo);
        ecdsa.ImportSubjectPublicKeyInfo(spki, out var length);
        if (length != spki.Length || ecdsa.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7" ||
            !ecdsa.VerifyData(envelope.Payload, envelope.Signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new InvalidDataException("Invalid runtime profile signature.");
        var manifest = Parse<YtDlpProfileManifest>(envelope.Payload);
        if (manifest.SchemaVersion != 1 || manifest.KeyId != envelope.KeyId ||
            manifest.Generation < Math.Max(1, key.FirstGeneration) || manifest.Generation > key.LastGeneration ||
            manifest.ExpiresAt <= manifest.IssuedAt || manifest.ExpiresAt - manifest.IssuedAt > TimeSpan.FromDays(90) ||
            manifest.Catalog != YtDlpOptionCatalog.ReviewedLegacy.Identity || manifest.Releases is not { Length: <= 16 } ||
            manifest.WithdrawnSha256 is not { Length: <= 1024 } || !manifest.WithdrawnSha256.All(Digest) ||
            manifest.WithdrawnVersions is not { Length: <= 512 } || !manifest.WithdrawnVersions.All(ReleaseVersion))
            throw new InvalidDataException("Unsupported runtime profile schema, catalog or generation.");
        var versions = YtDlpReviewedReleases.Windows.Select(release => release.Version).ToHashSet(StringComparer.Ordinal);
        var hashes = YtDlpReviewedReleases.Windows.Select(release => release.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.Releases)
            if (item is null || !ReleaseVersion(item.Version) || item.Architecture != "x64" || item.Variant != "windows-x64-official" ||
                !Digest(item.Sha256) || !versions.Add(item.Version) || !hashes.Add(item.Sha256) ||
                manifest.WithdrawnSha256.Contains(item.Sha256, StringComparer.OrdinalIgnoreCase) || manifest.WithdrawnVersions.Contains(item.Version) ||
                item.Policies is not { Length: > 0 and <= 4 } || !item.Policies.All(allowedPolicies.Contains) ||
                item.Qualification is not { Length: > 0 and <= 16 } || item.Qualification.Any(value =>
                    value is not { Length: > 0 and <= 64 } || !value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-')))
                throw new InvalidDataException("Runtime profile adds an unsupported release or policy.");
        return manifest;
    }

    private static bool Digest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static bool ReleaseVersion(string? value) => value is { Length: > 0 and <= 24 } &&
        Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision == -1;

    private static T Parse<T>(byte[] value) where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(value, new() { MaxDepth = json.MaxDepth });
            CheckNames(document.RootElement);
            return document.RootElement.Deserialize<T>(json) ?? throw new InvalidDataException("Empty runtime profile.");
        }
        catch (JsonException error) { throw new InvalidDataException("Malformed runtime profile.", error); }

        static void CheckNames(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array)
                foreach (var child in node.EnumerateArray()) CheckNames(child);
            if (node.ValueKind != JsonValueKind.Object) return;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate runtime profile field.");
                CheckNames(property.Value);
            }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, CancellationToken token)
    {
        var bytes = new byte[MaximumEnvelopeBytes + 1];
        var count = await source.ReadAtLeastAsync(bytes, bytes.Length, false, token).ConfigureAwait(false);
        if (count > MaximumEnvelopeBytes) throw new InvalidDataException("Runtime profile exceeds its byte limit.");
        return bytes[..count];
    }
}
