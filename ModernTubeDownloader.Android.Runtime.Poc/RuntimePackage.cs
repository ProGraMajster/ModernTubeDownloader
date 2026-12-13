using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Android.Content;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Android.Runtime.Poc;

internal sealed record PackManifest(string Abi, int MinSdk, string Python, string YtDlp, string Ejs,
    string QuickJs, string Ffmpeg, string RuntimeSha256, string CatalogSha256, Dictionary<string, string> Native);

internal sealed record RuntimePackage(PackManifest Manifest, string Fingerprint, string Payload, string NativeDirectory,
    YtDlpOptionCatalog Catalog, long VerifiedBytes, long PreparationMs)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static RuntimePackage Prepare(Context context)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var description = context.Assets!.Open("runtime.json");
        using var descriptionData = new MemoryStream();
        description.CopyTo(descriptionData);
        var descriptionBytes = descriptionData.ToArray();
        var manifest = JsonSerializer.Deserialize<PackManifest>(descriptionBytes, Json)
            ?? throw new InvalidDataException("MISSING_MANIFEST");
        if (!ValidDigest(manifest.RuntimeSha256) || !ValidDigest(manifest.CatalogSha256) ||
            manifest.Abi is not ("arm64-v8a" or "x86_64") ||
            !global::Android.OS.Build.SupportedAbis!.Contains(manifest.Abi) ||
            (int)global::Android.OS.Build.VERSION.SdkInt < manifest.MinSdk ||
            !manifest.Native.ContainsKey("libmtdworker.so"))
            throw new InvalidDataException("UNSUPPORTED_RUNTIME_PACKAGE");

        var native = context.ApplicationInfo!.NativeLibraryDir!;
        long verified = 0;
        foreach (var (name, expected) in manifest.Native)
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".so", StringComparison.Ordinal) || !ValidDigest(expected))
                throw new InvalidDataException("INVALID_NATIVE_ENTRY");
            using var binary = File.OpenRead(Path.Combine(native, name));
            verified += binary.Length;
            Verify(binary, expected);
        }

        using var catalogAsset = context.Assets.Open("android-options.json");
        using var catalogData = new MemoryStream();
        catalogAsset.CopyTo(catalogData);
        catalogData.Position = 0;
        Verify(catalogData, manifest.CatalogSha256);
        catalogData.Position = 0;
        var catalog = YtDlpOptionCatalog.Read(catalogData);

        var folder = Path.Combine(context.FilesDir!.AbsolutePath, "runtime", manifest.RuntimeSha256);
        var complete = Path.Combine(folder, ".complete");
        if (!File.Exists(complete))
        {
            Directory.CreateDirectory(folder);
            var packed = Path.Combine(context.CacheDir!.AbsolutePath, $"runtime-{Guid.NewGuid():N}.zip");
            try
            {
                using (var asset = context.Assets.Open("runtime.zip"))
                using (var destination = File.Create(packed))
                    asset.CopyTo(destination);
                using var input = File.OpenRead(packed);
                verified += input.Length;
                Verify(input, manifest.RuntimeSha256);
                input.Position = 0;
                using var zip = new ZipArchive(input);
                if (zip.Entries.Count > 10_000 || zip.Entries.Sum(entry => entry.Length) > 160 * 1024 * 1024)
                    throw new InvalidDataException("PAYLOAD_LIMIT");
                var canonical = folder + Path.DirectorySeparatorChar;
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    var target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                    if (!target.StartsWith(canonical, StringComparison.Ordinal))
                        throw new InvalidDataException("INVALID_PAYLOAD_PATH");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
                File.WriteAllText(complete, manifest.RuntimeSha256);
            }
            finally { File.Delete(packed); }
        }
        return new(manifest, Convert.ToHexStringLower(SHA256.HashData(descriptionBytes)), folder,
            native, catalog, verified, clock.ElapsedMilliseconds);
    }

    private static bool ValidDigest(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);

    private static void Verify(Stream stream, string expected)
    {
        if (!Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(expected, StringComparison.Ordinal))
            throw new InvalidDataException("RUNTIME_HASH_MISMATCH");
    }
}
