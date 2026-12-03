using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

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

    public ValueTask DisposeAsync() => Interlocked.Exchange(ref release, null)?.Invoke() ?? ValueTask.CompletedTask;
}

public sealed class ToolManager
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

    public ToolManager(
        AppPaths paths,
        SettingsService settings,
        IToolReleaseSource releaseSource,
        ToolPackageInstaller installer,
        IToolBinaryValidator validator,
        IAppLogger logger,
        Func<DateTimeOffset>? utcNow = null, Guid? startupOperation = null)
    {
        this.paths = paths;
        this.settings = settings;
        this.releaseSource = releaseSource;
        this.installer = installer;
        this.validator = validator;
        this.logger = logger;
        this.startupOperation = startupOperation;
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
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

    public async Task<ToolUsageLease> AcquireAsync(ExternalToolKind kind, CancellationToken cancellationToken = default)
    {
        await Start().WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (stateLock)
        {
            var tool = GetInfo(kind);
            if (!tool.Installed || string.IsNullOrWhiteSpace(tool.ExecutablePath))
                throw new InvalidOperationException(tool.ErrorMessage ?? $"{tool.ToolName} is not ready.");
            usageCounts[kind]++;
            return new ToolUsageLease(kind, tool.ExecutablePath, tool.FfprobePath, () => ReleaseAsync(kind),
                tool.InstalledVersion, tool.ManagedByApplication);
        }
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
            await CheckToolForUpdateAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await CheckToolForUpdateAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await CheckToolForUpdateAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
            persistedState.LastToolUpdateCheck = utcNow();
            await SaveStateAsync(cancellationToken).ConfigureAwait(false);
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
                persistedState = await AtomicJsonFile.ReadAsync<ToolManagerState>(paths.ToolStateFile).ConfigureAwait(false) ?? new ToolManagerState();
            }
            catch (Exception ex)
            {
                logger.Error("Could not read the managed-tool state; installed paths will be rediscovered through a fresh install.", ex);
                persistedState = new ToolManagerState();
            }
            ApplyPendingAtStartup();
            var cancellationToken = lifetimeCancellation.Token;
            await InspectConfiguredToolAsync(ExternalToolKind.YtDlp, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Ffmpeg, cancellationToken).ConfigureAwait(false);
            await InspectConfiguredToolAsync(ExternalToolKind.Deno, cancellationToken).ConfigureAwait(false);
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

        if (EngineStatus == DownloadEngineStatus.Ready &&
            (persistedState.LastToolUpdateCheck is null || utcNow() - persistedState.LastToolUpdateCheck >= UpdateCheckInterval))
        {
            lock (stateLock)
                backgroundUpdateTask = Task.Run(() => CheckForUpdatesAsync(force: false, lifetimeCancellation.Token));
        }
    }

    private void ApplyPendingAtStartup()
    {
        if (persistedState.PendingYtDlp is not null)
        {
            persistedState.YtDlp = persistedState.PendingYtDlp;
            persistedState.PendingYtDlp = null;
        }
        if (persistedState.PendingFfmpeg is not null)
        {
            persistedState.Ffmpeg = persistedState.PendingFfmpeg;
            persistedState.PendingFfmpeg = null;
        }
        if (persistedState.PendingDeno is not null)
        {
            persistedState.Deno = persistedState.PendingDeno;
            persistedState.PendingDeno = null;
        }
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
            var executable = ResolveManagedPath(installation.ExecutableRelativePath);
            var ffprobe = installation.FfprobeRelativePath is { Length: > 0 } relative ? ResolveManagedPath(relative) : null;
            SetInfo(GetInfo(kind) with { Status = ToolStatus.Verifying });
            var version = await validator.ValidateAsync(kind, executable, ffprobe, cancellationToken).ConfigureAwait(false);
            SetInfo(new ToolInfo
            {
                Kind = kind,
                ToolName = ToolName(kind),
                Status = ToolStatus.Ready,
                Installed = true,
                InstalledVersion = string.IsNullOrWhiteSpace(installation.Version) ? version : installation.Version,
                ExecutablePath = executable,
                FfprobePath = ffprobe,
                ManagedByApplication = true,
                LastChecked = persistedState.LastToolUpdateCheck
            });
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
        }, cancellationToken).ConfigureAwait(false);
        var installation = ToState(prepared);
        var pending = false;
        lock (stateLock)
        {
            if (isUpdate && usageCounts[kind] > 0)
            {
                SetPendingInstallationUnsafe(kind, installation);
                pending = true;
            }
            else
            {
                SetInstallationUnsafe(kind, installation);
                SetPendingInstallationUnsafe(kind, null);
            }
        }
        if (pending)
        {
            SetInfo(previous with
            {
                Status = ToolStatus.UpdatePending,
                LatestVersion = release.DisplayVersion,
                UpdateAvailable = true,
                ErrorMessage = "The verified update will activate when the current operation finishes."
            });
        }
        else
        {
            SetInfo(new ToolInfo
            {
                Kind = kind,
                ToolName = ToolName(kind),
                Status = ToolStatus.Ready,
                Installed = true,
                InstalledVersion = prepared.Version,
                LatestVersion = release.DisplayVersion,
                ExecutablePath = prepared.ExecutablePath,
                FfprobePath = prepared.FfprobePath,
                ManagedByApplication = true,
                LastChecked = utcNow()
            });
        }
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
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
        var operation = Guid.NewGuid();
        using var correlation = ProcessLogContext.Begin(operation, 0, "tool-activation");
        try
        {
            ToolInstallationState? pending;
            lock (stateLock)
            {
                if (usageCounts[kind] != 0 || (pending = GetPendingInstallationUnsafe(kind)) is null)
                    return;
                SetInstallationUnsafe(kind, pending);
                SetPendingInstallationUnsafe(kind, null);
            }
            await InspectConfiguredToolAsync(kind, CancellationToken.None).ConfigureAwait(false);
            await SaveStateAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.Error($"Could not activate the pending {ToolName(kind)} update.", ex);
            var current = GetInfo(kind);
            SetInfo(current with
            {
                Status = ToolStatus.Failed,
                ErrorMessage = $"Pending update activation failed: {ex.Message}",
                FailureEvidence = ToolFailure(kind, DiagnosticStage.Initialize, operation, ex)
            });
        }
        finally
        {
            operationGate.Release();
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
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Managed tool state contains an unsafe path.");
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
