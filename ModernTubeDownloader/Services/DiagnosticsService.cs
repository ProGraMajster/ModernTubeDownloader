using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Services;

internal sealed partial class DiagnosticsService : IDisposable
{
    private readonly AppServices services;
    private readonly FileAppLogger logger;
    private readonly CancellationTokenSource stop = new();
    private readonly long startupMs;
    private readonly Lazy<object> hardware = new(DiagnosticHardware.Read);
    private readonly Task sampling;
    private bool enabled;
    private int disposed;
    internal DiagnosticLogReader Reader { get; }
    internal bool WriteFailed => logger.LastError != 0;

    internal DiagnosticsService(AppServices services, FileAppLogger logger, long startupMs)
    {
        this.services = services;
        this.logger = logger;
        this.startupMs = startupMs;
        Reader = new(services.Paths);
        Analysis = new(Reader);
        enabled = services.Settings.Current.Diagnostics.Advanced;
        logger.SetDetail(enabled, services.Settings.Current.Diagnostics.IncludeTrace);
        logger.CaptureOperationContext(services.Settings.Current.Diagnostics.MonitorResponsiveness);
        services.Settings.Changed += SettingsChanged;
        sampling = Task.Run(SampleAsync);
    }

    private void SettingsChanged(object? sender, EventArgs args)
    {
        var config = services.Settings.Current.Diagnostics;
        logger.SetDetail(config.Advanced, config.IncludeTrace);
        logger.CaptureOperationContext(config.MonitorResponsiveness);
        if (config.Advanced && !enabled) Snapshot();
        enabled = config.Advanced;
    }

