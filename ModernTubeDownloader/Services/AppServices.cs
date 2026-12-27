using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Services;

public sealed class AppServices : IDisposable
{
    private bool disposed;
    private readonly HttpClient httpClient;
    private int workStarted;
    public bool WorkStarted => Volatile.Read(ref workStarted) != 0;

    private AppServices(
        AppPaths paths,
        FileAppLogger logger,
        SettingsService settings,
        LocalizationService localization,
        AppAppearanceService appearance,
        ToolManager tools,
        YtDlpMetadataService metadata,
        DownloadQueueService queue,
        QueueProcessor processor,
        HistoryService history,
        ThumbnailCacheService thumbnails,
        HttpClient httpClient)
    {
        Paths = paths;
        Logger = logger;
        Settings = settings;
        Localization = localization;
        Appearance = appearance;
        Tools = tools;
        Metadata = metadata;
        Queue = queue;
        Processor = processor;
        History = history;
        Archives = new(paths);
        Thumbnails = thumbnails;
        this.httpClient = httpClient;
    }

    public AppPaths Paths { get; }
    public IAppLogger Logger { get; }
    internal DiagnosticsService Diagnostics { get; private set; } = null!;
    public SettingsService Settings { get; }
    public LocalizationService Localization { get; }
    public AppAppearanceService Appearance { get; }
    public ToolManager Tools { get; }
    public YtDlpMetadataService Metadata { get; }
    public YtDlpAuthenticationProvider Authentication { get; private set; } = null!;
    internal DownloadArtifactPublisher.JsonRefresh RefreshJson { get; private set; } = null!;
    internal Task RefreshRecovery { get; private set; } = Task.CompletedTask;
    public DownloadQueueService Queue { get; }
    public QueueProcessor Processor { get; }
    internal DownloadJobExecutor VODExecutor { get; private set; } = null!;
    internal PlaylistJoinService PlaylistJoin { get; private set; } = null!;
    public HistoryService History { get; }
    internal DownloadArchiveService Archives { get; }
    internal MediaVerificationService MediaVerification { get; private set; } = null!;
    public ThumbnailCacheService Thumbnails { get; }
    public ThumbnailToolService ThumbnailTool { get; private set; } = null!;
    public SystemNotificationCoordinator? Notifications { get; private set; }
    public LiveSessionService Live { get; private set; } = null!;
    public LiveRecordingScheduler LiveScheduler { get; private set; } = null!;
    public WebRemoteHost WebRemote { get; private set; } = null!;
    public SupportedSourcesService Sources { get; private set; } = null!;
    public SourceCheckService SourceCheck { get; private set; } = null!;
    internal LocalVodSearch LocalSearch { get; private set; } = null!;
    public ApplicationUpdateService Updates { get; private set; } = null!;
    public ModernTubeDownloader.Batch.BatchImportService Batch { get; private set; } = null!;
    internal DownloadPresetLibrary DownloadPresets { get; private set; } = null!;
    internal SavedListService SavedLists { get; private set; } = null!;
    internal ProfileBackupService Backups { get; private set; } = null!;
    public ModernTubeDownloader.Organizer.DownloadOrganizerService Organizer { get; private set; } = null!;
    internal UserExperienceService Experience { get; private set; } = null!;
    internal GitHubReleaseNotesService ReleaseNotes { get; private set; } = null!;

    public static AppServices Create(
        AppPaths paths,
        HttpClient? httpClient = null,
        IToolReleaseSource? releaseSource = null,
        IToolBinaryValidator? toolValidator = null,
        ModernFormsNext.Notifications.ISystemNotificationService? notifications = null,
        bool deferWorkStart = false)
    {
        return CreateCore(paths, httpClient, releaseSource, toolValidator, notifications, deferWorkStart, AppBranding.Version);
    }

