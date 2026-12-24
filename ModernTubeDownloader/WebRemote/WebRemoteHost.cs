using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Infrastructure;
using Microsoft.Extensions.Hosting;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Core.YtDlp;
using SkiaSharp;

namespace ModernTubeDownloader.WebRemote;

/// <summary>In-process, opt-in HTTP adapter over the desktop application's existing services.</summary>
public sealed class WebRemoteHost : IDisposable
{
    private readonly AppServices services;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly SemaphoreSlim addGate = new(2, 2);
    private WebApplication? application;
    private string token = NewToken();
    private string? runningAddress;
    private int runningPort;
    private bool runningHttps;
    private bool runningAuthentication;
    private X509Certificate2? serverCertificate;
    private readonly LocalizationService polish = new("pl");
    private readonly LocalizationService english = new("en");
    public const string SessionCookie = "mtd-remote-session";
    private bool disposed;
    private bool stopping;

    public WebRemoteHost(AppServices services)
    {
        this.services = services;
        Certificates = new WebRemoteCertificateStore(services.Paths);
        services.Settings.Changed += SettingsChanged;
    }

    public event EventHandler? Changed;
    public bool IsRunning => application is not null;
    public string? Address => runningAddress is null ? null : $"{(runningHttps ? "https" : "http")}://{runningAddress}:{runningPort}/";
    public WebRemotePairing Pairing { get; } = new();
    public WebRemoteCertificateStore Certificates { get; }
    public string Token => token;
    public string? LastError { get; private set; }

