using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

[Flags]
internal enum ProfileCategory
{
    Settings = 1, Presets = 2, Queue = 4, History = 8, Batch = 16, Live = 32,
    Lists = 64, Watches = 128, All = 255
}

internal sealed record ProfileBackupOptions(string Directory, ProfileCategory Categories, int IntervalDays = 0, int Keep = 5);
internal sealed record ProfileBackupResult(string Path, long Bytes, int Count, int Excluded);
internal sealed record ProfileBackupEntry(string Path, long Bytes, string Sha256, bool Protected,
    DateTime? LastWriteUtc = null, PublicationFileIdentity? Identity = null);
internal enum ProfileRestoreStatus { None, Prepared, Restored, Cancelled, RolledBack }
internal sealed record ProfileRestoreResult(ProfileRestoreStatus Status = ProfileRestoreStatus.None, int Before = 0, int After = 0);
internal sealed record ProfileRestorePreview(
    string Archive, ProfileCategory Categories, ProfileCategory Available, ProfileCategory MissingDependencies,
    int Before, int After, int Conflicts, int StalePaths, int Excluded, bool DifferentComputer, bool Active,
    string ArchiveHash, string ProfileHash, string ContentHash)
{
    internal bool CanRestore => Categories != 0 && !Active && MissingDependencies == 0;
}

// A projection of committed data, never a copy of the user's profile tree.
// The journal is local to the target. Nothing in an archive supplies a path to write.
internal sealed partial class ProfileBackupService : IDisposable
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 24
    };
    private static readonly AtomicJsonFile.PathGateRegistry Gates = new();
    private readonly AppPaths paths;
    private readonly AppServices? owners;
    private readonly CancellationTokenSource stop = new();
    private Task scheduler = Task.CompletedTask;
    private int started;
    private volatile ProfileBackupOptions options;
    internal ProfileBackupOptions Options => options;
    internal ProfileRestoreResult Restore { get; private set; }

    internal ProfileBackupService(AppServices services, ProfileRestoreResult? restore = null)
        : this(services.Paths, restore) => owners = services;

    internal ProfileBackupService(AppPaths paths, ProfileRestoreResult? restore = null)
    {
        this.paths = paths;
        Restore = restore ?? new();
        options = new(Path.Combine(paths.RootDirectory, "Backups"), ProfileCategory.All);
        try
        {
            if (ReadLocal<Schedule>(SchedulePath) is { SchemaVersion: 1 } saved)
                options = Validate(saved.Options);
        }
        catch (Exception error) when (IsFileError(error))
        {
            // An inaccessible location or an unknown schema never enables a schedule.
        }
    }

    private sealed record Schedule(int SchemaVersion, ProfileBackupOptions Options);
    private string SchedulePath => Path.Combine(paths.RootDirectory, "profile-backup-settings.json");
    private static string IndexPath(AppPaths profile) => Path.Combine(profile.RootDirectory, "profile-backup-index.json");
    internal static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or ArgumentException or JsonException or NotSupportedException;

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("ProfileBackup.Invalid");
    }

    private static void ValidateCategories(ProfileCategory categories)
    {
        Require(categories != 0 && (categories & ~ProfileCategory.All) == 0 &&
            (!categories.HasFlag(ProfileCategory.Watches) || categories.HasFlag(ProfileCategory.Lists)));
    }

    private static ProfileBackupOptions Validate(ProfileBackupOptions value)
    {
        ValidateCategories(value.Categories);
        Require(value.IntervalDays is >= 0 and <= 365 && value.Keep is >= 1 and <= 100);
        return value with { Directory = OrganizerPathSafety.DirectoryPath(value.Directory, allowRoot: true) };
    }

    internal Task ConfigureAsync(ProfileBackupOptions value, CancellationToken token = default) => Task.Run(async () =>
    {
        var next = Validate(value);
        using var operation = await Gates.AcquireAsync(IndexPath(paths), token).ConfigureAwait(false);
        if (ReadLocal<Schedule>(SchedulePath) is { } previous) Require(previous.SchemaVersion == 1);
        await SaveLocalAsync(SchedulePath, new Schedule(1, next), token).ConfigureAwait(false);
        options = next;
    }, token);

    internal Task<ProfileBackupResult> CreateAsync(ProfileBackupOptions value, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            using var operation = await Gates.AcquireAsync(IndexPath(paths), token).ConfigureAwait(false);
            return await ExportAsync(Validate(value), token).ConfigureAwait(false);
        }, token);

    internal void Start()
    {
        if (Interlocked.Exchange(ref started, 1) != 0) return;
        var token = stop.Token;
        scheduler = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
            try
            {
                do
                {
                    try { await RunDueAsync(DateTimeOffset.UtcNow, token).ConfigureAwait(false); }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        owners?.Logger.Warning($"Scheduled profile backup declined. Error={error.GetType().Name}");
                    }
                }
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        });
    }

    internal async Task<bool> RunDueAsync(DateTimeOffset now, CancellationToken token = default)
    {
        if (options.IntervalDays == 0) return false;
        using var operation = await Gates.AcquireAsync(IndexPath(paths), token).ConfigureAwait(false);
        var due = options;
        if (due.IntervalDays == 0 || ReadIndex(paths).Items.Any(item =>
            item.Categories.HasFlag(due.Categories) && OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(item.Path), due.Directory)
            && now - item.Created < TimeSpan.FromDays(due.IntervalDays) && Matches(item))) return false;
        await ExportAsync(Validate(due), token).ConfigureAwait(false);
        return true;
    }

    internal async Task StopAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        await scheduler.ConfigureAwait(false);
        using var completed = await Gates.AcquireAsync(IndexPath(paths)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string Hash(string value) => Hash(Encoding.UTF8.GetBytes(value));
    private static bool IsDigest(string? text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigitUpper);

    private static T? ReadLocal<T>(string path) where T : class
    {
        if (OrganizerPathSafety.CheckAncestors(path) is null) return null;
        using var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
        using var stream = new FileStream(handle, FileAccess.Read);
        Require(ToolCleanupFile.HasSingleLink(handle) && stream.Length is > 0 and <= 4 * 1024 * 1024);
        return JsonSerializer.Deserialize<T>(stream, Strict) ?? throw new InvalidDataException("ProfileBackup.Invalid");
    }

    private static async Task SaveLocalAsync<T>(string path, T data, CancellationToken token = default)
    {
        using var held = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path)!, true, "ProfileBackup.Invalid");
        var json = JsonSerializer.Serialize(data, Strict);
        Require(Encoding.UTF8.GetByteCount(json) <= 4 * 1024 * 1024);
        await AtomicJsonFile.WriteRawJsonAsync(path, json, token).ConfigureAwait(false);
    }
}
