using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.WebRemote;

public sealed partial class WebRemoteHost
{
    private const int ReadApiVersion = 1;
    private const string ReadApiPrefix = "/api/v1";
    private const int MaxRequestBodyBytes = 8192;
    private const int DefaultPageSize = 30;
    private const int MaxQueryLength = 120;
    private const int MaxTitleLength = 512;

    private sealed record ReadLimits(int DefaultPageSize, int MaxPageSize, int MaxQueryLength, int MaxTitleLength);
    private sealed record ReadCapabilities(int ApiVersion, string[] Capabilities, ReadLimits Limits);
    private static readonly ReadCapabilities Capabilities = new(ReadApiVersion, ["status.read", "queue.page", "live.page", "queue.add"],
        new(DefaultPageSize, DefaultPageSize, MaxQueryLength, MaxTitleLength));

    // Legacy clients retain their original JSON shapes. Explicit projections keep the
    // entire desktop entities, including their extension data, out of the wire contract.
    private sealed record RemoteStatus(bool Paused, int Count, string Language, bool AuthenticationRequired,
        double? RemainingAdmissionSeconds, EngineReadiness? Readiness,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ApiVersion);

    private sealed record RemotePage<T>(int Page, int PageSize, int Total, T[] Items,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ApiVersion);

    private sealed record QueueEntry(Guid Id, int Position, string Title, string Status, string StatusText,
        double Progress, double? Speed, double? EtaSeconds, string Quality, string Container, string? Range,
        int RetryAttempt, int MaximumAttempts, string Priority, string PriorityText, string? Error, bool HasThumbnail);

    private sealed record LiveEntry(Guid Id, string Title, string State, string StateText, double RecordedSeconds,
        long Bytes, double? Speed, DateTimeOffset? NextCheckAt, DateTimeOffset? RetryAt, DateTimeOffset? ScheduledStartAt,
        int PartsCount, string StartPolicy, bool CanResume, bool IsActive, int RetryCount, string Quality, string Container,
        string? Error);

    private void MapReadApi(WebApplication app)
    {
        app.MapGet("/api/auth-mode", (HttpContext context) =>
        {
            var authenticationRequired = services.Settings.Current.WebRemoteRequireAuthentication;
            if (authenticationRequired)
                context.Response.Headers["X-MTD-API-Versions"] = ReadApiVersion.ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { authenticationRequired, desktopLanguage = services.Localization.Language });
        });

        var api = app.MapGroup(ReadApiPrefix);
        api.AddEndpointFilter((invocation, next) =>
        {
            var context = invocation.HttpContext;
            if (context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            {
                // Kestrel may close HTTP/1.x after it refuses to drain an oversized
                // body. Tell connection pools before they send another request.
                if (HttpProtocol.IsHttp11(context.Request.Protocol) || HttpProtocol.IsHttp10(context.Request.Protocol))
                    context.Response.Headers.Connection = "close";
                return ValueTask.FromResult<object?>(context.Request.ContentLength > MaxRequestBodyBytes
                    ? Results.StatusCode(StatusCodes.Status413PayloadTooLarge) : InvalidRequest());
            }
            return next(invocation);
        });
        api.MapGet("/capabilities", (HttpContext context) =>
        {
            var query = context.Request.Query;
            if (query.Count != 0)
            {
                if (query.Count != 1 || !query.TryGetValue("require", out var required) ||
                    required.Count > 8 || required.Any(name => name is not { Length: > 0 and <= 64 }))
                    return InvalidRequest();
                if (required.Any(name => !Capabilities.Capabilities.Contains(name, StringComparer.Ordinal)))
                    return Results.Json(new { error = "unsupported-capability" }, statusCode: StatusCodes.Status406NotAcceptable);
            }
            return Results.Json(Capabilities);
        });
        api.MapGet("/status", (HttpContext context) => context.Request.Query.Count == 0
            ? VersionedJson(context, ReadStatus(ReadApiVersion)) : InvalidRequest());
        api.MapGet("/queue/page", ReadVersionedQueuePage);
        api.MapGet("/live/page", ReadVersionedLivePage);
    }

    internal IResult ReadVersionedQueuePage(HttpContext context) => PageRequest.Parse(context.Request.Query) is { } page
        ? ReadQueuePage(context, page, context.RequestAborted) : InvalidRequest();

    internal IResult ReadVersionedLivePage(HttpContext context) => PageRequest.Parse(context.Request.Query) is { } page
        ? ReadLivePage(context, page, context.RequestAborted) : InvalidRequest();

    private static IResult InvalidRequest() => Results.BadRequest(new { error = "invalid-request" });

    private sealed record PageRequest(int Page, int PageSize, string? Status, string? Search, int? ApiVersion = null)
    {
        public bool IsValid => PageSize is > 0 and <= DefaultPageSize && Page >= 0 &&
            Page <= int.MaxValue / PageSize && Search is not { Length: > MaxQueryLength };

        public static PageRequest? Parse(IQueryCollection query)
        {
            if (query.Any(pair => pair.Value.Count != 1 || pair.Key is not ("page" or "pageSize" or "status" or "q")))
                return null;
            var size = DefaultPageSize;
            if (!int.TryParse(query["page"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var page) ||
                query.TryGetValue("pageSize", out var rawSize) &&
                !int.TryParse(rawSize.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out size)) return null;
            return new(page, size, query["status"], query["q"], ReadApiVersion);
        }

        public IResult Error() => ApiVersion is null ? Results.BadRequest() : InvalidRequest();
        public IResult Respond<T>(HttpContext context, int total, T[] items)
        {
            var result = new RemotePage<T>(Page, PageSize, total, items, ApiVersion);
            return ApiVersion is null ? Results.Json(result) : VersionedJson(context, result);
        }
    }

