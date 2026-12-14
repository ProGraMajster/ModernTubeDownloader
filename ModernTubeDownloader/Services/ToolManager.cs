using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Services;

public sealed class ToolManagerState
{
    public DateTimeOffset? LastToolUpdateCheck { get; set; }
    public ToolInstallationState? YtDlp { get; set; }
    public ToolInstallationState? Ffmpeg { get; set; }
    public ToolInstallationState? Deno { get; set; }
    public ToolInstallationState? PendingYtDlp { get; set; }
    public ToolInstallationState? PendingFfmpeg { get; set; }
    public ToolInstallationState? PendingDeno { get; set; }
    [JsonInclude]
    internal Dictionary<ExternalToolKind, ToolInstallationState> PreviousVersions { get; set; } = [];
    [JsonInclude]
    internal Dictionary<string, ManagedToolVersion> ManagedVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ToolInstallationState
{
    public string ReleaseIdentity { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ExecutableRelativePath { get; set; } = string.Empty;
    public string? FfprobeRelativePath { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public sealed class ToolUsageLease : IAsyncDisposable
{
    private Func<ValueTask>? release;

    internal ToolUsageLease(ExternalToolKind kind, string executablePath, string? ffprobePath, Func<ValueTask> release,
        string? version = null, bool managed = false)
    {
        Kind = kind;
        ExecutablePath = executablePath;
        FfprobePath = ffprobePath;
        Version = version;
        Managed = managed;
        this.release = release;
    }

    public ExternalToolKind Kind { get; }
    public string ExecutablePath { get; }
    public string? FfprobePath { get; }
    public string? Version { get; }
    public bool Managed { get; }
    internal FileStream? InspectedExecutable { get; init; }
    internal YtDlpRuntimeEvidence? RuntimeEvidence { get; init; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref release, null) is not { } complete) return;
        try { if (InspectedExecutable is not null) await InspectedExecutable.DisposeAsync().ConfigureAwait(false); }
        finally { await complete().ConfigureAwait(false); }
    }
}

public sealed partial class ToolManager
{
    public static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(24);

    private readonly AppPaths paths;
    private readonly SettingsService settings;
    private readonly IToolReleaseSource releaseSource;
    private readonly ToolPackageInstaller installer;
    private readonly IToolBinaryValidator validator;
    private readonly IAppLogger logger;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly SemaphoreSlim toolAdmission = new(1, 1);
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private readonly object stateLock = new();
    private readonly Dictionary<ExternalToolKind, int> usageCounts = new()
    {
        [ExternalToolKind.YtDlp] = 0,
        [ExternalToolKind.Ffmpeg] = 0,
        [ExternalToolKind.Deno] = 0
    };
    private ToolManagerState persistedState = new();
    private Task? initializationTask;
    private readonly Guid? startupOperation;
    private bool reportStartup;
    private Task? backgroundUpdateTask;
    private bool recoveryStateUncertain;
    private readonly HttpClient? runtimeProfileClient;

    public ToolManager(
        AppPaths paths,
        SettingsService settings,
        IToolReleaseSource releaseSource,
        ToolPackageInstaller installer,
        IToolBinaryValidator validator,
        IAppLogger logger,
        Func<DateTimeOffset>? utcNow = null, Guid? startupOperation = null, HttpClient? runtimeProfileClient = null)
    {
        this.paths = paths;
        this.settings = settings;
        this.releaseSource = releaseSource;
        this.installer = installer;
        this.validator = validator;
        this.logger = logger;
        this.startupOperation = startupOperation;
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this.runtimeProfileClient = runtimeProfileClient;
        RuntimeProfiles = new(Path.Combine(paths.RootDirectory, "yt-dlp-runtime-profile.json"),
            YtDlpSignedRuntimeProfiles.ProductionKeys, TimeProvider.System);
    }

    public ToolInfo YtDlp { get; private set; } = ToolInfo.Missing(ExternalToolKind.YtDlp, "Preparing yt-dlp.");
    public ToolInfo Ffmpeg { get; private set; } = ToolInfo.Missing(ExternalToolKind.Ffmpeg, "Preparing FFmpeg.");
    public ToolInfo Deno { get; private set; } = ToolInfo.Missing(ExternalToolKind.Deno, "Preparing the JavaScript runtime.");
    public event EventHandler? Changed;

    public bool CanAnalyze
    {
        get { lock (stateLock) return YtDlp.Installed && Deno.Installed; }
    }

    public bool CanMerge
    {
        get { lock (stateLock) return Ffmpeg.Installed; }
    }

    public DownloadEngineStatus EngineStatus
    {
        get
        {
            lock (stateLock)
            {
                if (YtDlp.Installed && Deno.Installed)
                {
                    if (Ffmpeg.Installed && YtDlp.Status != ToolStatus.Failed && Ffmpeg.Status != ToolStatus.Failed && Deno.Status != ToolStatus.Failed)
                        return DownloadEngineStatus.Ready;
                    return DownloadEngineStatus.Degraded;
                }
                if (YtDlp.Status == ToolStatus.Failed || Deno.Status == ToolStatus.Failed) return DownloadEngineStatus.Failed;
                return DownloadEngineStatus.Preparing;
            }
        }
    }

    public Task Initialization => Start();

    public Task Start()
    {
        lock (stateLock)
            return initializationTask ??= InitializeAsync();
    }

    public async Task StopAsync()
    {
        lifetimeCancellation.Cancel();
        Task? task;
        lock (stateLock) task = initializationTask;
        if (task is null) return;
        try { await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        Task? updateTask;
        lock (stateLock) updateTask = backgroundUpdateTask;
        if (updateTask is not null)
        {
            try { await updateTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logger.Error("Background tool update check ended during shutdown.", ex); }
        }
    }

    public async Task EnsureReadyAsync(CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        ToolInfo ytDlp;
        ToolInfo ffmpeg;
        ToolInfo deno;
        lock (stateLock)
        {
            ytDlp = YtDlp;
            ffmpeg = Ffmpeg;
            deno = Deno;
        }
        if (!ytDlp.Installed || !ffmpeg.Installed || !deno.Installed)
            throw new InvalidOperationException(ytDlp.ErrorMessage ?? deno.ErrorMessage ?? ffmpeg.ErrorMessage ?? "The download engine is not ready.");
    }

    public async Task EnsureAnalysisReadyAsync(CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        ToolInfo ytDlp;
        ToolInfo deno;
        lock (stateLock)
        {
            ytDlp = YtDlp;
            deno = Deno;
        }
        if (!ytDlp.Installed || !deno.Installed)
            throw new InvalidOperationException(ytDlp.ErrorMessage ?? deno.ErrorMessage ?? "yt-dlp and its JavaScript runtime are not ready.");
    }

    public Task<ToolUsageLease> AcquireAsync(ExternalToolKind kind, CancellationToken cancellationToken = default) =>
        AcquireAsync(kind, requireOwnedDeno: false, cancellationToken);

    internal Task<ToolUsageLease> AcquireOwnedDenoAsync(CancellationToken token) =>
        AcquireAsync(ExternalToolKind.Deno, requireOwnedDeno: true, token);

    private async Task<ToolUsageLease> AcquireAsync(ExternalToolKind kind, bool requireOwnedDeno, CancellationToken cancellationToken)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        await toolAdmission.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ToolInfo tool;
            lock (stateLock) tool = GetInfo(kind);
            if (!tool.Installed || string.IsNullOrWhiteSpace(tool.ExecutablePath))
                throw new InvalidOperationException(tool.ErrorMessage ?? $"{tool.ToolName} is not ready.");
            var exact = requireOwnedDeno
                ? await OpenOwnedDenoAsync(tool, cancellationToken).ConfigureAwait(false)
                : await OpenIfRuntimeTrustRequiresCheckAsync(kind, tool.ExecutablePath, cancellationToken).ConfigureAwait(false);
            lock (stateLock) usageCounts[kind]++;
            return new ToolUsageLease(kind, tool.ExecutablePath, tool.FfprobePath, () => ReleaseAsync(kind),
                tool.InstalledVersion, tool.ManagedByApplication) { InspectedExecutable = exact };
        }
        finally { toolAdmission.Release(); }
    }

    public Task RefreshAsync(CancellationToken cancellationToken = default) => ReconfigureAsync(cancellationToken);

    public async Task ReconfigureAsync(CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        await operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InspectConfiguredToolAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task RetryAsync(CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        await operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!YtDlp.Installed) await InspectConfiguredToolAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            if (!Ffmpeg.Installed) await InspectConfiguredToolAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            if (!Deno.Installed) await InspectConfiguredToolAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            operationGate.Release();
        }
    }

