using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Updates;

/// <summary>Shared package contract; no GUI, registry, cookie, queue or AppData services.</summary>
public static class UpdatePackageSecurity
{
    public const long MaximumArchiveBytes = 1_000_000_000;
    public const long MaximumExpandedBytes = 1_500_000_000;
    public const int MaximumEntries = 5000;
    internal const string BackupDirectoryName = ".mtd-update-backup";

    internal static string InstallationMutexName(string installation) => @"Global\ModernTubeDownloader.Update." +
        InstallationIdentity(installation);

    private static string InstallationIdentity(string installation) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installation.ToUpperInvariant())));

    internal static IDisposable LockInstallation(string installation)
    {
        var global = new Mutex(false, InstallationMutexName(installation));
        try { Acquire(global); }
        catch { global.Dispose(); throw; }
        try
        {
            // 1.4.0 shipped the same name without the namespace separator.
            var legacy = new Mutex(false, "GlobalModernTubeDownloader.Update." + InstallationIdentity(installation));
            try { Acquire(legacy); }
            catch { legacy.Dispose(); throw; }
            return new InstallationLock(global, legacy);
        }
        catch
        {
            global.ReleaseMutex();
            global.Dispose();
            throw;
        }

        static void Acquire(Mutex mutex)
        {
            try
            {
                if (!mutex.WaitOne(0)) throw new IOException("An update owns this installation.");
            }
            catch (AbandonedMutexException) { }
        }
    }

    private sealed class InstallationLock(Mutex global, Mutex legacy) : IDisposable
    {
        public void Dispose()
        {
            legacy.ReleaseMutex();
            legacy.Dispose();
            global.ReleaseMutex();
            global.Dispose();
        }
    }

    internal enum StartupJournalState { Unknown, InstallationLocked, Unreadable, Incomplete, Invalid, InstallationMismatch }
    internal const string StartupJournalStateKey = "UpdateStartupJournalState";
    private const string ReasonKey = "UpdateDiagnosticReason";

    internal static T WithReason<T>(T error, DiagnosticReason reason) where T : Exception
    {
        error.Data[ReasonKey] = reason;
        return error;
    }

    internal static DiagnosticReason? Reason(Exception? error) => error?.Data[ReasonKey] is DiagnosticReason reason ? reason : null;

    internal static void VerifyStartupInstallation(string installation)
    {
        installation = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installation));
        var state = StartupJournalState.InstallationLocked;
        try
        {
            using var owner = LockInstallation(installation);
            state = StartupJournalState.Unreadable;
            var backup = Path.Combine(installation, BackupDirectoryName);
            try { _ = File.GetAttributes(backup); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            var journal = Path.Combine(backup, "journal.json");
            EnsureNoReparsePoints(journal);
            using var stream = File.OpenRead(journal);
            state = StartupJournalState.Invalid;
            if (stream.Length > 4 * 1024 * 1024) throw new InvalidDataException("Update journal exceeds the limit.");
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var result = document.RootElement;
            if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("Completed", out var completed) ||
                completed.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !result.TryGetProperty("Installation", out var path) ||
                path.ValueKind != JsonValueKind.String || !Path.IsPathFullyQualified(path.GetString()!) ||
                !result.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Array ||
                files.GetArrayLength() > MaximumEntries)
                throw new InvalidDataException("The installation has an invalid update journal.");
            string recordedInstallation;
            try { recordedInstallation = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.GetString()!)); }
            catch (ArgumentException) { throw new InvalidDataException("The update journal contains an invalid installation."); }
            if (!string.Equals(installation, recordedInstallation, StringComparison.OrdinalIgnoreCase))
            {
                state = StartupJournalState.InstallationMismatch;
                throw new InvalidDataException("The update journal belongs to another installation.");
            }
            if (completed.ValueKind == JsonValueKind.False)
            {
                state = StartupJournalState.Incomplete;
                throw new InvalidDataException("The installation has an unfinished update.");
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            error.Data[StartupJournalStateKey] = state;
            throw;
        }
    }
    private static readonly HashSet<string> AllowedDirectories = new(StringComparer.OrdinalIgnoreCase) { "native-host", "updater", "licenses" };
    private static readonly HashSet<string> ForbiddenFiles = new(StringComparer.OrdinalIgnoreCase)
    { "settings.json", "queue.json", "history.json", "live-sessions.json", "cookies.txt", "state.json", "appsettings.json" };
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".exe", ".dll", ".json", ".dat", ".pri", ".png", ".ico", ".md", ".txt", ".config", ".bin", ".nuspec" };

    public static async Task VerifyAsync(string archive, string expectedHash, CancellationToken token = default)
    {
        if (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid SHA-256 checksum.");
        await using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > MaximumArchiveBytes) throw new InvalidDataException("Archive size exceeds the update limit.");
        var hash = await SHA256.HashDataAsync(stream, token);
        if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(expectedHash)))
            throw WithReason(new InvalidDataException("Update checksum mismatch."), DiagnosticReason.UPDATE_PACKAGE_CHECKSUM_MISMATCH);
    }

    internal const string ProductVersionMismatch = "Update package product version does not match the declared release.";

    internal static void VerifyProductVersion(string extracted, string expectedVersion, Action<string?>? observe = null)
    {
        var executable = Path.Combine(extracted, "ModernTubeDownloader.exe");
        EnsureNoReparsePoints(executable);
        var detectedVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        observe?.Invoke(detectedVersion);
        if (!string.Equals(detectedVersion, expectedVersion, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(expectedVersion))
            throw WithReason(new InvalidDataException(ProductVersionMismatch), DiagnosticReason.UPDATE_PACKAGE_VERSION_MISMATCH);
    }

    public static string ValidateRelativePath(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 240 || value.Contains('\\') || value.Contains(':') ||
            value.StartsWith('/') || value.Any(char.IsControl)) throw new InvalidDataException("Unsafe package path.");
        var parts = value.TrimEnd('/').Split('/');
        if (parts.Length > 8 || parts.Any(part => string.IsNullOrEmpty(part) || part is "." or ".." ||
            part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || IsDevice(part)))
            throw new InvalidDataException("Unsafe package path component.");
        if (parts.Length > 1 && !AllowedDirectories.Contains(parts[0])) throw new InvalidDataException("Unexpected package directory.");
        if (ForbiddenFiles.Contains(parts[^1]) || parts[^1].StartsWith("cookies", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("User data is forbidden in an update.");
        if (!value.EndsWith('/') && parts[^1] != "LICENSE" && !AllowedExtensions.Contains(Path.GetExtension(parts[^1])))
            throw new InvalidDataException("Unexpected package file type.");
        return string.Join('/', parts);
    }

    private static bool IsDevice(string part)
    {
        var name = part.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" || name.Length == 4 &&
            (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) && name[3] is >= '1' and <= '9';
    }

    public static void EnsureNoReparsePoints(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Reparse points are not permitted in update paths.");
    }

    public static async Task<IReadOnlyList<string>> ExtractAsync(string archive, string destination, CancellationToken token = default,
        Action<int, int>? progress = null)
    {
        EnsureNoReparsePoints(destination);
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()) throw new IOException("Extraction requires an empty directory.");
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count is 0 or > MaximumEntries) throw new InvalidDataException("Invalid package entry count.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(ZipArchiveEntry Entry, string Relative)>();
        long expanded = 0;
        foreach (var entry in zip.Entries)
        {
            var relative = ValidateRelativePath(entry.FullName);
            if (!names.Add(relative) || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                throw new InvalidDataException("Duplicate paths and symbolic links are forbidden.");
            if (entry.FullName.EndsWith('/')) continue;
            if (entry.Length is < 0 or > 256_000_000 || (expanded += entry.Length) > MaximumExpandedBytes)
                throw new InvalidDataException("Expanded update size exceeds the limit.");
            files.Add((entry, relative));
        }
        if (!files.Any(file => file.Relative.Equals("ModernTubeDownloader.exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Application executable missing from update.");
        Directory.CreateDirectory(destination);
        var done = 0;
        progress?.Invoke(done, files.Count);
        foreach (var (entry, relative) in files)
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            EnsureNoReparsePoints(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var input = entry.Open();
            await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await input.CopyToAsync(output, token);
            if (output.Length != entry.Length) throw new InvalidDataException("Truncated package entry.");
            progress?.Invoke(++done, files.Count);
        }
        return files.Select(file => file.Relative).ToArray();
    }
}