    internal void Snapshot() => _ = Task.Run(() =>
    {
        try
        {
            if (stop.IsCancellationRequested) return;
            var snapshot = CaptureEnvironment();
            logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Snapshot, DiagnosticOutcome.Completed,
                DurationMs: startupMs, Counts: CollectionState()) { Snapshot = snapshot });
        }
        catch (Exception error)
        {
            logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Snapshot, DiagnosticOutcome.Unavailable,
                DiagnosticLevel.Warn, Exception: error));
        }
    });

    private DiagnosticCounters CollectionState() => new(History: services.History.Count, Queue: services.Queue.Count,
        Live: services.Live.Count, Active: ProcessActivity.Count + (services.Organizer.IsBusy ? 1 : 0) + (services.Batch.IsOperating ? 1 : 0));

    internal Task<long?> SizeAsync() => Task.Run<long?>(() =>
    {
        var stats = new DiagnosticReadStats();
        var logs = DiagnosticLogFiles.List(services.Paths.LogDirectory, () => stats.UnavailableFiles++)
            .Concat(DiagnosticLogReader.InstallerLogs(services.Paths.RootDirectory, stats));
        long total = 0;
        foreach (var file in logs)
        {
            try { total += file.Length; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { stats.UnavailableFiles++; }
        }
        return stats.UnavailableFiles > 0 ? null : total;
    });

    internal Task<int> RemoveOldAsync() => Task.Run(() =>
    {
        var removed = DiagnosticLogFiles.RemoveOld(services.Paths.LogDirectory, DateTimeOffset.UtcNow);
        logger.Event(new(DiagnosticModule.Logging, DiagnosticStage.Retention, DiagnosticOutcome.Completed, Counts: new(Files: removed)));
        return removed;
    });

    internal string Summary() => $"ModernTubeDownloader {FileAppLogger.ApplicationVersion}\n" +
        $"Windows {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})\n" +
        $".NET {Environment.Version} ({RuntimeInformation.ProcessArchitecture})\n" +
        $"UI: {services.Appearance.InterfaceMode}; {services.Localization.Language}\n" +
        $"Queue: {services.Queue.Count}; History: {services.History.Count}; LIVE: {services.Live.Count}";

    internal DiagnosticEnvironment CaptureEnvironment()
    {
        var assembly = typeof(DiagnosticsService).Assembly;
        var framework = AppBranding.FrameworkVersion.Split('+', 2);
        string? Metadata(string name) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(value => value.Key == name)?.Value;
        return new(new
        {
            version = AppBranding.Version, assemblyVersion = assembly.GetName().Version?.ToString(),
            informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            commit = Metadata("SourceCommit"), configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
            modernFormsNext = framework[0], modernFormsNextCommit = framework.Length == 2 ? framework[1] : null,
            modernFormsNextNuGetVersion = Metadata("ModernFormsNextNuGetVersion"),
            dotnet = RuntimeInformation.FrameworkDescription,
            targetFramework = assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName,
            targetPlatform = assembly.GetCustomAttribute<System.Runtime.Versioning.TargetPlatformAttribute>()?.PlatformName,
            runtimeSource = RuntimeSource(),
            elevated = IsElevated(), processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            ui = services.Appearance.InterfaceMode.ToString(), theme = services.Appearance.Profile.Global.Theme.ToString(),
            language = services.Localization.Language, startupMs,
            migration = new { setup = services.Experience.State.Setup.ToString(), existingProfile = services.Experience.State.ExistingProfile,
                settingsReadable = !services.Settings.LoadFailed, historyReadable = !services.History.LoadFailed, liveReadable = !services.Live.LoadFailed },
            counts = CollectionState(),
            storeBytes = new { settings = StoreSize(services.Paths.SettingsFile), queue = StoreSize(services.Paths.QueueFile),
                history = StoreSize(services.Paths.HistoryFile), live = StoreSize(services.Paths.LiveSessionsFile) },
            nativeHostHealthRecorded = File.Exists(Path.Combine(services.Paths.AuthenticationDirectory, "bridge-health.json"))
        }, hardware.Value, new[]
        {
            DiagnosticHardware.ReadDrive("Profile", services.Paths.RootDirectory),
            DiagnosticHardware.ReadDrive("Installation", AppContext.BaseDirectory),
            DiagnosticHardware.ReadDrive("Downloads", services.Settings.Current.FinalOutputDirectory),
            DiagnosticHardware.ReadDrive("Temporary", services.Settings.Current.TemporaryDirectory)
        }, GetAssemblyVersions());
    }

    private static string? RuntimeSource()
    {
        var coreLibrary = typeof(object).Assembly.Location;
        if (!Path.IsPathFullyQualified(coreLibrary) || Path.GetDirectoryName(coreLibrary) is not { } runtime ||
            !File.Exists(Path.Combine(runtime, "coreclr.dll"))) return null;
        return runtime.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)
            ? "Bundled" : "Shared";
    }

    private static long? StoreSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool? IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (System.Security.SecurityException) { return null; }
    }

    private static object GetAssemblyVersions()
    {
        return new[]
        {
            "ModernTubeDownloader.dll", "ModernTubeDownloader.Authentication.dll", "ModernFormsNext.dll",
            "ModernFormsNext.WindowKit.dll", "ModernFormsNext.WindowKit.Backend.Windows.dll",
            "ModernFormsNext.SystemNotifications.WinRT.dll", "ModernFormsNext.SystemNotifications.AppSdk.dll",
            "updater/ModernTubeDownloader.Updater.dll", "native-host/ModernTubeDownloader.NativeHost.dll"
        }.Select(name =>
        {
            try { return new { name, status = "Available", version = AssemblyName.GetAssemblyName(Path.Combine(AppContext.BaseDirectory, name)).Version?.ToString() }; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException)
            { return new { name, status = error is FileNotFoundException or DirectoryNotFoundException ? "Missing" : "Unavailable", version = (string?)null }; }
        }).ToArray();
    }

    internal Task<(int Included, int Excluded)> ExportAsync(string destination, bool all, CancellationToken token) =>
        ExportAsync(destination, new DiagnosticFilter(From: DateTimeOffset.UtcNow.AddDays(all ? -14 : -1)), token);

    internal Task<(int Included, int Excluded)> ExportAsync(string destination, DiagnosticFilter filter, CancellationToken token) =>
        Task.Run(() => ExportCoreAsync(destination, filter, token), token);

    private async Task<(int Included, int Excluded)> ExportCoreAsync(string destination, DiagnosticFilter filter, CancellationToken token)
    {
        var id = Guid.NewGuid();
        var watch = Stopwatch.StartNew();
        logger.Event(new(DiagnosticModule.Logging, DiagnosticStage.Export, DiagnosticOutcome.Started, OperationId: id));
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".mtd-diagnostics-{id:N}.tmp");
        var created = false;
        try
        {
            var stats = new DiagnosticReadStats();
            var loss = new LoggerLoss(filter.From, filter.Until, filter.Session);
            var eligible = Reader.List(stats);
            var available = eligible.Length + DiagnosticLogFiles.List(services.Paths.LogDirectory).Count(file => !DiagnosticLogFiles.IsEventFile(file.Name));
            int included = 0;
            long includedEvents = 0;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                created = true;
                using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
                var environment = CaptureEnvironment();
                Write("system-info.json", environment.System);
                Write("application-info.json", environment.Application);
                Write("assembly-versions.json", environment.Assemblies);
                Write("storage-summary.json", environment.Storage);
                var settings = services.Settings.Current;
                Write("settings-redacted.json", new { language = services.Localization.Language, settings.MaxSimultaneousDownloads,
                    settings.Updates.AutomaticChecks, mode = settings.Updates.Mode.ToString(), settings.Updates.InstallAtStartup,
                    settings.Diagnostics.Advanced, settings.Diagnostics.IncludeTrace, webRemoteEnabled = settings.EnableWebRemote });
                foreach (var source in eligible)
                {
                    token.ThrowIfCancellationRequested();
                    var count = await CopyEventsAsync(source, archive, included, filter, stats, loss, token).ConfigureAwait(false);
                    if (count == 0) continue;
                    ++included;
                    includedEvents += count;
                }
                // Search strings are user input and can contain private values.
                var current = filter.Session is null || filter.Session == logger.SessionId ? logger.Status : null;
                Write("manifest.json", new { schemaVersion = 1, eventSchemaVersion = 1, scope = filter with { Search = null, EventName = null },
                    searchApplied = !string.IsNullOrWhiteSpace(filter.Search), eventNameApplied = !string.IsNullOrWhiteSpace(filter.EventName),
                    includedEvents, includedFiles = included, excludedFiles = available - included,
                    stats.UnavailableFiles, stats.Malformed, stats.Incomplete,
                    loggerLoss = new
                    {
                        observedReports = loss.Reports, observedDroppedNormal = loss.Normal, observedDroppedPriority = loss.Priority,
                        currentSessionTotals = current is null ? null : new
                        {
                            current.DroppedNormal, current.DroppedPriority, pending = current.Pending,
                            writeFailureObserved = current.LastFailure != 0
                        },
                        mayBeIncomplete = loss.Reports > 0 || current is { DroppedNormal: > 0 } or { DroppedPriority: > 0 } or { LastFailure: not 0 }
                    } });
                var lines = new[] { Summary(), $"Structured log files included: {included}. Files excluded by scope, format, access or safety: {available - included}." };
                using var text = new StreamWriter(archive.CreateEntry("diagnostic-summary.txt").Open());
                text.Write(string.Join("\n\n", lines));

                void Write(string name, object value)
                {
                    token.ThrowIfCancellationRequested();
                    using var entry = archive.CreateEntry(name).Open();
                    JsonSerializer.Serialize(entry, value, DiagnosticRecord.Json);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            created = false;
            logger.Event(new(DiagnosticModule.Logging, DiagnosticStage.Export, DiagnosticOutcome.Completed, OperationId: id,
                DurationMs: watch.ElapsedMilliseconds, Counts: new(Files: included, Errors: available - included)));
            return (included, available - included);
        }
        catch (Exception error)
        {
            logger.Event(new(DiagnosticModule.Logging, DiagnosticStage.Export,
                error is OperationCanceledException ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Failed,
                error is OperationCanceledException ? DiagnosticLevel.Info : DiagnosticLevel.Error,
                OperationId: id, DurationMs: watch.ElapsedMilliseconds, Exception: error));
            throw;
        }
        finally
        {
            if (created)
                try { File.Delete(temporary); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed class LoggerLoss(DateTimeOffset? from, DateTimeOffset? until, Guid? session)
    {
        internal int Reports { get; private set; }
        internal long Normal { get; private set; }
        internal long Priority { get; private set; }

        internal void Observe(DiagnosticRecord row)
        {
            if (row is not { Module: DiagnosticModule.Logging, Stage: DiagnosticStage.Run, Outcome: DiagnosticOutcome.Skipped, Counts: { } counts } ||
                row.Timestamp < from || row.Timestamp >= until || session is { } id && row.ApplicationSessionId != id) return;
            Reports++;
            // Imported records are untrusted. Keep aggregate counts within the numeric range.
            Normal += Math.Clamp(counts.Dropped ?? 0, 0, long.MaxValue - Normal);
            Priority += Math.Clamp(counts.Errors ?? 0, 0, long.MaxValue - Priority);
        }
    }

    private static async Task<long> CopyEventsAsync(DiagnosticLogSource source, ZipArchive zip, int index,
        DiagnosticFilter filter, DiagnosticReadStats stats, LoggerLoss loss, CancellationToken token)
    {
        StreamWriter? output = null;
        long count = 0;
        try
        {
            await foreach (var row in DiagnosticLogReader.ReadAsync(source.File, stats, token).ConfigureAwait(false))
            {
                if (!source.Installer) loss.Observe(row);
                if (!filter.Matches(row)) continue;
                var folder = source.Installer ? "updater" : "logs";
                output ??= new StreamWriter(zip.CreateEntry($"{folder}/events-{index:D3}.jsonl").Open());
                await output.WriteLineAsync(JsonSerializer.Serialize(row, DiagnosticRecord.Json).AsMemory(), token).ConfigureAwait(false);
                count++;
            }
        }
        finally { if (output is not null) await output.DisposeAsync().ConfigureAwait(false); }
        return count;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        services.Settings.Changed -= SettingsChanged;
        DetachDispatcher();
        stop.Cancel();
        _ = sampling.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}
