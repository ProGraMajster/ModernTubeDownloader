using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.WebRemote;

internal static class WebRemoteAdmission
{
    // Freeze the ordered v1 command fields independently of JSON input order,
    // HTTP credentials, server defaults and any later metadata analysis.
    internal static QueueAdmissionKey Key(Guid requestId, WebRemoteHost.AddRequest request)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            operation = "queue.add.v1",
            request.Url, request.Quality, request.Container, request.RangeMode, request.From, request.To,
            request.UseSubtitleDefaults, request.UseSponsorBlockDefaults, request.PresetId
        }, JsonSerializerOptions.Web);
        return new(requestId, Convert.ToHexString(SHA256.HashData(payload)));
    }
}

public sealed partial class WebRemoteHost
{
    private sealed record AdmissionOperation(QueueAdmissionKey Key, Func<bool> IsAuthorized);
    private sealed record AdmissionResponse(int ApiVersion, Guid RequestId, int Added, int DuplicatesSkipped, string? Warning);
    private static readonly JsonSerializerOptions AdmissionOptions = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4
    };

    private async Task<IResult> AddVersionedAsync(HttpContext context, CancellationToken token)
    {
        var http = context.Request;
        if (http.ContentLength > MaxRequestBodyBytes)
        {
            if (HttpProtocol.IsHttp11(http.Protocol) || HttpProtocol.IsHttp10(http.Protocol))
                context.Response.Headers.Connection = "close";
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        if (http.Query.Count != 0 || !http.Headers.TryGetValue("Idempotency-Key", out var ids) ||
            ids.Count != 1 || !Guid.TryParseExact(ids[0], "D", out var id))
            return InvalidRequest();
        if (!http.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        // The middleware checked host, origin and the CSRF header. Bind this
        // operation to the same credential, including at the atomic replace.
        var bearer = http.Headers.Authorization.ToString();
        var cookie = http.Cookies[SessionCookie];
        bool IsAuthorized() => !stopping && IsRunning && services.Settings.Current.EnableWebRemote &&
            services.Settings.Current.WebRemoteRequireAuthentication &&
            (bearer.Length != 0 ? Authenticate(bearer) : Pairing.Authenticate(cookie));

        AddRequest? request;
        try { request = await http.ReadFromJsonAsync<AddRequest>(AdmissionOptions, token).ConfigureAwait(false); }
        catch (BadHttpRequestException error) { return Results.StatusCode(error.StatusCode); }
        catch (JsonException) { return InvalidRequest(); }
        catch (InvalidOperationException) { return InvalidRequest(); }
        if (request is null) return InvalidRequest();

        var operation = new AdmissionOperation(WebRemoteAdmission.Key(id, request), IsAuthorized);
        var known = services.Queue.CheckAdmission(operation.Key, operation.IsAuthorized);
        return known.State == QueueAdmissionState.New
            ? await PrepareAndAddAsync(request, operation, token).ConfigureAwait(false)
            : AdmissionResult(known);
    }

    private async Task<IResult> PublishAdmissionAsync(AdmissionOperation operation,
        IReadOnlyList<DownloadQueueItem> candidates, bool warn, CancellationToken token)
    {
        QueueAdmissionResult result;
        try
        {
            result = await services.Queue.AdmitAsync(operation.Key, candidates, warn,
                operation.IsAuthorized, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (result is { State: QueueAdmissionState.Accepted, Receipt: { } accepted })
            services.Logger.Event(new(DiagnosticModule.WebRemote, DiagnosticStage.Import, DiagnosticOutcome.Completed,
                Counts: new(Items: accepted.Added, Duplicates: accepted.DuplicatesSkipped)));
        return AdmissionResult(result);
    }

    private static IResult AdmissionResult(QueueAdmissionResult result) => result.State switch
    {
        QueueAdmissionState.Accepted or QueueAdmissionState.Replayed when result.Receipt is { } receipt =>
            Results.Json(new AdmissionResponse(ReadApiVersion, receipt.RequestId, receipt.Added, receipt.DuplicatesSkipped,
                receipt.SponsorWarning ? "sponsorblock-remove-experimental" : null)),
        QueueAdmissionState.Conflict => Results.Conflict(new { error = "idempotency-conflict" }),
        QueueAdmissionState.Expired => Results.Json(new { error = "idempotency-expired" }, statusCode: StatusCodes.Status410Gone),
        QueueAdmissionState.Invalid => InvalidRequest(),
        QueueAdmissionState.Denied => Results.Unauthorized(),
        QueueAdmissionState.Full => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
    };
}