    private RemoteStatus ReadStatus(int? version = null) =>
        new(services.Queue.IsPaused, services.Queue.Count, services.Settings.Current.Language,
            services.Settings.Current.WebRemoteRequireAuthentication, services.Processor.RemainingAdmissionDelay?.TotalSeconds,
            services.Settings.Current.WebRemoteShareReadiness ? Readiness() : null, version);

    private IResult ReadQueuePage(HttpContext context, PageRequest request, CancellationToken token)
    {
        if (!request.IsValid || request.Status is not (null or "" or "queued" or "active" or "failed" or "completed"))
            return request.Error();
        var search = request.Search?.Trim();
        var locale = Locale(context);
        var v1 = request.ApiVersion.HasValue;
        var (items, total) = services.Queue.ReadPage(request.Page * request.PageSize, request.PageSize,
            item => MatchesStatus(item.Status, request.Status) &&
                (string.IsNullOrEmpty(search) || DisplayTitle(item.Title, item.SourceUrl, locale, v1)
                    .Contains(search, StringComparison.OrdinalIgnoreCase)), token);
        return request.Respond(context, total, items.Select(entry => QueueRow(entry.Item, entry.Position, locale, v1)).ToArray());
    }

    private IResult ReadLivePage(HttpContext context, PageRequest request, CancellationToken token)
    {
        if (!request.IsValid || request.Status is not (null or "" or "active" or "scheduled" or "recent"))
            return request.Error();
        var search = request.Search?.Trim();
        var locale = Locale(context);
        var v1 = request.ApiVersion.HasValue;
        var (items, total) = services.Live.ReadPage(request.Page * request.PageSize, request.PageSize,
            item => (string.IsNullOrEmpty(request.Status) || LiveGroup(item) == request.Status) &&
                (string.IsNullOrEmpty(search) || DisplayTitle(item.Title, item.SourceUrl, locale, v1)
                    .Contains(search, StringComparison.OrdinalIgnoreCase)), token);
        return request.Respond(context, total, items.Select(item => LiveRow(item, locale, v1)).ToArray());
    }

    private static QueueEntry QueueRow(DownloadQueueItem item, int position, LocalizationService locale, bool v1 = false)
    {
        var status = item.Status;
        var priority = item.Priority;
        return new(item.Id, position, DisplayTitle(item.Title, item.SourceUrl, locale, v1), status.ToString(),
            locale[$"Status.{status}"], item.ProgressPercent, item.SpeedBytesPerSecond, item.Eta?.TotalSeconds,
            locale[$"Quality.{QualityPreset.Find(item.QualityPresetId).Id}"], locale[$"Container.{item.PreferredVideoContainer}"],
            item.RequestedRange?.DisplayText, item.AttemptCount, item.MaximumAttempts, priority.ToString(),
            locale[$"Queue.Batch.{priority}"], DisplayError(item.FailureMessageKey, locale),
            !string.IsNullOrWhiteSpace(item.ThumbnailUrl));
    }

    private static LiveEntry LiveRow(LiveSession session, LocalizationService locale, bool v1 = false) =>
        new(session.Id, DisplayTitle(session.Title, session.SourceUrl, locale, v1), session.State.ToString(),
            locale[$"Live.State.{session.State}"], session.RecordedDuration.TotalSeconds, session.BytesWritten,
            session.CurrentSpeed, session.NextCheckAt, session.RetryAt, session.ScheduledStartAt, session.Parts.Count,
            session.StartPolicy.ToString(), session.CanResume, session.IsActive, session.ResumeCount,
            locale[$"Quality.{QualityPreset.Find(session.QualityPresetId).Id}"], "MKV", DisplayError(session.FailureMessageKey, locale));

    private static string? DisplayError(string? key, LocalizationService locale) =>
        key is { Length: > 0 and <= 128 } && locale.GetResources("en").ContainsKey(key) ? locale[key] : null;

    private static string DisplayTitle(string? title, string source, LocalizationService locale, bool v1)
    {
        // An unanalyzed LIVE session uses its complete source URL as the title.
        // Apply the same projection before filtering to avoid a search oracle.
        if (string.IsNullOrWhiteSpace(title)) return v1 ? locale["Details.Untitled"] : title ?? string.Empty;
        if (title == source || title.Contains("://", StringComparison.Ordinal) ||
            Path.IsPathFullyQualified(title.AsSpan().TrimStart()))
            return locale["Details.Untitled"];
        if (!v1 || title.Length <= MaxTitleLength) return title;
        var end = char.IsHighSurrogate(title[MaxTitleLength - 1]) ? MaxTitleLength - 1 : MaxTitleLength;
        return title[..end];
    }

    private static IResult VersionedJson<T>(HttpContext context, T model)
    {
        // The validator covers the exact localized representation, not a mutable
        // queue revision. No session data or response cache is retained by the host.
        context.RequestAborted.ThrowIfCancellationRequested();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(model, JsonSerializerOptions.Web);
        var tag = new EntityTagHeaderValue($"\"{Convert.ToHexString(SHA256.HashData(bytes))}\"");
        context.Response.GetTypedHeaders().ETag = tag;
        context.Response.Headers.Vary = "X-MTD-Language";
        if (context.Request.GetTypedHeaders().IfNoneMatch?.Any(candidate =>
                candidate.Equals(EntityTagHeaderValue.Any) || candidate.Compare(tag, useStrongComparison: false)) == true)
            return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Bytes(bytes, "application/json; charset=utf-8");
    }
}
