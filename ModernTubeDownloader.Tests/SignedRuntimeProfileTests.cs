using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class SignedRuntimeProfileTests
{
    [Fact]
    public async Task PersistsGenerationRotationAndWithdrawalsAcrossOfflineExpiry()
    {
        var root = Directory.CreateTempSubdirectory("mtd-signed-profile-").FullName;
        using var first = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rotated = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new TestClock(new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
        var rings = new[] { Pin(first, "old", 1, 1), Pin(rotated, "new", 2, 10) };
        var path = Path.Combine(root, "profile.json");
        var previousDigest = YtDlpSubtitlePolicy.WindowsX64Sha256;
        var profile = new YtDlpProfileManifest(1, "old", 1, clock.UtcNow, clock.UtcNow.AddDays(1),
            YtDlpOptionCatalog.ReviewedLegacy.Identity,
            [new("2026.12.13", "x64", "windows-x64-official", new string('b', 64), [YtDlpMediaPolicy.Id], ["fixture.vod"])],
            [previousDigest], []);
        try
        {
            var store = new YtDlpSignedRuntimeProfiles(path, rings, clock);
            Assert.True(await Accept(store, profile, first));
            Assert.False(await Accept(store, profile, first));
            Assert.Contains((await store.ReadAsync(default)).Approved, item => item.Version == "2026.12.13");
            Assert.DoesNotContain((await store.ReadAsync(default)).Approved, item => item.Sha256 == previousDigest);

            var signed = Sign(profile, first);
            signed.Payload[^1] ^= 1;
            using var tampered = Encode(signed);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.AcceptAsync(tampered, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => Accept(store, profile with { Generation = 2 }, first));
            var next = profile with { KeyId = "new", Generation = 2, ExpiresAt = clock.UtcNow.AddDays(2) };
            await Assert.ThrowsAsync<InvalidDataException>(() => Accept(store, next with { WithdrawnSha256 = [] }, rotated));
            await Assert.ThrowsAsync<InvalidDataException>(() => Accept(store, next with
                { Releases = [profile.Releases[0] with { Policies = ["unimplemented"] }] }, rotated));
            Assert.True(await Accept(store, next, rotated));
            await Assert.ThrowsAsync<InvalidDataException>(() => Accept(store, profile, first));

            await File.WriteAllTextAsync(path + ".tmp", "interrupted write");
            clock.UtcNow = clock.UtcNow.AddDays(3);
            var offline = await new YtDlpSignedRuntimeProfiles(path, rings, clock).ReadAsync(default);
            Assert.True(offline.Withdrawn(previousDigest));
            Assert.DoesNotContain(offline.Approved, item => item.Version == "2026.12.13");
            await File.WriteAllTextAsync(path, "{}");
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(default));
        }
        finally { Directory.Delete(root, true); }
    }

    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    internal static YtDlpProfileKey Pin(ECDsa key, string id, long first, long last) =>
        new(id, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), first, last);

    internal static async Task<bool> Accept(YtDlpSignedRuntimeProfiles store, YtDlpProfileManifest profile, ECDsa key)
    {
        using var envelope = Encode(Sign(profile, key));
        return await store.AcceptAsync(envelope, default);
    }

    private static MemoryStream Encode(YtDlpProfileEnvelope envelope) => new(JsonSerializer.SerializeToUtf8Bytes(envelope, json));

    private static YtDlpProfileEnvelope Sign(YtDlpProfileManifest profile, ECDsa key)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(profile, json);
        return new(profile.KeyId, payload, key.SignData(payload, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
