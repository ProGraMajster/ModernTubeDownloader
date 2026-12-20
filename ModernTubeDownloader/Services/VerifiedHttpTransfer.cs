using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class VerifiedHttpTransfer(QueueStorageSafety? storage)
{
    private const int CheckpointInterval = 16 * 1024 * 1024;
    private static readonly HttpClient client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".webm", ".mov", ".mp3", ".m4a", ".ogg", ".flac", ".opus" };

    internal static Uri? SelectSource(string source, YtDlpMediaIntent intent, MediaTimeRange range, SubtitleOptions subtitles,
        SponsorBlockOptions sponsor, string legacy)
    {
        if (range.Mode != MediaRangeMode.Full || subtitles.Enabled || sponsor.Mode != SponsorBlockMode.Off || legacy.Length != 0 ||
            intent != new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Workflow: intent.Workflow) ||
            intent.Workflow is not { Archive: null, Selection: null, ScopedMedia: null, Streams: null,
                Transfer: { Continue: true } transfer, Network: { } network } ||
            transfer with { Continue = null, Part = null } != new YtDlpTransferIntent() || transfer.Part == false ||
            network != new YtDlpNetworkIntent(Proxy: YtDlpProxyMode.Direct, WithoutCredentials: true) ||
            !Uri.TryCreate(source, UriKind.Absolute, out var address) || !AllowedAddress(address) ||
            !extensions.Contains(Path.GetExtension(address.AbsolutePath)))
            return null;
        return address;
    }

    internal async Task<string> DownloadAsync(Uri source, string workspace, string destination, IProgress<DownloadProgress>? progress,
        CancellationToken token)
    {
        OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true);
        Directory.CreateDirectory(workspace);
        OrganizerPathSafety.CheckAncestors(destination, directoriesOnly: true);
        var fingerprint = Digest(Encoding.UTF8.GetBytes(source.AbsoluteUri));
        var receiptPath = Path.Combine(workspace, "verified-http.json");
        var receipt = await ReadReceiptAsync(receiptPath, workspace, fingerprint, token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes = new byte[128 * 1024];
        ProcessLogContext.Vod?.UseManagedHttp();
        FileStream? stream = null;
        HttpResponseMessage? response = null;
        try
        {
            if (receipt is { } saved)
            {
                var previous = Piece(workspace, saved.Piece);
                if (OrganizerPathSafety.CheckAncestors(previous) is not null)
                {
                    stream = Open(previous, FileMode.Open);
                    if (stream.Length == saved.Bytes)
                    {
                        int count;
                        while ((count = await stream.ReadAsync(bytes, token).ConfigureAwait(false)) != 0) hash.AppendData(bytes, 0, count);
                        if (DigestString(hash.GetCurrentHash()) != saved.PrefixSha256) receipt = null;
                    }
                    else receipt = null;
                }
                else receipt = null;
            }

            var (initial, unredirected) = await RequestAsync(source, receipt, token).ConfigureAwait(false);
            response = initial;
            var appending = receipt is not null && unredirected && MatchesRange(response, receipt);
            if (!appending)
            {
                if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
                stream = null;
                hash.GetHashAndReset();
                if (receipt is not null && response.StatusCode is HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    response.Dispose();
                    (response, unredirected) = await RequestAsync(source, null, token).ConfigureAwait(false);
                }
            }

            response.EnsureSuccessStatusCode();
            if (!appending && (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentRange is not null ||
                    !LooksLikeMedia(response.Content.Headers.ContentType?.MediaType)) ||
                !IdentityEncoding(response) ||
                response.Content.Headers.ContentLength is not > 0)
                throw new InvalidDataException("Transfer.UnverifiedHttpResponse");

            var countWritten = appending ? receipt!.Bytes : 0L;
            var total = appending ? receipt!.Total : response.Content.Headers.ContentLength!.Value;
            var piece = appending ? receipt!.Piece : Guid.NewGuid();
            var file = Piece(workspace, piece);
            var etag = unredirected ? StrongTag(response.Headers.ETag) : null;
            var checkpoint = countWritten;
            storage?.Preflight(workspace, total - countWritten);
            stream ??= Open(file, FileMode.CreateNew);
            var started = System.Diagnostics.Stopwatch.StartNew();
            var nextReport = TimeSpan.Zero;
            long unreportedBytes = 0;
            void ReportProgress()
            {
                progress?.Report(new(countWritten * 100d / total, countWritten, total, null, null, "downloading")
                    { Measurement = VodMeasurement.Measured, ObservedBytesDelta = unreportedBytes });
                unreportedBytes = 0;
            }
            try
            {
                await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                while (countWritten < total)
                {
                    int count;
                    try
                    {
                        count = await body.ReadAsync(bytes.AsMemory(0, (int)Math.Min(bytes.Length, total - countWritten)), token)
                            .AsTask().WaitAsync(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                    }
                    catch (IOException error) { throw new HttpRequestException("Direct media network error during response read.", error); }
                    if (count == 0) throw new HttpRequestException("Direct media network error before the declared byte count.");
                    await stream.WriteAsync(bytes.AsMemory(0, count), token).ConfigureAwait(false);
                    hash.AppendData(bytes, 0, count);
                    countWritten += count;
                    unreportedBytes += count;
                    if (started.Elapsed >= nextReport)
                    {
                        ReportProgress();
                        nextReport = started.Elapsed + TimeSpan.FromMilliseconds(250);
                    }
                    if (etag is not null && countWritten - checkpoint >= CheckpointInterval)
                    {
                        await CheckpointAsync(token).ConfigureAwait(false);
                        checkpoint = countWritten;
                        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.HttpPrefixSaved);
                    }
                    else if (checkpoint > 0 && countWritten > checkpoint)
                        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.HttpBeyondPrefix);
                }
                if (unreportedBytes > 0) ReportProgress();
                stream.Flush(flushToDisk: true);
            }

            catch
            {
                if (unreportedBytes > 0) ReportProgress();
                // A failed append can extend the physical file beyond the bytes hashed so far.
                // Leave that evidence in place and keep the last matching durable checkpoint.
                if (etag is not null && stream.Length == countWritten && countWritten > 0 && countWritten < total)
                {
                    try { await CheckpointAsync(CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
                throw;
            }

            await stream.DisposeAsync().ConfigureAwait(false);
            stream = null;
            var final = Path.Combine(destination, "source" + Path.GetExtension(source.AbsolutePath).ToLowerInvariant());
            OrganizerPathSafety.CheckAncestors(final);
            File.Move(file, final, overwrite: false);
            return final;

            Task CheckpointAsync(CancellationToken checkpointToken)
            {
                stream!.Flush(flushToDisk: true);
                return AtomicJsonFile.WriteRawJsonAsync(receiptPath, JsonSerializer.Serialize(
                    new Receipt(1, fingerprint, piece, countWritten, total, etag!, DigestString(hash.GetCurrentHash())),
                    JsonDefaults.Options), checkpointToken);
            }
        }
        finally
        {
            response?.Dispose();
            if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<(HttpResponseMessage Response, bool Unredirected)> RequestAsync(Uri original, Receipt? receipt, CancellationToken token)
    {
        var uri = original;
        for (var hop = 0; hop <= 3; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if (hop == 0 && receipt is not null)
            {
                request.Headers.Range = new RangeHeaderValue(receipt.Bytes, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(EntityTagHeaderValue.Parse(receipt.ETag));
            }
            HttpResponseMessage response;
            try { response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new TimeoutException("Direct media response headers exceeded their deadline."); }
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or
                HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)) return (response, hop == 0);
            var location = response.Headers.Location;
            response.Dispose();
            if (location is null || !Uri.TryCreate(uri, location, out var next) || !AllowedAddress(next) ||
                !string.Equals(next.GetLeftPart(UriPartial.Authority), original.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                break;
            uri = next;
        }
        throw new InvalidDataException("Transfer.UnverifiedHttpRedirect");
    }

    private static bool MatchesRange(HttpResponseMessage response, Receipt receipt) =>
        response.StatusCode == HttpStatusCode.PartialContent &&
        IdentityEncoding(response) &&
        StrongTag(response.Headers.ETag) == receipt.ETag &&
        response.Content.Headers.ContentRange is { Unit: "bytes", From: { } from, To: { } to, Length: { } total } &&
        from == receipt.Bytes && to == receipt.Total - 1 && total == receipt.Total &&
        response.Content.Headers.ContentLength == receipt.Total - receipt.Bytes;

    private static async Task<Receipt?> ReadReceiptAsync(string path, string workspace, string source, CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(path) is null || new FileInfo(path).Length > 4096) return null;
        try
        {
            var receipt = await AtomicJsonFile.ReadAsync<Receipt>(path, token).ConfigureAwait(false);
            return receipt is { Schema: 1, Bytes: > 0, PrefixSha256.Length: 64 } && receipt.Piece != Guid.Empty &&
                receipt.SourceSha256 == source && receipt.Bytes < receipt.Total &&
                EntityTagHeaderValue.TryParse(receipt.ETag, out var tag) && StrongTag(tag) is not null &&
                OrganizerPathSafety.IsWithin(Piece(workspace, receipt.Piece), workspace) ? receipt : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool AllowedAddress(Uri uri) => uri.Scheme is "http" or "https" &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;
    private static string? StrongTag(EntityTagHeaderValue? value) => value is { IsWeak: false, Tag: not "*" } ? value.Tag : null;
    private static bool IdentityEncoding(HttpResponseMessage response) =>
        response.Content.Headers.ContentEncoding.All(encoding => encoding.Equals("identity", StringComparison.OrdinalIgnoreCase));
    private static bool LooksLikeMedia(string? type) => type == "application/octet-stream" ||
        type?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true ||
        type?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
    private static FileStream Open(string path, FileMode mode) => new(path, mode, FileAccess.ReadWrite, FileShare.Read, 8192, true);
    private static string Piece(string workspace, Guid id) => Path.Combine(workspace, $"{id:N}.part");
    private static string Digest(byte[] value) => DigestString(SHA256.HashData(value));
    private static string DigestString(byte[] value) => Convert.ToHexStringLower(value);

    private sealed record Receipt(int Schema, string SourceSha256, Guid Piece, long Bytes, long Total, string ETag, string PrefixSha256);
}
