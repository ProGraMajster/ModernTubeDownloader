using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record ManagedToolVersion(ExternalToolKind Kind, ToolInstallationState Installation, ToolPackageOwnership Ownership);
internal enum ToolRetentionReason { Active, Previous, Pending, InUse, Custom, Eligible, Unrecognized, Unsafe, Recovery, ReviewedProfile }
internal sealed record ToolStorageRow(ExternalToolKind Kind, string Version, string? Key, long Bytes, ToolRetentionReason Reason,
    ToolPackageProof? Proof = null);
internal sealed record ToolStorageInventory(IReadOnlyList<ToolStorageRow> Rows, long Bytes, long Reclaimable, long Removed, int Errors,
    int RemovedCount = 0, bool Cancelled = false);

public sealed partial class ToolManager
{
    // Disk inventory must never initiate installation, network checks or automatic retention.
    internal bool ReadyForStorageReview
    {
        get { lock (stateLock) return initializationTask?.IsCompletedSuccessfully == true && operationGate.CurrentCount > 0; }
    }

    internal Task<ToolStorageInventory> InspectStorageAsync(CancellationToken token)
        => RunRetentionAsync(clean: false, expected: null, token);

    internal string? GetStorageReviewDirectory(ToolStorageRow row)
    {
        if (row.Reason != ToolRetentionReason.Unrecognized || row.Key is not { Length: > 0 } key) return null;
        try
        {
            var versions = ToolPackageInstaller.VersionsDirectory(paths, row.Kind);
            var candidate = OrganizerPathSafety.LocalPath(Path.Combine(paths.ToolsDirectory, key));
            if (!OrganizerPathSafety.Comparer.Equals(Path.GetDirectoryName(candidate), versions) ||
                !OrganizerPathSafety.Comparer.Equals(Path.GetRelativePath(paths.ToolsDirectory, candidate), key))
                return null;
            return OrganizerPathSafety.CheckAncestors(candidate, directoriesOnly: true) is not null ? candidate : null;
        }
        catch (Exception error) when (IsInventoryError(error)) { return null; }
    }

    internal Task<ToolStorageInventory> CleanStorageAsync(ToolStorageInventory reviewed, CancellationToken token)
        => RunRetentionAsync(clean: true, reviewed.Rows.Where(row => row.Reason == ToolRetentionReason.Eligible && row.Proof is not null)
            .ToDictionary(row => row.Key!, row => row.Proof!, OrganizerPathSafety.Comparer), token);

