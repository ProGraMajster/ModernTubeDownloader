using ModernTubeDownloader.Models;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Authentication;

namespace ModernTubeDownloader.Services;

public sealed class SourceCheckService(YtDlpMetadataService metadata, IAppLogger logger)
{
    public Task<SourceCheckResult> CheckAsync(string sourceUrl, CancellationToken token = default) =>
        CheckCoreAsync(sourceUrl, local: false, token);

    internal Task<SourceCheckResult> CheckLocalAsync(string sourceUrl, CancellationToken token) =>
        CheckCoreAsync(sourceUrl, local: true, token);

    private async Task<SourceCheckResult> CheckCoreAsync(string sourceUrl, bool local, CancellationToken token)
    {
        if (!YtDlpMetadataService.TryValidateSourceUrl(sourceUrl, out var url, out _))
            return new(string.Empty, null, null, null, "Downloads.InvalidUrl");
        try
        {
            var result = await (local ? metadata.AnalyzeLocalSourceAsync(url, token) : metadata.AnalyzeSourceAsync(url, token)).ConfigureAwait(false);
            var facts = ExtractorIdentityService.Facts(result);
            var playlist = facts.Kind == SourceMediaKind.Playlist ? PlaylistMetadata.Parse(result.RawJson, url) : null;
            var restricted = facts.Availability is "private" or "needs_auth" or "premium_only" or "subscriber_only";
            return new(url, result, playlist, facts, result.MetadataOnly ? "Analysis.MetadataOnly" : null, AuthenticationMayBeRequired: restricted,
                OpenLive: facts.Kind is SourceMediaKind.ActiveLive or SourceMediaKind.Upcoming);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            var failure = DownloadFailureClassifier.Classify(ex);
            var unexpected = ex is not (ExternalProcessException or MediaAvailabilityException or CookieFileException or
                CookieRefreshException or CookieSecurityException or TimeoutException);
            var parent = ProcessLogContext.ParentOperationId;
            if (unexpected && parent is null)
                logger.Event(new(DiagnosticModule.Downloads, DiagnosticStage.Metadata, DiagnosticOutcome.Failed, DiagnosticLevel.Error,
                    Guid.NewGuid(), Exception: ex));
            var auth = failure.Category is DownloadFailureCategory.Authentication or DownloadFailureCategory.Private or
                DownloadFailureCategory.CookieFileRejected or DownloadFailureCategory.CookieFileMissing or
                DownloadFailureCategory.CookieFileUnreadable;
            return new(url, null, null, null, unexpected ? "Error.Download.Unknown" : failure.Category switch
            {
                DownloadFailureCategory.Unsupported => "Sources.Unsupported",
                DownloadFailureCategory.HttpNotFound => "Error.Download.Unavailable",
                _ => failure.UserMessageKey
            }, !unexpected && auth, !unexpected && failure.Category is (DownloadFailureCategory.Upcoming or DownloadFailureCategory.ActiveLive))
            { Failure = failure, UnexpectedError = unexpected ? ex : null };
        }
    }
}
