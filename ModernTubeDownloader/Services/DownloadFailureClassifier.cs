using System.Text.RegularExpressions;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Authentication;

namespace ModernTubeDownloader.Services;

public enum DownloadFailureCategory
{
    Unknown, HttpForbidden, HttpNotFound, RateLimited, ServerError, Timeout,
    Network, Private, Unavailable, Authentication, Unsupported, Format,
    Ffmpeg, Disk, ActiveLive, Upcoming, ArchiveProcessing, Cancelled,
    CookieProfileUnavailable, CookieDatabaseLocked, CookieUnavailable,
    CookieFileMissing, CookieFileUnreadable, CookieFileUnsupported, CookieFileRejected,
    LiveDisconnected
}

public sealed record DownloadFailure(
    DownloadFailureCategory Category, int? HttpStatus, bool Retryable,
    string UserMessageKey, string TechnicalSummary, int? ExitCode);

public static partial class DownloadFailureClassifier
{
    [GeneratedRegex(@"\b(?:HTTP(?:\s+Error)?\s*[: ]\s*|status(?:\s+code)?\s*[:= ]\s*)([1-5][0-9]{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex HttpCode();

    public static DownloadFailure Classify(Exception error, DownloadStatus stage = DownloadStatus.Waiting,
        bool isLiveCapture = false) => Classify(error, stage, isLiveCapture, includeRedactedAccess: true);

    // A user-facing diagnosis must never authorize an additional request for credentials.
    internal static DownloadFailure ClassifyForRefresh(ExternalProcessException error) =>
        Classify(error, DownloadStatus.Waiting, false, includeRedactedAccess: false);

    private static DownloadFailure Classify(Exception error, DownloadStatus stage, bool isLiveCapture, bool includeRedactedAccess)
    {
        if (error is PlaylistJoinException join)
            return new(DownloadFailureCategory.Unsupported, null, false, join.Message, join.Details ?? join.Message, null);
        if (error is StorageCommitmentException)
            return new(DownloadFailureCategory.Disk, null, false, "Join.SpaceReserved", "Active storage commitments exceeded available space.", null);
        if (error is QueueMetadataUnavailableException) return new(DownloadFailureCategory.Disk, null, false,
            QueueMetadataUnavailableException.MessageKey, "Saved queue metadata could not be verified.", null);
        if (error is InvalidDataException && error.Message == "Discovery.Identity")
            return new(DownloadFailureCategory.Unsupported, null, false, "Discovery.Identity", "The source identity changed.", null);
        if (error is MediaAvailabilityException { Kind: MediaAvailabilityKind.MetadataOnly or MediaAvailabilityKind.Incomplete } analysis)
            return new(DownloadFailureCategory.Format, null, false,
                analysis.Kind == MediaAvailabilityKind.MetadataOnly ? "Analysis.MetadataOnly" : "Analysis.Incomplete",
                analysis.Kind.ToString(), null);
        if (error is CookieRefreshException refresh) return new(DownloadFailureCategory.Authentication, null, false,
            "Error.AuthRefresh." + refresh.Status, "Cookie refresh: " + refresh.Status, null);
        if (error is YtDlpJobOptionException options) return new(DownloadFailureCategory.Unsupported, null, false,
            options.MessageKey, options.Reason.ToString(), null);
        if (error is InvalidDataException or ArgumentException && error.Message.StartsWith("MediaOptions.", StringComparison.Ordinal) ||
            error is InvalidDataException or IOException or ArgumentException &&
            (error.Message.StartsWith("SponsorCut.", StringComparison.Ordinal) || error.Message.StartsWith("SponsorServer.", StringComparison.Ordinal) || error.Message.StartsWith("OutputOptions.", StringComparison.Ordinal) || error.Message.StartsWith("PostOptions.", StringComparison.Ordinal) ||
             error.Message.StartsWith("Playlist.Metadata", StringComparison.Ordinal) ||
             error.Message.StartsWith("Selection.", StringComparison.Ordinal) || error.Message.StartsWith("Archive.", StringComparison.Ordinal)))
            return new(DownloadFailureCategory.Unsupported, null, false, error.Message, error.Message, null);
        if (error is InvalidDataException or ArgumentException &&
            (error.Message.StartsWith("Transfer.", StringComparison.Ordinal) || error.Message.StartsWith("Network.", StringComparison.Ordinal)))
            return new(DownloadFailureCategory.Unsupported, null, false, error.Message, error.Message, null);
        var process = error as ExternalProcessException;
        var exitCode = process?.Result?.ExitCode;
        var raw = process?.Result?.StandardErrorText ?? error.Message;
        var status = error is HttpRequestException http ? (int?)http.StatusCode : null;
        if (status is null && HttpCode().Match(raw) is { Success: true } match &&
            int.TryParse(match.Groups[1].Value, out var parsed))
            status = parsed;

        DownloadFailureCategory category;
        if (error is OperationCanceledException) category = DownloadFailureCategory.Cancelled;
        else if (StorageFailureClassifier.Classify(error) != StorageFailureKind.None || error is StoragePausedException) category = DownloadFailureCategory.Disk;
        else if (error is CookieSecurityException) category = DownloadFailureCategory.CookieUnavailable;
        else if (error is DownloadOptionException) category = DownloadFailureCategory.Unsupported;
        else if (error is MediaAvailabilityException media) category = media.Kind switch
        {
            MediaAvailabilityKind.ActiveLive => DownloadFailureCategory.ActiveLive,
            MediaAvailabilityKind.Upcoming => DownloadFailureCategory.Upcoming,
            MediaAvailabilityKind.Processing => DownloadFailureCategory.ArchiveProcessing,
            MediaAvailabilityKind.Private => DownloadFailureCategory.Private,
            _ => DownloadFailureCategory.Unavailable
        };
        else if (error is CookieFileException cookieFile) category = cookieFile.Reason switch
        {
            CookieFileError.Missing => DownloadFailureCategory.CookieFileMissing,
            CookieFileError.Unreadable => DownloadFailureCategory.CookieFileUnreadable,
            CookieFileError.UnsupportedFormat => DownloadFailureCategory.CookieFileUnsupported,
            _ => DownloadFailureCategory.CookieFileRejected
        };
        else if (includeRedactedAccess && process?.RedactedAccessFailure is { } diagnosis) category = diagnosis;
        else if (ClassifyAccessFailure(raw) is { } access) category = access;
        else if (Contains(raw, "unsupported url")) category = DownloadFailureCategory.Unsupported;
        else if (Contains(raw, "this live event will begin")) category = DownloadFailureCategory.Upcoming;
        else if (Contains(raw, "no downloadable", "no stream-copy-compatible", "no audio stream", "requested format is not available", "no video formats")) category = DownloadFailureCategory.Format;
        else if (Contains(raw, "video unavailable", "video is unavailable", "playlist does not exist", "playlist is unavailable", "not available", "has been removed", "deleted video")) category = DownloadFailureCategory.Unavailable;
        else if (status == 403) category = DownloadFailureCategory.HttpForbidden;
        else if (status == 404) category = DownloadFailureCategory.HttpNotFound;
        else if (status == 429) category = DownloadFailureCategory.RateLimited;
        else if (status is >= 500 and <= 599) category = DownloadFailureCategory.ServerError;
        else if (error is TimeoutException || Contains(raw, "timed out", "timeout")) category = DownloadFailureCategory.Timeout;
        else if (Contains(raw, "connection reset", "connection aborted", "network is unreachable", "temporary failure", "network error", "network failure", "more expected. giving up after")) category = DownloadFailureCategory.Network;
        else if (Contains(raw, "no space left", "disk full", "access to the path", "permission denied") || error is IOException) category = DownloadFailureCategory.Disk;
        else if (stage == DownloadStatus.Merging) category = DownloadFailureCategory.Ffmpeg;
        else if (isLiveCapture && process is not null && exitCode is { } liveExit && liveExit != 0)
            category = DownloadFailureCategory.LiveDisconnected;
        else category = DownloadFailureCategory.Unknown;

        var retryable = category is DownloadFailureCategory.HttpForbidden or DownloadFailureCategory.RateLimited or
            DownloadFailureCategory.ServerError or DownloadFailureCategory.Timeout or DownloadFailureCategory.Network or
            DownloadFailureCategory.LiveDisconnected;
        var key = error is DownloadOptionException option
            ? DownloadOptionCompatibilityValidator.MessageKey(option.Issue)
            : $"Error.Download.{category}";
        var summary = status switch
        {
            403 => "HTTP 403 Forbidden",
            404 => "HTTP 404 Not Found",
            429 => "HTTP 429 Too Many Requests",
            >= 500 and <= 599 => $"HTTP {status} Server Error",
            { } code => $"HTTP {code}",
            _ => category.ToString()
        };
        if (exitCode is { } exit) summary += $"; yt-dlp/FFmpeg exit code {exit}";
        summary += $"; stage {stage}";
        return new DownloadFailure(category, status, retryable, key, summary, exitCode);
    }

    internal static DownloadFailureCategory? ClassifyAccessFailure(string text)
    {
        if (Contains(text, "does not look like a netscape", "invalid cookie file", "cookies file must be in netscape",
                "cookies file is not valid", "could not load cookies", "failed to load cookies"))
            return DownloadFailureCategory.CookieFileRejected;
        if (Contains(text, "cookie database is locked", "database is locked", "could not copy chrome cookie database"))
            return DownloadFailureCategory.CookieDatabaseLocked;
        if (Contains(text, "could not find browser", "browser profile not found", "profile does not exist", "could not find firefox cookies database"))
            return DownloadFailureCategory.CookieProfileUnavailable;
        if (Contains(text, "could not decrypt cookies", "failed to decrypt cookies", "failed to decrypt with dpapi", "could not read cookies", "no cookies found"))
            return DownloadFailureCategory.CookieUnavailable;
        if (Contains(text, "private video", "private playlist", "playlist is private", "this video is private", "members-only"))
            return DownloadFailureCategory.Private;
        if (Contains(text, "sign in", "login required", "only works when logged-in", "log in to", "age-restricted", "confirm your age", "authentication required"))
            return DownloadFailureCategory.Authentication;
        return null;
    }

    private static bool Contains(string text, params string[] fragments) =>
        fragments.Any(fragment => text.Contains(fragment, StringComparison.OrdinalIgnoreCase));
}