    private async Task<ToolStorageInventory> RunRetentionAsync(bool clean, Dictionary<string, ToolPackageProof>? expected, CancellationToken token)
    {
        await Start().WaitAsync(token).ConfigureAwait(false);
        await operationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => InventoryAndCleanAsync(clean, expected, token), token).ConfigureAwait(false);
        }
        finally { operationGate.Release(); }
    }

    private async Task RunAutomaticRetentionAsync(CancellationToken token)
    {
        if (settings.Current.AutoCleanManagedTools)
            await Task.Run(() => InventoryAndCleanAsync(clean: true, expected: null, token), token).ConfigureAwait(false);
    }

    private string InstallationRoot(ExternalToolKind kind, ToolInstallationState installation)
    {
        var versions = ToolPackageInstaller.VersionsDirectory(paths, kind);
        var executable = ResolveManagedPath(installation.ExecutableRelativePath);
        if (!OrganizerPathSafety.IsWithin(executable, versions))
            throw new InvalidDataException("Managed tool is outside its version tree.");
        var parts = Path.GetRelativePath(versions, executable).Split(Path.DirectorySeparatorChar);
        if (parts.Length < 2) throw new InvalidDataException("Managed tool lacks an installation directory.");
        return Path.Combine(versions, parts[0]);
    }

    private async Task<ToolStorageInventory> InventoryAndCleanAsync(bool clean, Dictionary<string, ToolPackageProof>? expected, CancellationToken token)
    {
        var operation = Guid.NewGuid();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var rows = new List<ToolStorageRow>();
        var removed = 0L;
        var removedCount = 0;
        var errors = 0;
        var retired = new List<string>();
        var outcome = DiagnosticOutcome.Completed;
        logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Retention, DiagnosticOutcome.Started, OperationId: operation,
            Counts: new(Context: clean ? 1 : 0)));
        try
        {
            var durable = await RetentionStateIsDurableAsync(token).ConfigureAwait(false);
            var custom = ConfiguredCustomPaths();
            foreach (var kind in Enum.GetValues<ExternalToolKind>())
            {
                var versions = ToolPackageInstaller.VersionsDirectory(paths, kind);
                try
                {
                    if (OrganizerPathSafety.CheckAncestors(versions, directoriesOnly: true) is null) continue;
                    using var lease = OrganizerPathSafety.HoldDirectory(versions, false, "Tools.Unsafe");
                    foreach (var root in Directory.EnumerateDirectories(versions))
                    {
                        token.ThrowIfCancellationRequested();
                        var key = Path.GetRelativePath(paths.ToolsDirectory, root);
                        var version = Path.GetFileName(root);
                        var owned = persistedState.ManagedVersions.GetValueOrDefault(key);
                        var reason = ToolRetentionReason.Unsafe;
                        ToolPackageProof? proof = null;
                        long bytes = 0;
                        var kept = true;
                        try
                        {
                            reason = Reason(kind, root, owned, durable, custom);
                            var (files, directories) = ToolPackageOwnership.Inspect(root, token);
                            bytes = files.Sum(file => new FileInfo(file).Length);
                            if (reason == ToolRetentionReason.Eligible && owned is not null)
                            {
                                var recorded = owned.Ownership.Files.ToDictionary(file => file.Name, OrganizerPathSafety.Comparer);
                                var fileNames = files.Select(file => Path.GetRelativePath(root, file)).ToArray();
                                var savedDirectories = owned.Ownership.Directories.ToHashSet(OrganizerPathSafety.Comparer);
                                if (fileNames.Length != recorded.Count || directories.Length != savedDirectories.Count ||
                                    fileNames.Any(name => !recorded.ContainsKey(name)) ||
                                    directories.Any(path => !savedDirectories.Contains(Path.GetRelativePath(root, path))))
                                    reason = ToolRetentionReason.Unrecognized;
                                else
                                {
                                    var retiring = clean && (expected is null || expected.ContainsKey(key));
                                    using var package = new ToolPackageReview();
                                    await package.VerifyAsync(root, directories, files, recorded, retiring,
                                        expected?.GetValueOrDefault(key), token).ConfigureAwait(false);
                                    proof = package.Proof;
                                    if (retiring)
                                    {
                                        await toolAdmission.WaitAsync(token).ConfigureAwait(false);
                                        try
                                        {
                                            reason = Reason(kind, root, owned,
                                                await RetentionStateIsDurableAsync(token).ConfigureAwait(false), ConfiguredCustomPaths());
                                            if (reason == ToolRetentionReason.Eligible)
                                            {
                                                token.ThrowIfCancellationRequested();
                                                package.Retire(length => { removed += length; bytes -= length; removedCount++; });
                                                retired.Add(key);
                                                kept = false;
                                            }
                                        }
                                        finally { toolAdmission.Release(); }
                                    }
                                }
                            }
                        }
                        catch (Exception error) when (IsInventoryError(error))
                        {
                            reason = ToolRetentionReason.Unsafe;
                            errors++;
                            ReportRetentionError(error, operation, kind);
                        }
                        if (kept) rows.Add(new(kind, owned?.Installation.Version ?? version, key, bytes, reason, proof));
                    }
                }
                catch (Exception error) when (IsInventoryError(error))
                {
                    errors++;
                    ReportRetentionError(error, operation, kind);
                }
                if (GetInfo(kind) is { Installed: true, ManagedByApplication: false, InstalledVersion: { } installed })
                    rows.Add(new(kind, installed, null, 0, ToolRetentionReason.Custom));
            }
            if (retired.Count > 0)
            {
                foreach (var key in retired) persistedState.ManagedVersions.Remove(key);
                await SaveStateAsync(token).ConfigureAwait(false);
            }
            if (errors > 0) outcome = DiagnosticOutcome.Unavailable;
            return new(rows, rows.Sum(row => row.Bytes), rows.Where(row => row.Reason == ToolRetentionReason.Eligible).Sum(row => row.Bytes),
                removed, errors, removedCount);
        }
        catch (OperationCanceledException) when (expected is not null && removedCount > 0)
        {
            outcome = DiagnosticOutcome.Cancelled;
            foreach (var key in retired) persistedState.ManagedVersions.Remove(key);
            await SaveStateAsync(CancellationToken.None).ConfigureAwait(false);
            return new(rows, rows.Sum(row => row.Bytes), 0, removed, errors, removedCount, Cancelled: true);
        }
        catch (OperationCanceledException) { outcome = DiagnosticOutcome.Cancelled; throw; }
        catch { outcome = DiagnosticOutcome.Failed; throw; }
        finally
        {
            foreach (var group in rows.GroupBy(row => (row.Kind, row.Reason)))
                logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Retention, DiagnosticOutcome.Progress, DiagnosticLevel.Debug, operation,
                    Counts: new(Items: group.Count(), Bytes: group.Sum(row => row.Bytes), Code: (int)group.Key.Reason, Context: (int)group.Key.Kind)));
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Retention, outcome, OperationId: operation,
                DurationMs: clock.ElapsedMilliseconds, Counts: new(Items: rows.Count, Bytes: removed, Errors: errors)));
        }
    }

    private static bool IsInventoryError(Exception error)
        => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException or OverflowException;

    private void ReportRetentionError(Exception error, Guid operation, ExternalToolKind kind)
        => logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Retention, DiagnosticOutcome.Unavailable, DiagnosticLevel.Warn,
            operation, Exception: error, Counts: new(Context: (int)kind)));

    private ToolRetentionReason Reason(ExternalToolKind kind, string root, ManagedToolVersion? owned, bool durable, string[]? custom)
    {
        ToolInstallationState? pending;
        int leases;
        lock (stateLock) { pending = GetPendingInstallationUnsafe(kind); leases = usageCounts[kind]; }
        var active = GetInstallation(kind);
        if (IsRoot(active)) return ToolRetentionReason.Active;
        if (IsRoot(pending)) return ToolRetentionReason.Pending;
        if (IsRoot(persistedState.PreviousVersions.GetValueOrDefault(kind))) return ToolRetentionReason.Previous;
        if (custom is null || custom.Any(path => OrganizerPathSafety.Comparer.Equals(path, root) || OrganizerPathSafety.IsWithin(path, root)))
            return ToolRetentionReason.Custom;
        if (leases > 0) return ToolRetentionReason.InUse;
        if (owned is null || owned.Kind != kind || owned.Installation is null || !IsRoot(owned.Installation) ||
            owned.Ownership?.Files is not { Length: > 0 } || owned.Ownership.Directories is null)
            return ToolRetentionReason.Unrecognized;
        if (kind == ExternalToolKind.YtDlp && Volatile.Read(ref currentRuntimeTrust).Approved.Any(release =>
            release.Version == owned.Installation.Version && string.Equals(release.Sha256, owned.Installation.Sha256, StringComparison.OrdinalIgnoreCase)))
            return ToolRetentionReason.ReviewedProfile;
        if (!durable || active is null || GetInfo(kind) is not { Installed: true, ManagedByApplication: true, Status: ToolStatus.Ready })
            return ToolRetentionReason.Recovery;
        return ToolRetentionReason.Eligible;

        bool IsRoot(ToolInstallationState? installation) => installation is not null &&
            OrganizerPathSafety.Comparer.Equals(InstallationRoot(kind, installation), root);
    }

    private string[]? ConfiguredCustomPaths()
    {
        try
        {
            var result = new List<string>();
            foreach (var kind in Enum.GetValues<ExternalToolKind>())
            {
                var (_, executable, ffprobe) = GetCustomConfiguration(kind);
                foreach (var configured in new[] { executable, ffprobe })
                {
                    if (string.IsNullOrWhiteSpace(configured)) continue;
                    var path = OrganizerPathSafety.LocalPath(Path.GetFullPath(configured));
                    OrganizerPathSafety.CheckAncestors(path);
                    result.Add(path);
                }
            }
            return result.ToArray();
        }
        catch (Exception error) when (IsInventoryError(error)) { return null; }
    }

    private async Task<bool> RetentionStateIsDurableAsync(CancellationToken token)
    {
        if (recoveryStateUncertain || File.Exists(paths.ToolStateFile + ".tmp")) return false;
        try
        {
            OrganizerPathSafety.CheckAncestors(paths.ToolStateFile);
            var persisted = await AtomicJsonFile.ReadAsync<ToolManagerState>(paths.ToolStateFile, token).ConfigureAwait(false);
            return persisted is not null && JsonSerializer.SerializeToUtf8Bytes(persisted, JsonDefaults.Options)
                .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(persistedState, JsonDefaults.Options));
        }
        catch (Exception error) when (IsInventoryError(error)) { return false; }
    }
}