    public async Task CheckForUpdatesAsync(bool force = true, CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        await operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && persistedState.LastToolUpdateCheck is { } last && utcNow() - last < UpdateCheckInterval)
                return;
            if (runtimeProfileClient is not null)
            {
                try { await RefreshRuntimeProfilesAsync(runtimeProfileClient, cancellationToken).ConfigureAwait(false); }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
                    error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
                { logger.Warning($"Runtime profile refresh was skipped: {error.GetType().Name}."); }
            }
            await CheckToolForUpdateAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await CheckToolForUpdateAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await CheckToolForUpdateAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            persistedState.LastToolUpdateCheck = utcNow();
            await SaveStateAsync(cancellationToken).ConfigureAwait(false);
            await RunAutomaticRetentionAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            operationGate.Release();
        }
    }

    private async Task InitializeAsync()
    {
        await operationGate.WaitAsync().ConfigureAwait(false);
        reportStartup = startupOperation.HasValue;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var outcome = DiagnosticOutcome.Completed;
        if (reportStartup) logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Initialize, DiagnosticOutcome.Started, OperationId: startupOperation));
        try
        {
            try
            {
                recoveryStateUncertain = File.Exists(paths.ToolStateFile + ".tmp");
                persistedState = await AtomicJsonFile.ReadAsync<ToolManagerState>(paths.ToolStateFile).ConfigureAwait(false) ?? new ToolManagerState();
                if (persistedState.ManagedVersions is null || persistedState.PreviousVersions is null)
                    throw new InvalidDataException("Invalid tool retention state.");
            }
            catch (Exception ex)
            {
                recoveryStateUncertain = true;
                logger.Error("Could not read the managed-tool state; installed paths will be rediscovered through a fresh install.", ex);
                persistedState = new ToolManagerState();
            }
            var cancellationToken = lifetimeCancellation.Token;
            await InspectConfiguredToolAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            foreach (var kind in Enum.GetValues<ExternalToolKind>())
                await ActivatePendingCoreAsync(kind, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await ProvisionIfMissingAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { outcome = DiagnosticOutcome.Cancelled; }
        catch (Exception ex)
        {
            outcome = DiagnosticOutcome.Failed;
            logger.Error("Tool manager initialization failed.", ex);
        }
        finally
        {
            if (reportStartup)
            {
                if (outcome == DiagnosticOutcome.Completed && EngineStatus == DownloadEngineStatus.Failed)
                    outcome = DiagnosticOutcome.Unavailable;
                logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Initialize, outcome,
                    OperationId: startupOperation, DurationMs: (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Counts: new(Code: (int)EngineStatus)));
            }
            reportStartup = false;
            operationGate.Release();
        }

        lock (stateLock)
            backgroundUpdateTask = Task.Run(async () =>
            {
                var token = lifetimeCancellation.Token;
                await Start().WaitAsync(token).ConfigureAwait(false);
                if (EngineStatus == DownloadEngineStatus.Ready &&
                    (persistedState.LastToolUpdateCheck is null || utcNow() - persistedState.LastToolUpdateCheck >= UpdateCheckInterval))
                    await CheckForUpdatesAsync(force: false, token).ConfigureAwait(false);
                else if (settings.Current.AutoCleanManagedTools)
                    await RunRetentionAsync(clean: true, expected: null, token).ConfigureAwait(false);
            });
    }

    private async Task InspectConfiguredToolAsync(ExternalToolKind kind, CancellationToken cancellationToken)
    {
        var custom = GetCustomConfiguration(kind);
        if (custom.Enabled)
        {
            var operation = Guid.NewGuid();
            using var correlation = ProcessLogContext.Begin(operation, 0, "tool-validation");
            try
            {
                var executable = ResolveExecutable(custom.Executable, kind switch
                {
                    ExternalToolKind.YtDlp => "yt-dlp.exe",
                    ExternalToolKind.Ffmpeg => "ffmpeg.exe",
                    ExternalToolKind.Deno => "deno.exe",
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                });
                var ffprobe = kind == ExternalToolKind.Ffmpeg ? ResolveCustomFfprobe(executable, custom.Ffprobe) : null;
                SetInfo(GetInfo(kind) with { Status = ToolStatus.Verifying });
                await using var exact = await OpenIfRuntimeTrustRequiresCheckAsync(kind, executable, cancellationToken).ConfigureAwait(false);
                var version = await validator.ValidateAsync(kind, executable, ffprobe, cancellationToken).ConfigureAwait(false);
                SetInfo(new ToolInfo
                {
                    Kind = kind,
                    ToolName = ToolName(kind),
                    Status = ToolStatus.Ready,
                    Installed = true,
                    InstalledVersion = version,
                    ExecutablePath = executable,
                    FfprobePath = ffprobe,
                    ManagedByApplication = false,
                    LastChecked = persistedState.LastToolUpdateCheck
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                SetInfo(ToolInfo.Missing(kind, $"Custom {ToolName(kind)} could not be validated: {ex.Message}") with
                {
                    Status = ToolStatus.Failed,
                    ManagedByApplication = false,
                    FailureEvidence = ToolFailure(kind, DiagnosticStage.Validate, operation, ex)
                });
            }
            return;
        }

        var installation = GetInstallation(kind);
        if (installation is null)
        {
            SetInfo(ToolInfo.Missing(kind, $"{ToolName(kind)} is not installed yet."));
            return;
        }
        try
        {
            SetInfo(GetInfo(kind) with { Status = ToolStatus.Verifying });
            SetInfo(await InspectManagedToolAsync(kind, installation, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Warning($"Stored {ToolName(kind)} installation is invalid: {ex.Message}");
            SetInstallation(kind, null);
            SetInfo(ToolInfo.Missing(kind, $"The stored {ToolName(kind)} installation is invalid and will be replaced."));
        }
    }

    private async Task ProvisionIfMissingAsync(ExternalToolKind kind, CancellationToken cancellationToken)
    {
        if (GetInfo(kind).Installed || GetCustomConfiguration(kind).Enabled)
            return;
        await InstallLatestAsync(kind, isUpdate: false, cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckToolForUpdateAsync(ExternalToolKind kind, CancellationToken cancellationToken)
    {
        var current = GetInfo(kind);
        if (!current.ManagedByApplication || !current.Installed)
            return;
        var operation = Guid.NewGuid();
        using var correlation = ProcessLogContext.Begin(operation, 0, "tool-update");
        var stage = DiagnosticStage.Check;
        SetInfo(current with { Status = ToolStatus.CheckingForUpdates, ErrorMessage = null });
        try
        {
            var release = await releaseSource.GetLatestAsync(kind, cancellationToken).ConfigureAwait(false);
            var active = GetInstallation(kind);
            if (active is not null && string.Equals(active.ReleaseIdentity, release.ReleaseIdentity, StringComparison.Ordinal))
            {
                SetInfo(GetInfo(kind) with
                {
                    Status = ToolStatus.Ready,
                    LatestVersion = release.DisplayVersion,
                    LastChecked = utcNow(),
                    UpdateAvailable = false,
                    ErrorMessage = null
                });
                return;
            }
            SetInfo(GetInfo(kind) with
            {
                Status = ToolStatus.UpdateAvailable,
                LatestVersion = release.DisplayVersion,
                LastChecked = utcNow(),
                UpdateAvailable = true
            });
            stage = DiagnosticStage.Installation;
            await InstallReleaseAsync(release, isUpdate: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Error($"Could not update {ToolName(kind)}; the active version is unchanged.", ex);
            var preserved = GetInfo(kind);
            SetInfo(preserved with
            {
                Status = ToolStatus.Failed,
                Installed = preserved.Installed,
                LastChecked = utcNow(),
                ErrorMessage = $"Update failed; the installed version remains active. {ex.Message}",
                FailureEvidence = ToolFailure(kind, stage, operation, ex)
            });
        }
    }

    private async Task InstallLatestAsync(ExternalToolKind kind, bool isUpdate, CancellationToken cancellationToken)
    {
        var operation = Guid.NewGuid();
        using var correlation = ProcessLogContext.Begin(operation, 0, "tool-installation");
        try
        {
            SetInfo(GetInfo(kind) with { Status = isUpdate ? ToolStatus.Updating : ToolStatus.Downloading, ErrorMessage = null });
            var release = await releaseSource.GetLatestAsync(kind, cancellationToken).ConfigureAwait(false);
            await InstallReleaseAsync(release, isUpdate, cancellationToken).ConfigureAwait(false);
            persistedState.LastToolUpdateCheck = utcNow();
            await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Error($"Could not install {ToolName(kind)}.", ex);
            var current = GetInfo(kind);
            SetInfo(current with
            {
                Status = ToolStatus.Failed,
                ErrorMessage = current.Installed
                    ? $"Update failed; the installed version remains active. {ex.Message}"
                    : $"Automatic setup failed: {ex.Message}",
                FailureEvidence = ToolFailure(kind, DiagnosticStage.Installation, operation, ex)
            });
        }
    }

    private async Task InstallReleaseAsync(ToolReleaseInfo release, bool isUpdate, CancellationToken cancellationToken)
    {
        var kind = release.Kind;
        var previous = GetInfo(kind);
        SetInfo(previous with
        {
            Status = isUpdate ? ToolStatus.Updating : ToolStatus.Downloading,
            LatestVersion = release.DisplayVersion,
            UpdateAvailable = isUpdate,
            DownloadedBytes = 0,
            TotalBytes = release.Size,
            ProgressPercent = 0,
            ErrorMessage = null
        });
        long lastPublishedBytes = -1;
        var progress = new InlineProgress<ToolDownloadProgress>(value =>
        {
            if (lastPublishedBytes >= 0 && value.DownloadedBytes - lastPublishedBytes < 1024 * 1024 &&
                value.DownloadedBytes != value.TotalBytes)
                return;
            lastPublishedBytes = value.DownloadedBytes;
            var current = GetInfo(kind);
            SetInfo(current with
            {
                Status = isUpdate ? ToolStatus.Updating : ToolStatus.Downloading,
                DownloadedBytes = value.DownloadedBytes,
                TotalBytes = value.TotalBytes,
                ProgressPercent = value.Percent
            });
        });
        var prepared = await installer.PrepareAsync(release, progress, () =>
        {
            if (!isUpdate)
                SetInfo(GetInfo(kind) with { Status = ToolStatus.Installing, ProgressPercent = 100 });
        }, cancellationToken, (path, token) => OpenIfRuntimeTrustRequiresCheckAsync(kind, path, token)).ConfigureAwait(false);
        var installation = ToState(prepared);
        var ready = ReadyInfo(kind, installation, prepared.ExecutablePath, prepared.FfprobePath, prepared.Version);
        var owned = prepared.Ownership is { } ownership ? new ManagedToolVersion(kind, installation, ownership) : null;
        await toolAdmission.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool pending;
            lock (stateLock) pending = usageCounts[kind] > 0;
            await CommitInstallationAsync(kind, installation, owned, pending, cancellationToken).ConfigureAwait(false);
            SetInfo(pending ? previous with
            {
                Status = ToolStatus.UpdatePending,
                LatestVersion = release.DisplayVersion,
                UpdateAvailable = true,
                ErrorMessage = "The verified update will activate when the current operation finishes."
            } : ready with { LatestVersion = release.DisplayVersion, LastChecked = utcNow() });
        }
        finally { toolAdmission.Release(); }
    }

    private ValueTask ReleaseAsync(ExternalToolKind kind)
    {
        var shouldActivate = false;
        lock (stateLock)
        {
            usageCounts[kind] = Math.Max(0, usageCounts[kind] - 1);
            shouldActivate = usageCounts[kind] == 0 && GetPendingInstallationUnsafe(kind) is not null;
        }
        // The caller owns the lease through async disposal, including activation
        // and its final state write. Do not leave a writer behind after disposal.
        return shouldActivate ? new ValueTask(ActivatePendingAsync(kind)) : ValueTask.CompletedTask;
    }

    private async Task ActivatePendingAsync(ExternalToolKind kind)
    {
        await operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await ActivatePendingCoreAsync(kind, lifetimeCancellation.Token).ConfigureAwait(false))
                await RunAutomaticRetentionAsync(lifetimeCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { }
        finally { operationGate.Release(); }
    }

    private async Task<bool> ActivatePendingCoreAsync(ExternalToolKind kind, CancellationToken token)
    {
        if (GetCustomConfiguration(kind).Enabled) return false;
        ToolInstallationState? pending;
        lock (stateLock)
            if (usageCounts[kind] != 0 || (pending = GetPendingInstallationUnsafe(kind)) is null) return false;
        var operation = Guid.NewGuid();
        using var correlation = ProcessLogContext.Begin(operation, 0, "tool-activation");
        try
        {
            var ready = await InspectManagedToolAsync(kind, pending, token).ConfigureAwait(false);
            await toolAdmission.WaitAsync(token).ConfigureAwait(false);
            try
            {
                lock (stateLock)
                    if (usageCounts[kind] != 0) return false;
                await CommitInstallationAsync(kind, pending, null, false, token).ConfigureAwait(false);
                SetInfo(ready);
                return true;
            }
            finally { toolAdmission.Release(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Error($"Could not activate the pending {ToolName(kind)} update.", ex);
            var current = GetInfo(kind);
            SetInfo(current with
            {
                Status = ToolStatus.Failed,
                ErrorMessage = $"Pending update activation failed: {ex.Message}",
                FailureEvidence = ToolFailure(kind, DiagnosticStage.Initialize, operation, ex)
            });
            return false;
        }
    }

    private async Task<ToolInfo> InspectManagedToolAsync(ExternalToolKind kind, ToolInstallationState installation, CancellationToken token)
    {
        var folder = InstallationRoot(kind, installation);
        var executable = ResolveManagedPath(installation.ExecutableRelativePath);
        var ffprobe = installation.FfprobeRelativePath is { Length: > 0 } relative ? ResolveManagedPath(relative) : null;
        if (ffprobe is not null && !Organizer.OrganizerPathSafety.IsWithin(ffprobe, folder))
            throw new InvalidDataException("FFprobe is outside the FFmpeg installation.");
        await using var exact = await OpenIfRuntimeTrustRequiresCheckAsync(kind, executable, token).ConfigureAwait(false);
        var version = await validator.ValidateAsync(kind, executable, ffprobe, token).ConfigureAwait(false);
        return ReadyInfo(kind, installation, executable, ffprobe, version);
    }

    private ToolInfo ReadyInfo(ExternalToolKind kind, ToolInstallationState installation, string executable, string? ffprobe, string version)
        => new()
        {
            Kind = kind, ToolName = ToolName(kind), Status = ToolStatus.Ready, Installed = true,
            InstalledVersion = string.IsNullOrWhiteSpace(installation.Version) ? version : installation.Version,
            ExecutablePath = executable, FfprobePath = ffprobe, ManagedByApplication = true, LastChecked = persistedState.LastToolUpdateCheck
        };

    private async Task CommitInstallationAsync(ExternalToolKind kind, ToolInstallationState installation, ManagedToolVersion? ownership,
        bool pending, CancellationToken token)
    {
        var active = GetInstallation(kind);
        ToolInstallationState? oldPending;
        lock (stateLock) oldPending = GetPendingInstallationUnsafe(kind);
        var previous = persistedState.PreviousVersions.GetValueOrDefault(kind);
        var key = Path.GetRelativePath(paths.ToolsDirectory, InstallationRoot(kind, installation));
        var oldOwnership = persistedState.ManagedVersions.GetValueOrDefault(key);
        var keepPrevious = !pending && active is not null &&
            GetInfo(kind) is { Installed: true, ManagedByApplication: true, ExecutablePath: { } path } &&
            string.Equals(Path.Combine(paths.ToolsDirectory, active.ExecutableRelativePath), path, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(active.ExecutableRelativePath, installation.ExecutableRelativePath, StringComparison.OrdinalIgnoreCase);
        lock (stateLock)
        {
            SetPendingInstallationUnsafe(kind, pending ? installation : null);
            if (!pending) SetInstallationUnsafe(kind, installation);
        }
        if (keepPrevious) persistedState.PreviousVersions[kind] = active!;
        if (ownership is not null) persistedState.ManagedVersions[key] = ownership;
        try { await AtomicJsonFile.WriteAsync(paths.ToolStateFile, persistedState, token).ConfigureAwait(false); }
        catch
        {
            lock (stateLock)
            {
                SetInstallationUnsafe(kind, active);
                SetPendingInstallationUnsafe(kind, oldPending);
            }
            if (previous is null) persistedState.PreviousVersions.Remove(kind);
            else persistedState.PreviousVersions[kind] = previous;
            if (oldOwnership is null) persistedState.ManagedVersions.Remove(key);
            else persistedState.ManagedVersions[key] = oldOwnership;
            recoveryStateUncertain = true;
            throw;
        }
    }

    private async Task SaveStateAsync(CancellationToken cancellationToken)
    {
        try { await AtomicJsonFile.WriteAsync(paths.ToolStateFile, persistedState, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.Error("Could not persist managed-tool state.", ex); }
    }

    private (bool Enabled, string? Executable, string? Ffprobe) GetCustomConfiguration(ExternalToolKind kind) => kind switch
    {
        ExternalToolKind.YtDlp => (settings.Current.UseCustomYtDlp, settings.Current.CustomYtDlpPath, null),
        ExternalToolKind.Ffmpeg => (settings.Current.UseCustomFfmpeg, settings.Current.CustomFfmpegPath, settings.Current.CustomFfprobePath),
        ExternalToolKind.Deno => (settings.Current.UseCustomDeno, settings.Current.CustomDenoPath, null),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static string ResolveExecutable(string? configured, string fileName)
    {
        if (string.IsNullOrWhiteSpace(configured)) throw new FileNotFoundException($"No custom path was provided for {fileName}.");
        var path = Directory.Exists(configured) ? Path.Combine(configured, fileName) : configured;
        return Path.GetFullPath(path);
    }

    private static string ResolveCustomFfprobe(string ffmpegPath, string? configured)
    {
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Path.GetDirectoryName(ffmpegPath)!, "ffprobe.exe")
            : ResolveExecutable(configured, "ffprobe.exe");
        return Path.GetFullPath(path);
    }

    private string ResolveManagedPath(string relative)
    {
        var root = Path.GetFullPath(paths.ToolsDirectory) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(paths.ToolsDirectory, relative));
        if (Path.IsPathRooted(relative) || relative.Split(['\\', '/']).Any(segment => segment is "." or "..") ||
            !full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Managed tool state contains an unsafe path.");
        Organizer.OrganizerPathSafety.CheckAncestors(Organizer.OrganizerPathSafety.LocalPath(full));
        return full;
    }

    private ToolInstallationState ToState(PreparedToolInstallation installation) => new()
    {
        ReleaseIdentity = installation.ReleaseIdentity,
        Version = installation.Version,
        ExecutableRelativePath = Path.GetRelativePath(paths.ToolsDirectory, installation.ExecutablePath),
        FfprobeRelativePath = installation.FfprobePath is { } path ? Path.GetRelativePath(paths.ToolsDirectory, path) : null,
        Sha256 = installation.Sha256
    };

    private ToolInfo GetInfo(ExternalToolKind kind)
    {
        lock (stateLock) return kind switch
        {
            ExternalToolKind.YtDlp => YtDlp,
            ExternalToolKind.Ffmpeg => Ffmpeg,
            ExternalToolKind.Deno => Deno,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void SetInfo(ToolInfo info)
    {
        if (info.Status != ToolStatus.Failed && info.FailureEvidence is not null)
            info = info with { FailureEvidence = null };
        bool changed;
        lock (stateLock)
        {
            changed = GetInfo(info.Kind).Status != info.Status;
            if (info.Kind == ExternalToolKind.YtDlp) YtDlp = info;
            else if (info.Kind == ExternalToolKind.Ffmpeg) Ffmpeg = info;
            else Deno = info;
        }
        if (reportStartup && changed)
            logger.Event(new(DiagnosticModule.Tools, DiagnosticStage.Initialize, DiagnosticOutcome.Progress, OperationId: startupOperation,
                Counts: new(Code: (int)info.Status, Context: (int)info.Kind)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private FailureEvidence ToolFailure(ExternalToolKind kind, DiagnosticStage stage, Guid operation, Exception error)
        => FailureEvidence.Record(logger, DiagnosticModule.Tools, stage, operation, reportStartup ? startupOperation : null,
            error, key: "Provisioning.AttentionBody", component: (int)kind);

    private ToolInstallationState? GetInstallation(ExternalToolKind kind)
    {
        lock (stateLock) return kind switch
        {
            ExternalToolKind.YtDlp => persistedState.YtDlp,
            ExternalToolKind.Ffmpeg => persistedState.Ffmpeg,
            ExternalToolKind.Deno => persistedState.Deno,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void SetInstallation(ExternalToolKind kind, ToolInstallationState? value)
    {
        lock (stateLock) SetInstallationUnsafe(kind, value);
    }

    private void SetInstallationUnsafe(ExternalToolKind kind, ToolInstallationState? value)
    {
        if (kind == ExternalToolKind.YtDlp) persistedState.YtDlp = value;
        else if (kind == ExternalToolKind.Ffmpeg) persistedState.Ffmpeg = value;
        else persistedState.Deno = value;
    }

    private ToolInstallationState? GetPendingInstallationUnsafe(ExternalToolKind kind) =>
        kind switch
        {
            ExternalToolKind.YtDlp => persistedState.PendingYtDlp,
            ExternalToolKind.Ffmpeg => persistedState.PendingFfmpeg,
            ExternalToolKind.Deno => persistedState.PendingDeno,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    private void SetPendingInstallationUnsafe(ExternalToolKind kind, ToolInstallationState? value)
    {
        if (kind == ExternalToolKind.YtDlp) persistedState.PendingYtDlp = value;
        else if (kind == ExternalToolKind.Ffmpeg) persistedState.PendingFfmpeg = value;
        else persistedState.PendingDeno = value;
    }

    private static string ToolName(ExternalToolKind kind) => kind switch
    {
        ExternalToolKind.YtDlp => "yt-dlp",
        ExternalToolKind.Ffmpeg => "FFmpeg",
        ExternalToolKind.Deno => "Deno",
        _ => kind.ToString()
    };

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
