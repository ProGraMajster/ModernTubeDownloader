using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Android.Content;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Android.Runtime;

internal sealed record PackManifest(string Abi, int MinSdk, string Python, string YtDlp, string Ejs,
    string QuickJs, string Ffmpeg, string RuntimeSha256, string CatalogSha256, Dictionary<string, string> Native);

internal sealed record RuntimePackage(PackManifest Manifest, string Fingerprint, string Payload, string NativeDirectory,
    YtDlpOptionCatalog Catalog, long VerifiedBytes, long PreparationMs)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static RuntimePackage Prepare(Context context)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var description = OpenAsset(context, "runtime.json", "MISSING_RUNTIME_MANIFEST");
        using var descriptionData = new MemoryStream();
        description.CopyTo(descriptionData);
        var descriptionBytes = descriptionData.ToArray();
        var manifest = JsonSerializer.Deserialize<PackManifest>(descriptionBytes, Json)
            ?? throw new InvalidDataException("MISSING_MANIFEST");
        if (!ValidDigest(manifest.RuntimeSha256) || !ValidDigest(manifest.CatalogSha256) ||
            manifest.Abi is not ("arm64-v8a" or "x86_64") ||
            !global::Android.OS.Build.SupportedAbis!.Contains(manifest.Abi) ||
            (int)global::Android.OS.Build.VERSION.SdkInt < manifest.MinSdk ||
            manifest.Native is null)
            throw new InvalidDataException("UNSUPPORTED_RUNTIME_PACKAGE");

        var native = context.ApplicationInfo!.NativeLibraryDir!;
        foreach (var (file, code) in new (string, string)[]
        {
            ("libmtdworker.so", "MISSING_NATIVE_WORKER"),
            ("libpython3.14.so", "MISSING_PYTHON"),
            ("libffmpeg.so", "MISSING_FFMPEG"),
            ("libffprobe.so", "MISSING_FFPROBE"),
            ("libmtdqjs.so", "MISSING_QUICKJS")
        })
            if (!manifest.Native.ContainsKey(file) || !File.Exists(Path.Combine(native, file)))
                throw new InvalidDataException(code);

        long verified = 0;
        foreach (var (name, expected) in manifest.Native)
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".so", StringComparison.Ordinal) || !ValidDigest(expected))
                throw new InvalidDataException("INVALID_NATIVE_ENTRY");
            using var binary = File.OpenRead(Path.Combine(native, name));
            verified += binary.Length;
            Verify(binary, expected);
        }

        using var catalogAsset = OpenAsset(context, "android-options.json", "MISSING_OPTION_CATALOG");
        using var catalogData = new MemoryStream();
        catalogAsset.CopyTo(catalogData);
        catalogData.Position = 0;
        Verify(catalogData, manifest.CatalogSha256);
        catalogData.Position = 0;
        var catalog = YtDlpOptionCatalog.Read(catalogData);

        var folder = Path.Combine(context.FilesDir!.AbsolutePath, "runtime", manifest.RuntimeSha256);
        var complete = Path.Combine(folder, ".complete");
        if (!File.Exists(complete) || File.ReadAllText(complete) != manifest.RuntimeSha256 ||
            !File.Exists(Path.Combine(folder, "poc_worker.py")) ||
            !File.Exists(Path.Combine(folder, "packages", "yt_dlp", "__init__.py")) ||
            !File.Exists(Path.Combine(folder, "packages", "yt_dlp_ejs", "__init__.py")))
        {
            Directory.CreateDirectory(folder);
            File.Delete(complete);
            var packed = Path.Combine(context.CacheDir!.AbsolutePath, $"runtime-{Guid.NewGuid():N}.zip");
            try
            {
                using (var asset = OpenAsset(context, "runtime.zip", "MISSING_RUNTIME_PAYLOAD"))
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

    private static Stream OpenAsset(Context context, string file, string code)
    {
        try { return context.Assets!.Open(file); }
        catch (Java.IO.FileNotFoundException error) { throw new InvalidDataException(code, error); }
        catch (FileNotFoundException error) { throw new InvalidDataException(code, error); }
    }

    private static bool ValidDigest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    private static void Verify(Stream stream, string expected)
    {
        if (!Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(expected, StringComparison.Ordinal))
            throw new InvalidDataException("RUNTIME_HASH_MISMATCH");
    }
}