    public static IReadOnlyList<string> AvailableAddresses()
    {
        try
        {
            var addresses = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == OperationalStatus.Up)
                .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                .Select(unicast => unicast.Address)
                .Where(IsPrivateLanAddress)
                .Select(address => address.ToString())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(address => address, StringComparer.Ordinal)
                .ToList();
            addresses.Insert(0, IPAddress.Loopback.ToString());
            return addresses;
        }
        catch (NetworkInformationException) { return [IPAddress.Loopback.ToString()]; }
    }

    public void RegenerateToken()
    {
        token = NewToken();
        Pairing.Stop();
        if (IsRunning && services.Settings.Current.WebRemoteRequireAuthentication) Pairing.Start();
        services.Logger.Info("Web remote token regenerated; existing browser sessions invalidated.");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RegeneratePairingCode()
    {
        Pairing.Regenerate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task GenerateCertificateAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            var address = IPAddress.Parse(services.Settings.Current.WebRemoteBindAddress);
            await Task.Run(() => Certificates.Generate(address)).ConfigureAwait(false);
            if (runningHttps) await StopCoreAsync().ConfigureAwait(false);
        }
        finally { lifecycle.Release(); }
        await ReconcileAsync().ConfigureAwait(false);
    }

    public async Task ReconcileAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (stopping) return;
            var config = services.Settings.Current;
            if (!config.EnableWebRemote)
            {
                await StopCoreAsync().ConfigureAwait(false);
                LastError = null;
                return;
            }
            if (application is not null && runningAddress == config.WebRemoteBindAddress && runningPort == config.WebRemotePort &&
                runningHttps == config.WebRemoteUseHttps)
            {
                if (runningAuthentication != config.WebRemoteRequireAuthentication)
                {
                    token = NewToken();
                    Pairing.Stop();
                    runningAuthentication = config.WebRemoteRequireAuthentication;
                    if (runningAuthentication) Pairing.Start();
                }
                if (runningAuthentication) Pairing.EnsureCode();
                return;
            }
            await StopCoreAsync().ConfigureAwait(false);
            if (!IPAddress.TryParse(config.WebRemoteBindAddress, out var bindIp) ||
                !AvailableAddresses().Contains(bindIp.ToString(), StringComparer.Ordinal))
                throw new WebRemoteCertificateException("Settings.RemoteInvalidBind");
            var certificate = config.WebRemoteUseHttps ? Certificates.Load(bindIp) : null;
            WebApplication app;
            try { app = Build(bindIp, config.WebRemotePort, certificate); }
            catch { certificate?.Dispose(); throw; }
            try { await app.StartAsync().ConfigureAwait(false); }
            catch { await app.DisposeAsync().ConfigureAwait(false); certificate?.Dispose(); throw; }
            application = app;
            serverCertificate = certificate;
            runningAddress = bindIp.ToString();
            runningPort = config.WebRemotePort;
            runningHttps = config.WebRemoteUseHttps;
            runningAuthentication = config.WebRemoteRequireAuthentication;
            if (runningAuthentication) Pairing.Start();
            LastError = null;
            services.Logger.Event(new(DiagnosticModule.WebRemote, DiagnosticStage.Startup, DiagnosticOutcome.Completed));
        }
        catch (Exception ex)
        {
            LastError = ex is WebRemoteCertificateException known ? services.Localization[known.MessageKey] : services.Localization["Settings.RemoteStartFailed"];
            services.Logger.Error("Web remote could not start.", ex);
        }
        finally
        {
            lifecycle.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task StopAsync()
    {
        stopping = true;
        services.Settings.Changed -= SettingsChanged;
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { lifecycle.Release(); Changed?.Invoke(this, EventArgs.Empty); }
    }

    private async Task StopCoreAsync()
    {
        Pairing.Stop();
        token = NewToken();
        if (application is null) return;
        var app = application;
        application = null;
        runningAddress = null;
        runningPort = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await app.StopAsync(timeout.Token).ConfigureAwait(false); }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
            serverCertificate?.Dispose();
            serverCertificate = null;
        }
        services.Logger.Event(new(DiagnosticModule.WebRemote, DiagnosticStage.Shutdown, DiagnosticOutcome.Completed));
    }

    private WebApplication Build(IPAddress bindIp, int port, X509Certificate2? certificate)
    {
        // Never inherit a developer exception page from the desktop process environment.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 8192;
            kestrel.Listen(bindIp, port, endpoint => { if (certificate is not null) endpoint.UseHttps(certificate); });
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                        AutoReplenishment = true
                    }));
            options.AddFixedWindowLimiter("mutation", limiter =>
            {
                limiter.PermitLimit = 20;
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.QueueLimit = 0;
            });
        });
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (Exception ex)
            {
                services.Logger.Error("Web remote request failed.", ex);
                if (!context.Response.HasStarted)
                {
                    context.Response.Clear();
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    await context.Response.WriteAsJsonAsync(new { error = "server-error" });
                }
            }
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' blob:; connect-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
            var expectedOrigin = $"{(certificate is null ? "http" : "https")}://{bindIp}:{port}";
            if (!string.Equals(context.Request.Host.Host, bindIp.ToString(), StringComparison.Ordinal) ||
                context.Request.Host.Port != port ||
                (context.Request.Headers.Origin.Count > 0 &&
                 !string.Equals(context.Request.Headers.Origin.ToString(), expectedOrigin, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var hasBearer = Authenticate(context.Request.Headers.Authorization.ToString());
            var hasSession = Pairing.Authenticate(context.Request.Cookies[SessionCookie]);
            if (context.Request.Path.StartsWithSegments("/api") &&
                !string.Equals(context.Request.Path.Value, "/api/auth-mode", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(context.Request.Path.Value, "/api/pair", StringComparison.OrdinalIgnoreCase) &&
                services.Settings.Current.WebRemoteRequireAuthentication &&
                !hasBearer && !hasSession)
            {
                services.Logger.Event(new(DiagnosticModule.WebRemote, DiagnosticStage.Validate, DiagnosticOutcome.Denied, DiagnosticLevel.Warn));
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            // Cookie-authorized mutations and pairing require an explicit same-origin browser request.
            // Diagnostic bearer clients retain the existing API; no bearer is exposed in the browser UI.
            if (context.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(context.Request.Method) &&
                !hasBearer && (!string.Equals(context.Request.Headers.Origin.ToString(), expectedOrigin, StringComparison.OrdinalIgnoreCase) ||
                context.Request.Headers["X-MTD-Request"] != "1"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });
        app.MapGet("/", () => Asset("index.html", "text/html; charset=utf-8"));
        app.MapGet("/app.css", () => Asset("app.css", "text/css; charset=utf-8"));
        app.MapGet("/remote-queue.css", () => Asset("remote-queue.css", "text/css; charset=utf-8"));
        app.MapGet("/time-input.css", () => Asset("time-input.css", "text/css; charset=utf-8"));
        app.MapGet("/time-input.js", () => Asset("time-input.js", "text/javascript; charset=utf-8"));
        app.MapGet("/support.js", () => Asset("support.js", "text/javascript; charset=utf-8"));
        app.MapGet("/app.js", () => Asset("app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/i18n.js", () => Asset("i18n.js", "text/javascript; charset=utf-8"));
        app.MapGet("/locales.json", () => Results.Json(RemoteLocalizationCatalog.Current.Value));
        app.MapPost("/api/pair", (PairRequest request, HttpContext context) =>
        {
            if (!services.Settings.Current.WebRemoteRequireAuthentication) return Results.Conflict(new { error = "pairing-disabled" });
            if (request.Code is not { Length: > 0 and <= 16 }) return Results.BadRequest(new { error = "pairing-invalid" });
            var result = Pairing.Pair(request.Code, context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            if (result.Session is null) return Results.Json(new { error = result.Error }, statusCode: result.Error == "pairing-rate-limit" ? 429 : 400);
            context.Response.Cookies.Append(SessionCookie, result.Session, CookieOptions(context.Request.IsHttps));
            return Results.Ok();
        });
        app.MapPost("/api/logout", (HttpContext context) =>
        {
            Pairing.Logout(context.Request.Cookies[SessionCookie]);
            context.Response.Cookies.Delete(SessionCookie, CookieOptions(context.Request.IsHttps));
            return Results.Ok();
        });
        app.MapGet("/api/auth-mode", () => Results.Json(new
        {
            authenticationRequired = services.Settings.Current.WebRemoteRequireAuthentication,
            desktopLanguage = services.Localization.Language
        }));
        app.MapGet("/api/status", () => Results.Json(new
        {
            paused = services.Queue.IsPaused,
            count = services.Queue.Count,
            language = services.Settings.Current.Language,
            authenticationRequired = services.Settings.Current.WebRemoteRequireAuthentication,
            remainingAdmissionSeconds = services.Processor.RemainingAdmissionDelay?.TotalSeconds,
            readiness = services.Settings.Current.WebRemoteShareReadiness ? Readiness() : null
        }));
        app.MapGet("/api/queue", (HttpContext context) => Results.Json(services.Queue.Snapshot()
            .Select((item, index) => QueueRow(item, index + 1, Locale(context))).ToArray()));
        app.MapGet("/api/queue/page", (HttpContext context, int page, string? status, string? q, CancellationToken token) =>
        {
            const int pageSize = 30;
            if (page < 0 || page > int.MaxValue / pageSize || q is { Length: > 120 } ||
                status is not (null or "" or "queued" or "active" or "failed" or "completed"))
                return Results.BadRequest();
            var query = q?.Trim();
            var (items, total) = services.Queue.ReadPage(page * pageSize, pageSize,
                item => MatchesStatus(item.Status, status) &&
                    (string.IsNullOrEmpty(query) || item.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) == true), token);
            var locale = Locale(context);
            return Results.Json(new { page, pageSize, total, items = items.Select(entry => QueueRow(entry.Item, entry.Position, locale)).ToArray() });
        });
        app.MapGet("/api/queue/{id:guid}/thumbnail", async (Guid id, CancellationToken cancellationToken) =>
        {
            var item = services.Queue.Find(id);
            if (item?.ThumbnailUrl is not { Length: > 0 } thumbnailUrl) return Results.NotFound();
            using var bitmap = await services.Thumbnails.GetAsync(thumbnailUrl, cancellationToken);
            if (bitmap is null) return Results.NotFound();
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 80);
            return Results.File(data.ToArray(), "image/png");
        });
        app.MapPost("/api/queue/add", AddAsync).RequireRateLimiting("mutation");
        app.MapGet("/api/queue/presets", ReadPresetsAsync);
        app.MapPost("/api/queue/{id:guid}/priority", SetPriorityAsync).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/{id:guid}/cancel", (Guid id, HttpContext context) => ActionResult("cancel", id,
            services.Processor.CancelActive(id), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/{id:guid}/retry", (Guid id, HttpContext context) => ActionResult("retry", id,
            services.Queue.Retry(id), context)).RequireRateLimiting("mutation");
        app.MapDelete("/api/queue/{id:guid}", (Guid id, HttpContext context) => ActionResult("remove", id,
            services.Queue.Remove(id), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/{id:guid}/up", (Guid id, HttpContext context) => ActionResult("move-up", id,
            services.Queue.MoveBy(id, -1), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/{id:guid}/down", (Guid id, HttpContext context) => ActionResult("move-down", id,
            services.Queue.MoveBy(id, 1), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/pause", (HttpContext context) => PauseResult(true, context)).RequireRateLimiting("mutation");
        app.MapPost("/api/queue/resume", (HttpContext context) => PauseResult(false, context)).RequireRateLimiting("mutation");
        app.MapGet("/api/live", (HttpContext context) => Results.Json(services.Live.Snapshot()
            .Select(session => LiveRow(session, Locale(context))).ToArray()));
        app.MapGet("/api/live/page", (HttpContext context, int page, string? status, string? q, CancellationToken token) =>
        {
            const int pageSize = 30;
            if (page < 0 || page > int.MaxValue / pageSize || q is { Length: > 120 } ||
                status is not (null or "" or "active" or "scheduled" or "recent"))
                return Results.BadRequest();
            var query = q?.Trim();
            var (items, total) = services.Live.ReadPage(page * pageSize, pageSize,
                item => (string.IsNullOrEmpty(status) || LiveGroup(item) == status) &&
                    (string.IsNullOrEmpty(query) || item.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) == true), token);
            var locale = Locale(context);
            return Results.Json(new { page, pageSize, total, items = items.Select(item => LiveRow(item, locale)).ToArray() });
        });
        app.MapPost("/api/live/{id:guid}/stop", (Guid id, HttpContext context) => ActionResult("live-stop", id,
            services.Live.StopAndSave(id), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/live/{id:guid}/cancel", (Guid id, HttpContext context) => ActionResult("live-cancel", id,
            services.Live.Cancel(id), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/live/{id:guid}/resume", (Guid id, HttpContext context) => ActionResult("live-resume", id,
            services.Live.Resume(id), context)).RequireRateLimiting("mutation");
        app.MapPost("/api/live/analyze", async (LiveAnalyzeRequest request, CancellationToken token) =>
        {
            if (!YtDlpMetadataService.TryValidateSourceUrl(request.Url ?? string.Empty, out var url, out _))
                return Results.BadRequest(new { error = "invalid-url" });
            await addGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var metadata = await services.Metadata.AnalyzeAsync(url, token).ConfigureAwait(false);
                return Results.Json(new { title = metadata.Title, kind = MediaAvailabilityPolicy.Classify(metadata).ToString(),
                    scheduledStart = metadata.ReleaseTimestamp, openInApp = true });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failure = DownloadFailureClassifier.Classify(ex);
                return failure.Category == DownloadFailureCategory.Upcoming
                    ? Results.Json(new { kind = "Upcoming", openInApp = true })
                    : Results.BadRequest(new { error = "analysis-failed" });
            }
            finally { addGate.Release(); }
        }).RequireRateLimiting("mutation");
        return app;
    }

    private IResult PauseResult(bool paused, HttpContext context)
    {
        services.Queue.SetPaused(paused);
        services.Logger.Info($"Web remote action={(paused ? "pause" : "resume")} ClientIp={context.Connection.RemoteIpAddress} Result=ok");
        return Results.Ok();
    }

    private sealed record EngineReadiness(string Engine, bool YtDlp, bool Ffmpeg, bool Deno, bool StorageBlocked,
        string? QueueBlock, int Active);

    private EngineReadiness Readiness()
    {
        var storage = services.Queue.Storage.State;
        var engine = services.Tools.EngineStatus;
        var readOnly = services.Queue.IsReadOnly;
        var block = readOnly ? "readOnly" : storage.Kind switch
        {
            StorageFailureKind.DiskFull => "diskFull",
            StorageFailureKind.InsufficientSpace => "lowSpace",
            StorageFailureKind.DirectoryUnavailable => "directory",
            _ when storage.PersistenceDegraded => "persistence",
            _ when services.Queue.IsPaused => "paused",
            _ when engine is DownloadEngineStatus.Preparing or DownloadEngineStatus.Failed => "engine",
            _ => null
        };
        return new(engine.ToString(), services.Tools.YtDlp.Installed, services.Tools.Ffmpeg.Installed, services.Tools.Deno.Installed,
            storage.IsBlocked || readOnly, block, services.Processor.ActiveCount + services.LiveScheduler.ActiveCount);
    }

    private static bool MatchesStatus(DownloadStatus actual, string? filter) => filter switch
    {
        "queued" => actual is DownloadStatus.Queued or DownloadStatus.Waiting,
        "active" => actual is DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing,
        "failed" => actual == DownloadStatus.Failed,
        "completed" => actual == DownloadStatus.Completed,
        _ => true
    };

    private static object QueueRow(DownloadQueueItem item, int position, LocalizationService locale) => new
    {
        id = item.Id, position, title = item.Title, status = item.Status.ToString(),
        statusText = locale[$"Status.{item.Status}"],
        progress = item.ProgressPercent, speed = item.SpeedBytesPerSecond,
        etaSeconds = item.Eta?.TotalSeconds,
        quality = locale[$"Quality.{QualityPreset.Find(item.QualityPresetId).Id}"],
        container = locale[$"Container.{item.PreferredVideoContainer}"],
        range = item.RequestedRange?.DisplayText,
        retryAttempt = item.AttemptCount, maximumAttempts = item.MaximumAttempts,
        priority = item.Priority.ToString(), priorityText = locale[$"Queue.Batch.{item.Priority}"],
        error = item.FailureMessageKey is { } key ? locale[key] : null,
        hasThumbnail = !string.IsNullOrWhiteSpace(item.ThumbnailUrl)
    };

    private static string LiveGroup(LiveSession item) => item.IsActive || item.State == LiveSessionState.Pending ? "active" :
        item.State == LiveSessionState.WaitingForLive ? "scheduled" : "recent";

    private static object LiveRow(LiveSession session, LocalizationService locale) => new
    {
        id = session.Id, title = session.Title, state = session.State.ToString(),
        stateText = locale[$"Live.State.{session.State}"],
        recordedSeconds = session.RecordedDuration.TotalSeconds, bytes = session.BytesWritten,
        speed = session.CurrentSpeed, nextCheckAt = session.NextCheckAt, retryAt = session.RetryAt,
        scheduledStartAt = session.ScheduledStartAt, partsCount = session.Parts.Count,
        startPolicy = session.StartPolicy.ToString(), canResume = session.CanResume,
        isActive = session.IsActive, retryCount = session.ResumeCount,
        quality = locale[$"Quality.{session.QualityPresetId}"], container = "MKV",
        error = session.FailureMessageKey is { } key ? locale[key] : null
    };

    private async Task<IResult> ReadPresetsAsync(CancellationToken token)
    {
        try { return Results.Json((await services.DownloadPresets.ReadAsync(token))
            .Where(preset => preset.Options.Media?.Workflow?.Network is null && preset.Options.Media?.Output?.Comments != true)
            .Select(preset => new { preset.Id, preset.Name }).ToArray()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            services.Logger.Error("Web Remote could not read the named presets.", error);
            return Results.Conflict(new { error = "presetUnavailable" });
        }
    }

    private async Task<IResult> SetPriorityAsync(Guid id, PriorityRequest request, HttpContext context, CancellationToken token)
    {
        if (request.Priority is not ("High" or "Normal" or "Low"))
            return Results.BadRequest(new { error = "invalid-input" });
        var value = Enum.Parse<DownloadPriority>(request.Priority);
        var preview = services.Queue.PreviewBatch(QueueBatchAction.Priority, value, new HashSet<Guid> { id });
        if (preview.Entries[0].Skip == QueueBatchSkip.NoChange && !services.Queue.IsReadOnly && !services.Queue.Storage.State.IsBlocked)
            return ActionResult("priority", id, true, context);
        try
        {
            var result = await services.Queue.CommitBatchAsync(preview, token);
            return ActionResult("priority", id, result == QueueBatchResult.Committed, context);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            services.Logger.Error("Web Remote could not save the selected queue priority.", error);
            return Results.Conflict();
        }
    }

    private LocalizationService Locale(HttpContext context) => context.Request.Headers["X-MTD-Language"].ToString() switch
    {
        "pl" => polish, "en" => english, _ => services.Localization
    };

    private static CookieOptions CookieOptions(bool secure) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = secure, IsEssential = true,
        Path = "/", MaxAge = WebRemotePairing.SessionLifetime
    };

    private IResult ActionResult(string action, Guid id, bool success, HttpContext context)
    {
        services.Logger.Info($"Web remote action={action} ItemId={id} ClientIp={context.Connection.RemoteIpAddress} Result={(success ? "ok" : "rejected")}");
        return success ? Results.Ok() : Results.Conflict();
    }

    private async Task<IResult> AddAsync(AddRequest request, HttpContext context, CancellationToken cancellationToken)
    {
        if (request.Url is not { Length: > 0 and <= 2048 } ||
            !YtDlpMetadataService.TryValidateSourceUrl(request.Url, out var url, out _) ||
            new Uri(url).Scheme != Uri.UriSchemeHttps ||
            !IsAllowedMediaHost(new Uri(url).Host) ||
            !TryRange(request, out var range))
            return Results.BadRequest(new { error = "invalid-input" });
        PreferredVideoContainer? explicitContainer = null;
        if (request.Container is { } requestedContainer)
        {
            if (!Enum.TryParse<PreferredVideoContainer>(requestedContainer, true, out var parsed) || !Enum.IsDefined(parsed))
                return Results.BadRequest(new { error = "invalid-input" });
            explicitContainer = parsed;
        }
        if ((request.PresetId is null && (request.Quality is null || explicitContainer is null)) ||
            (request.Quality is not null && !QualityPreset.All.Any(preset => preset.Id == request.Quality)))
            return Results.BadRequest(new { error = "invalid-input" });
        if (!await addGate.WaitAsync(0, cancellationToken)) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        try
        {
            QueueBatchAddResult result;
            var preset = QualityPreset.Find(request.Quality);
            var container = explicitContainer ?? services.Settings.Current.PreferredVideoContainer;
            var subtitles = request.UseSubtitleDefaults == true
                ? services.Settings.Current.SubtitleDefaults.Copy() : new SubtitleOptions();
            var sponsorBlock = request.UseSponsorBlockDefaults == true
                ? services.Settings.Current.SponsorBlockDefaults.Copy() : new SponsorBlockOptions();
            EffectiveDownloadPreset? resolved = null;
            if (request.PresetId is { } id)
            {
                try
                {
                    var named = (await services.DownloadPresets.ReadAsync(cancellationToken)).FirstOrDefault(entry => entry.Id == id);
                    if (named is null) return Results.Conflict(new { error = "presetUnavailable" });
                    if (named.Options.Media?.Workflow?.Network is not null || named.Options.Media?.Output?.Comments == true)
                        return Results.Conflict(new { error = "presetUnavailable" });
                    resolved = DownloadPresetLibrary.Resolve(services.Settings.Current, named, range, request.Quality, explicitContainer,
                        request.UseSubtitleDefaults.HasValue ? subtitles : null, request.UseSponsorBlockDefaults.HasValue ? sponsorBlock : null);
                }
                catch (DownloadOptionException error)
                { return Results.BadRequest(new { error = DownloadOptionCompatibilityValidator.WebRemoteCode(error.Issue) }); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException)
                {
                    services.Logger.Error("Web Remote could not apply the named preset.", error);
                    return Results.Conflict(new { error = "presetUnavailable" });
                }
                preset = resolved.Quality;
                container = resolved.Container;
                subtitles = resolved.Subtitles;
                sponsorBlock = resolved.SponsorBlock;
            }
            var compatibility = DownloadOptionCompatibilityValidator.Check(range, subtitles, sponsorBlock, container);
            if (compatibility != DownloadOptionIssue.None)
                return Results.BadRequest(new { error = DownloadOptionCompatibilityValidator.WebRemoteCode(compatibility) });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            if (YtDlpMetadataService.IsPlaylistUrl(url))
            {
                var playlist = await services.Metadata.AnalyzePlaylistAsync(url, timeout.Token);
                var selection = new PlaylistSelection(playlist);
                var candidates = DownloadPreparation.PreparePlaylist(selection, preset, container, range,
                    subtitles, sponsorBlock, resolved, RemoteSubtitleLevel(request.UseSubtitleDefaults, resolved));
                result = services.Queue.AddRangeSkippingDuplicates(candidates);
            }
            else
            {
                var metadata = await services.Metadata.AnalyzeAsync(url, timeout.Token);
                if (MediaAvailabilityPolicy.Classify(metadata) is MediaAvailabilityKind.ActiveLive or MediaAvailabilityKind.Upcoming)
                    return Results.BadRequest(new { error = "live-open-in-app" });
                if (range.Validate(metadata.DurationSeconds, MediaAvailabilityPolicy.Classify(metadata) == MediaAvailabilityKind.ActiveLive) is not null)
                    return Results.BadRequest(new { error = "invalid-range" });
                var item = DownloadPreparation.PrepareVideo(metadata, preset, container, range,
                    subtitles, sponsorBlock, resolved, RemoteSubtitleLevel(request.UseSubtitleDefaults, resolved));
                result = services.Queue.AddRangeSkippingDuplicates([item]);
            }
            services.Logger.Event(new(DiagnosticModule.WebRemote, DiagnosticStage.Import, DiagnosticOutcome.Completed,
                Counts: new(Items: result.Added, Duplicates: result.DuplicatesSkipped)));
            return Results.Json(new { result.Added, result.DuplicatesSkipped,
                warning = DownloadOptionCompatibilityValidator.WarningKey(sponsorBlock) is not null
                    ? "sponsorblock-remove-experimental" : null });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (Exception ex)
        {
            services.Logger.Error("Web remote add failed.", ex);
            return Results.BadRequest(new { error = AddErrorCode(ex) });
        }
        finally { addGate.Release(); }
    }

    private static YtDlpConfigurationLevel RemoteSubtitleLevel(bool? useDefaults, EffectiveDownloadPreset? preset) =>
        useDefaults switch
        {
            true => YtDlpConfigurationLevel.Global,
            false => YtDlpConfigurationLevel.Job,
            _ => preset?.SubtitleLevel ?? YtDlpConfigurationLevel.Defaults
        };

    internal static string AddErrorCode(Exception error) => DownloadFailureClassifier.Classify(error).Category switch
    {
        DownloadFailureCategory.CookieFileMissing => "cookie-file-missing",
        DownloadFailureCategory.CookieFileUnreadable => "cookie-file-unreadable",
        DownloadFailureCategory.CookieFileUnsupported => "cookie-file-unsupported",
        DownloadFailureCategory.CookieFileRejected => "cookie-file-rejected",
        DownloadFailureCategory.CookieDatabaseLocked => "cookie-database-locked",
        DownloadFailureCategory.CookieProfileUnavailable => "cookie-profile-unavailable",
        DownloadFailureCategory.CookieUnavailable => "cookie-unavailable",
        _ => "analysis-failed"
    };

    private static bool TryRange(AddRequest request, out MediaTimeRange range)
    {
        range = MediaTimeRange.Full;
        if (string.Equals(request.RangeMode, "full", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(request.From) && string.IsNullOrWhiteSpace(request.To);
        if (!string.Equals(request.RangeMode, "custom", StringComparison.OrdinalIgnoreCase) ||
            !MediaTimeRange.TryParseTime(request.From, out var start) ||
            !MediaTimeRange.TryParseTime(request.To, out var end)) return false;
        range = new MediaTimeRange(MediaRangeMode.Custom, start, end);
        return range.Validate(null) is null;
    }

    private static bool IsAllowedMediaHost(string host) =>
        host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);

    private bool Authenticate(string header)
    {
        if (header.Length is < 10 or > 80 || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var submitted = DecodeToken(header[7..]);
            var expected = DecodeToken(token);
            return submitted.Length == expected.Length && CryptographicOperations.FixedTimeEquals(submitted, expected);
        }
        catch (FormatException) { return false; }
    }

    private static byte[] DecodeToken(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '='));
    }

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 ||
               bytes[0] == 172 && bytes[1] is >= 16 and <= 31;
    }

    private static IResult Asset(string name, string contentType)
    {
        var assembly = typeof(WebRemoteHost).Assembly;
        var resourceName = $"ModernTubeDownloader.WebRemote.wwwroot.{name}";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing web remote resource: {name}");
        using var reader = new StreamReader(stream);
        return Results.Text(reader.ReadToEnd(), contentType);
    }

    private void SettingsChanged(object? sender, EventArgs e) => _ = ReconcileAsync();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stopping = true;
        services.Settings.Changed -= SettingsChanged;
    }

    public sealed record AddRequest(string? Url, string? Quality, string? Container, string? RangeMode, string? From, string? To,
        bool? UseSubtitleDefaults = null, bool? UseSponsorBlockDefaults = null, Guid? PresetId = null);
    [System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
    public sealed record PriorityRequest(string? Priority);
    public sealed record LiveAnalyzeRequest(string? Url);
    public sealed record PairRequest(string? Code);
}