    internal static AppServices CreateCore(AppPaths paths, HttpClient? httpClient,
        IToolReleaseSource? releaseSource, IToolBinaryValidator? toolValidator,
        ModernFormsNext.Notifications.ISystemNotificationService? notifications, bool deferWorkStart, string experienceVersion,
        FileAppLogger? startupLogger = null, Guid? startupOperation = null, Action<StartupPhase>? report = null,
        IQueueStorageProbe? storageProbe = null, IProcessRunner? ytDlpInvocations = null, HttpClient? thumbnailClient = null,
        SavedListReader? savedListReader = null)
    {
        using var createTiming = PerformanceDiagnostics.Measure("services.create");
        var startup = System.Diagnostics.Stopwatch.StartNew();
        paths.EnsureCreated();
        var restore = ProfileBackupService.RecoverAtStartup(paths);
        var logger = startupLogger ?? new FileAppLogger(paths.LogDirectory);
        report?.Invoke(StartupPhase.LoadSettings);
        logger.Event(new(DiagnosticModule.Settings, DiagnosticStage.Load, DiagnosticOutcome.Started, OperationId: startupOperation));
        var experience = UserExperienceService.OpenAsync(paths, logger, experienceVersion).GetAwaiter().GetResult();
        var settings = new SettingsService(paths, logger);
        using (PerformanceDiagnostics.Measure("settings.load")) settings.LoadAsync().GetAwaiter().GetResult();
        logger.SetDetail(settings.Current.Diagnostics.Advanced, settings.Current.Diagnostics.IncludeTrace);
        logger.Event(new(DiagnosticModule.Settings, DiagnosticStage.Load, DiagnosticOutcome.Completed, OperationId: startupOperation,
            DurationMs: startup.ElapsedMilliseconds));
        report?.Invoke(StartupPhase.CreateServices);
        if (experience.State.ExistingProfile && !experience.SettingsExisted) settings.PreserveLegacyUpdatePolicyWithoutSettings();
        else if (!experience.State.ExistingProfile && !experience.SettingsExisted) settings.Current.Updates.PolicyVersion = 1;
        var localization = new LocalizationService(settings.Current.Language);
        var appearance = new AppAppearanceService(settings, logger, Path.Combine(paths.RootDirectory, "appearance.json"));
        var processRunner = new AsyncProcessRunner(logger);
        httpClient ??= new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        if (!httpClient.DefaultRequestHeaders.UserAgent.Any())
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ModernTubeDownloader/1.0 (+https://github.com/ProGraMajster/ModernTubeDownloader)");
        releaseSource ??= new GitHubToolReleaseSource(httpClient);
        toolValidator ??= new ProcessToolBinaryValidator(processRunner);
        var packageInstaller = new ToolPackageInstaller(paths, new ToolDownloadService(httpClient), toolValidator);
        var tools = new ToolManager(paths, settings, releaseSource, packageInstaller, toolValidator, logger,
            startupOperation: startupOperation, runtimeProfileClient: httpClient);
        ModernTubeDownloader.Authentication.CookieJarLease.CleanupAbandoned(Path.Combine(paths.AuthenticationDirectory, "tmp"));
        var authentication = new YtDlpAuthenticationProvider(paths, settings);
        var ytDlpRunner = new YtDlpProcessRunner(processRunner, tools, logger, authentication)
            { Invocations = ytDlpInvocations ?? processRunner };
        var metadata = new YtDlpMetadataService(ytDlpRunner, settings, logger);
        report?.Invoke(StartupPhase.LoadData);
        var history = new HistoryService(paths, logger);
        var stageClock = System.Diagnostics.Stopwatch.StartNew();
        using (PerformanceDiagnostics.Measure("history.load")) history.LoadAsync().GetAwaiter().GetResult();
        logger.Event(new(DiagnosticModule.History, DiagnosticStage.Load,
            history.LoadFailed ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
            history.LoadFailed ? DiagnosticLevel.Warn : DiagnosticLevel.Info,
            OperationId: startupOperation, DurationMs: stageClock.ElapsedMilliseconds, Counts: new(Items: history.Count)));
        var queueStore = new QueuePersistenceService(paths, logger);
        var liveStore = new LiveSessionPersistenceService(paths, logger);
        stageClock.Restart();
        IReadOnlyList<DownloadQueueItem> loadedQueue;
        using (PerformanceDiagnostics.Measure("queue.read")) loadedQueue = queueStore.LoadAsync().GetAwaiter().GetResult();
        var queueReadMs = stageClock.ElapsedMilliseconds;
        // A damaged shared History makes this a diagnostic runtime. Do not
        // migrate/normalize otherwise valid stores before recovery and reopen.
        var migrated = false;
        Exception? migrationError = null;
        stageClock.Restart();
        using (PerformanceDiagnostics.Measure("live.migrate"))
            if (!history.LoadFailed && !queueStore.LoadFailed)
                try { migrated = liveStore.MigrateLoadedQueueAsync(queueStore, loadedQueue, settings).GetAwaiter().GetResult(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                { migrationError = error; }
        logger.Event(new(DiagnosticModule.Migration, DiagnosticStage.Load,
            history.LoadFailed || queueStore.LoadFailed ? DiagnosticOutcome.Skipped :
            migrationError is not null || liveStore.LoadFailed ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
            migrationError is not null || liveStore.LoadFailed ? DiagnosticLevel.Warn : DiagnosticLevel.Info,
            DurationMs: stageClock.ElapsedMilliseconds, Exception: migrationError));
        var live = new LiveSessionService(liveStore, settings, logger, () => !history.LoadFailed) { History = history };
        using (PerformanceDiagnostics.Measure("live.load")) live.LoadAsync().GetAwaiter().GetResult();
        var storageSafety = new QueueStorageSafety(storageProbe, () =>
            [paths.RootDirectory, paths.AuthenticationDirectory, settings.Current.TemporaryDirectory, settings.Current.FinalOutputDirectory]);
        var queue = new DownloadQueueService(queueStore, logger, settings, storageSafety, () => !history.LoadFailed);
        stageClock.Restart();
        using (PerformanceDiagnostics.Measure("queue.load"))
        {
            if (migrated || migrationError is not null)
                queue.LoadAsync().GetAwaiter().GetResult();
            else
                queue.ApplyLoadedQueue(loadedQueue);
        }
        logger.Event(new(DiagnosticModule.Queue, DiagnosticStage.Load,
            queue.LoadFailed ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
            queue.LoadFailed ? DiagnosticLevel.Warn : DiagnosticLevel.Info,
            DurationMs: queueReadMs + stageClock.ElapsedMilliseconds, Counts: new(Items: queue.Count)));
        if (migrationError is not null)
            storageSafety.Report(migrationError, persistence: true);
        if (live.LoadFailed)
            storageSafety.Report(new IOException("LIVE storage could not be loaded; preserve original data before recovery."), persistence: true);
        if (history.LoadFailed)
            storageSafety.Report(new IOException("History could not be loaded; preserve original data and reopen after recovery."), persistence: true);
        var ffmpeg = new FfmpegService(processRunner, tools, logger);
        var downloader = new DownloadJobExecutor(paths, settings, ytDlpRunner, metadata, ffmpeg, history, logger, storageSafety, queueStore);
        var processor = new QueueProcessor(queue, downloader, settings, logger);
        var liveScheduler = new LiveRecordingScheduler(live,
            new LiveRecordingExecutor(settings, ytDlpRunner, metadata, ffmpeg, history, logger, storageSafety)
                { SaveSession = live.SaveAsync },
            new YtDlpLiveAvailabilityProbe(metadata), settings, logger);
        var thumbnails = new ThumbnailCacheService(paths, logger, () => settings.Current.DownloadThumbnail, thumbnailClient,
            diskBudgetBytes: () => settings.Current.ThumbnailDiskBudgetMiB * 1024L * 1024);
        var services = new AppServices(paths, logger, settings, localization, appearance, tools, metadata, queue, processor, history, thumbnails, httpClient);
        services.PlaylistJoin = new(paths, settings, queue, history, tools, logger);
        downloader.PlaylistJoin = services.PlaylistJoin;
        services.MediaVerification = new(history, settings, logger, (row, timeout, token) =>
            ffmpeg.VerifyFinalizedFileAsync(row.FinalPath, row.FileSizeBytes, row.DurationSeconds, timeout, token));
        services.DownloadPresets = new(paths);
        services.Experience = experience;
        services.ReleaseNotes = new(paths, httpClient, logger);
        services.ThumbnailTool = new(metadata.AnalyzeAsync, thumbnails, paths, logger);
        services.Live = live;
        services.Updates = new ApplicationUpdateService(paths, settings, httpClient, logger);
        services.Authentication = authentication;
        services.LiveScheduler = liveScheduler;
        if (notifications is not null)
        {
            services.Notifications = new(notifications, () => settings.Current.Notifications, localization, logger,
                thumbnails.GetCachedNotificationPath);
            services.Notifications.Attach(queue, live);
        }
        if (PerformanceDiagnostics.Enabled)
        {
            PerformanceDiagnostics.Set("history.records", history.Count);
            PerformanceDiagnostics.Set("queue.records", queue.Snapshot().Count);
            PerformanceDiagnostics.BitmapBytes = () => thumbnails.DecodedBytes + Views.ThumbnailImageBinding.OwnedBytes;
            PerformanceDiagnostics.SampleSources = () =>
            {
                PerformanceDiagnostics.Set("thumbnail.cachedBytes", thumbnails.CachedBytes);
                PerformanceDiagnostics.Set("thumbnail.cachedCount", thumbnails.CachedCount);
                PerformanceDiagnostics.Set("thumbnail.pending", thumbnails.PendingCount);
                PerformanceDiagnostics.Set("thumbnail.active", thumbnails.ActiveLoads);
                PerformanceDiagnostics.Set("thumbnail.displayCopiesBytes", Views.ThumbnailImageBinding.OwnedBytes);
            };
        }
        report?.Invoke(StartupPhase.Tools);
        tools.Start();
        services.Sources = new SupportedSourcesService(tools, processRunner, logger);
        services.SourceCheck = new SourceCheckService(metadata, logger);
        services.LocalSearch = new(ytDlpRunner.ReadLocalSearchAsync);
        services.VODExecutor = downloader;
        services.RefreshJson = new(paths, queue, history, settings, ytDlpRunner, logger);
        services.RefreshRecovery = services.RefreshJson.RecoverPendingAsync();
        services.Batch = new(new ModernTubeDownloader.Batch.BatchSessionStore(Path.Combine(paths.RootDirectory, "Batch")),
            services.SourceCheck.CheckLocalAsync, queue, settings, logger, completedHistoryIds: () => history.LoadFailed
                ? throw new IOException("History could not be loaded; Batch completion evidence is unavailable.")
                : history.Snapshot().Where(entry => !entry.WasLiveRecording && entry.Status == "Completed")
                    .Select(entry => entry.QueueItemId).ToHashSet());
        using (PerformanceDiagnostics.Measure("batch.initialize")) services.Batch.InitializeAsync().GetAwaiter().GetResult();
        services.Organizer = new(paths, history, queue, settings, logger, probeRelinkMedia: (path, size, duration, token) =>
            ffmpeg.VerifyFinalizedFileAsync(path, size, duration, TimeSpan.FromSeconds(8), token));
        services.Updates.UpdatePrepared += (_, version) => services.Notifications?.UpdateReady(version);
        services.Batch.AnalysisCompleted += (_, counts) => services.Notifications?.BatchCompleted(counts.Analyzed, counts.Total);
        services.WebRemote = new WebRemoteHost(services);
        services.Diagnostics = new(services, logger, startup.ElapsedMilliseconds);
        services.SavedLists = new(services, ytDlpRunner, savedListReader);
        services.SavedLists.Notified += (source, changes) => services.Notifications?.SavedListChanged(source.Id, changes);
        services.Backups = new(services, restore);
        logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Initialize, DiagnosticOutcome.Completed,
            OperationId: startupOperation, DurationMs: startup.ElapsedMilliseconds));
        if (!deferWorkStart) services.StartWorkAsync().GetAwaiter().GetResult();
        return services;
    }

    /// <summary>One canonical admission point; startup updates finish before these workers are admitted.</summary>
    public async Task StartWorkAsync()
    {
        await RefreshRecovery.ConfigureAwait(false);
        if (History.LoadFailed) return;
        if (Interlocked.Exchange(ref workStarted, 1) != 0) return;
        Processor.Start();
        LiveScheduler.Start();
        SavedLists.Start();
        Backups.Start();
        using (PerformanceDiagnostics.Measure("remote.initialize")) await WebRemote.ReconcileAsync().ConfigureAwait(false);
    }

    public async Task ShutdownAsync()
    {
        var shutdown = System.Diagnostics.Stopwatch.StartNew();
        var operation = Guid.NewGuid();
        Logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Shutdown, DiagnosticOutcome.Started, OperationId: operation));
        // A failed journal/checkpoint must still drain every process owner. Keep
        // the failure observable so an updater cannot treat this as a clean exit.
        var failures = new List<Exception>();
        async Task Drain(string name, Func<Task> stop)
        {
            try { await stop().ConfigureAwait(false); }
            catch (Exception error)
            {
                Logger.Error($"Shutdown stage {name} failed; remaining owners will still be stopped.", error);
                failures.Add(error);
            }
        }
        await Drain("updates", Updates.StopAsync).ConfigureAwait(false);
        await Drain("release notes", ReleaseNotes.StopAsync).ConfigureAwait(false);
        await Drain("profile backups", Backups.StopAsync).ConfigureAwait(false);
        await Drain("saved lists", SavedLists.StopAsync).ConfigureAwait(false);
        await Drain("batch", Batch.StopAsync).ConfigureAwait(false);
        await Drain("JSON refresh recovery", () => RefreshRecovery).ConfigureAwait(false);
        await Drain("organizer", Organizer.StopAsync).ConfigureAwait(false);
        if (Notifications is not null) await Drain("notifications", () => Notifications.DisposeAsync().AsTask()).ConfigureAwait(false);
        await Drain("remote", WebRemote.StopAsync).ConfigureAwait(false);
        await Drain("workers", () => Task.WhenAll(Processor.StopAsync(), LiveScheduler.StopAsync())).ConfigureAwait(false);
        await Drain("media verification", MediaVerification.StopAsync).ConfigureAwait(false);
        await Drain("tools", Tools.StopAsync).ConfigureAwait(false);
        await Drain("thumbnail recency", () => Thumbnails.FlushUsageAsync()).ConfigureAwait(false);
        if (!Queue.IsReadOnly) await Drain("queue checkpoint", () => Queue.SaveAsync()).ConfigureAwait(false);
        if (!Settings.LoadFailed) await Drain("settings checkpoint", () => Settings.SaveAsync()).ConfigureAwait(false);
        if (!History.LoadFailed) await Drain("history checkpoint", () => History.SaveAsync()).ConfigureAwait(false);
        Logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Shutdown,
            failures.Count == 0 ? DiagnosticOutcome.Completed : DiagnosticOutcome.Failed,
            failures.Count == 0 ? DiagnosticLevel.Info : DiagnosticLevel.Error, OperationId: operation,
            DurationMs: shutdown.ElapsedMilliseconds, Counts: new(Errors: failures.Count)));
        if (failures.Count != 0) throw new AggregateException("Application shutdown preserved one or more storage/service failures.", failures);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        Diagnostics.Dispose();
        WebRemote.Dispose();
        Updates.Dispose();
        Backups.Dispose();
        SavedLists.Dispose();
        Batch.Dispose();
        Organizer.Dispose();
        MediaVerification.Dispose();
        Thumbnails.Dispose();
        Processor.Dispose();
        LiveScheduler.Dispose();
        Sources.Dispose();
        Appearance.Dispose();
        httpClient.Dispose();
        if (Logger is IDisposable disposableLogger)
            disposableLogger.Dispose();
    }
}
