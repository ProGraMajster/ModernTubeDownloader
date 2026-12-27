using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class VerifiedHttpTransfer
{
    internal sealed record Slice(long Start, long Length);
    internal sealed record SpanPlan(Uri Resource, List<Slice> Parts, int Workers);

    // FragmentFD does not export response validators. Admit only the simple case that
    // reduces to slices of ONE ordinary TS file under the existing anonymous HTTP policy.
    internal static bool CanInspectPlaylist(Uri address, FormatSelection selection, YtDlpMediaIntent? media)
    {
        return IsPlaylist(address) && Direct(address) &&
            selection is { VideoFormatId.Length: > 0, VideoExtension: "mp4", AudioOnly: false, RequiresMerge: false } &&
            PlaylistOptions(media);
    }

    private static bool PlaylistOptions(YtDlpMediaIntent? media)
    {
        if (media is not null && media with { Workflow = null } != YtDlpMediaIntent.Default ||
            media?.Workflow is { } workflow && workflow with { Archive = null, Transfer = null } != new YtDlpWorkflowIntent())
            return false;
        return media?.Workflow?.Transfer is not { } transfer ||
            transfer with { ConcurrentFragments = null, Continue = null, SkipMissingFragments = null } == new YtDlpTransferIntent();
    }

    internal static async Task<SpanPlan?> InspectPlaylistAsync(Uri source, VideoMetadata metadata, string formatId, int workers,
        CancellationToken token)
    {
        if (metadata.IsLive == true || string.IsNullOrEmpty(metadata.RawJson)) return null;
        using var doc = JsonDocument.Parse(metadata.RawJson);
        if (!doc.RootElement.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array) return null;
        foreach (var format in formats.EnumerateArray())
        {
            if (!format.TryGetProperty("format_id", out var id) || id.GetString() != formatId ||
                !format.TryGetProperty("protocol", out var protocol) || protocol.GetString() != "m3u8_native" ||
                !format.TryGetProperty("url", out var url) || !Uri.TryCreate(url.GetString(), UriKind.Absolute, out var leaf) ||
                !SameOrigin(source, leaf) || format.TryGetProperty("has_drm", out var drm) && drm.ValueKind == JsonValueKind.True)
                continue;
            if (format.TryGetProperty("hls_media_playlist_data", out var saved) && saved.ValueKind == JsonValueKind.String)
                return ParsePlaylist(leaf, saved.GetString()!, workers);

            // Never probe the media object to infer the identity of a later download.
            using var request = new HttpRequestMessage(HttpMethod.Get, leaf);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK || !IdentityEncoding(response) ||
                response.Content.Headers.ContentLength is > 1048576) return null;
            await response.Content.LoadIntoBufferAsync(1048576, timeout.Token).ConfigureAwait(false);
            return ParsePlaylist(leaf, await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false), workers);
        }
        return null;
    }

    private static bool SameOrigin(Uri source, Uri target) => AllowedAddress(target) &&
        source.GetLeftPart(UriPartial.Authority) == target.GetLeftPart(UriPartial.Authority) &&
        Direct(target);

    private static bool Direct(Uri address) =>
        HttpClient.DefaultProxy.IsBypassed(address) || HttpClient.DefaultProxy.GetProxy(address) is null;

    internal static SpanPlan? ParsePlaylist(Uri leaf, string text, int workers)
    {
        if (!text.Contains("#EXT-X-BYTERANGE:", StringComparison.Ordinal) || text.Length > 1048576) return null;
        using var reader = new StringReader(text);
        if (reader.ReadLine() != "#EXTM3U") return null;
        List<Slice> parts = [];
        Uri? resource = null;
        Slice? pending = null;
        var duration = false;
        var end = false;
        long next = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            if (end) return null;
            if (line == "#EXT-X-ENDLIST") end = true;
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal) && !duration) duration = true;
            else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
            {
                var values = line["#EXT-X-BYTERANGE:".Length..].Split('@');
                var offset = next;
                if (pending is not null || values.Length > 2 || values.Length == 1 && parts.Count == 0 ||
                    !Number(values[0], out var size) || size <= 0 ||
                    values.Length == 2 && !Number(values[1], out offset) ||
                    parts.Count > 0 && offset != next || size > long.MaxValue - offset) return null;
                pending = new(offset, size);
                next = offset + size;
            }
            else if (line.StartsWith('#'))
            {
                if (line.StartsWith("#EXT", StringComparison.Ordinal) && line != "#EXT-X-PLAYLIST-TYPE:VOD" &&
                    !line.StartsWith("#EXT-X-VERSION:", StringComparison.Ordinal) &&
                    !line.StartsWith("#EXT-X-TARGETDURATION:", StringComparison.Ordinal) &&
                    !line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal) &&
                    line != "#EXT-X-INDEPENDENT-SEGMENTS") return null;
            }
            else
            {
                if (pending is null || !duration || !Uri.TryCreate(leaf, line, out var address) ||
                    resource is null && !SameOrigin(leaf, address) || !address.AbsolutePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                    resource is not null && resource.AbsoluteUri != address.AbsoluteUri) return null;
                resource = address;
                parts.Add(pending);
                pending = null;
                duration = false;
            }
        }
        return end && pending is null && !duration && parts.Count > 1 && resource is not null
            ? new(resource, parts, Math.Clamp(workers, 1, 16)) : null;

        static bool Number(string value, out long number) =>
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    internal async Task<string> DownloadSlicesAsync(SpanPlan plan, string directory, IProgress<DownloadProgress> progress,
        Action<string> reject, Action<long> checkSpace, CancellationToken token, int retries = 0)
    {
        OrganizerPathSafety.CheckAncestors(directory, directoriesOnly: true);
        var path = Path.Combine(directory, "ranges.ts.part");
        var first = plan.Parts[0].Start;
        var last = plan.Parts[^1].Start + plan.Parts[^1].Length;
        var length = last - first;
        checkSpace(length);
        ProcessLogContext.Vod?.UseManagedHttp();
        using var output = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);
        var gate = new object();
        (string Tag, long Total)? identity = null;
        long received = 0;
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = plan.Workers };
        await Parallel.ForEachAsync(plan.Parts, options, async (part, stop) =>
        {
            // Repeat a whole failed range at its original file offset. The
            // representation lock survives retries and is shared by all workers.
            var count = await RetryAsync(() => FetchAsync(part, stop), retries, stop).ConfigureAwait(false);
            lock (gate)
            {
                received += count;
                progress.Report(new(received * 100d / length, received, length, null, null, "downloading")
                    { Measurement = VodMeasurement.Measured, ObservedBytesDelta = count });
            }
        }).ConfigureAwait(false);
        if (received != length || RandomAccess.GetLength(output) != length) throw Invalid("short-object");
        return path;

        async Task<long> FetchAsync(Slice part, CancellationToken stop)
        {
            var end = part.Start + part.Length - 1;
            using var request = new HttpRequestMessage(HttpMethod.Get, plan.Resource);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            request.Headers.Range = new RangeHeaderValue(part.Start, end);
            using var response = await SendAsync(request, stop).ConfigureAwait(false);
            if (retries > 0) CheckStatus(response);
            if (response.StatusCode != HttpStatusCode.PartialContent || !IdentityEncoding(response) ||
                response.Content.Headers.ContentRange is not { Unit: "bytes", From: { } start, To: { } to, Length: { } total } ||
                start != part.Start || to != end || total < last || response.Content.Headers.ContentLength != part.Length)
                throw Invalid("range-response");
            var tag = StrongTag(response.Headers.ETag) ?? throw Invalid("no-strong-validator");
            lock (gate)
            {
                identity ??= (tag, total);
                if (identity.Value != (tag, total)) throw Invalid("representation-changed");
            }
            var buffer = new byte[65536];
            await using var body = await response.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            long count = 0;
            while (count < part.Length)
            {
                int read;
                try
                {
                    read = await body.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, part.Length - count)), stop)
                        .AsTask().WaitAsync(TimeSpan.FromSeconds(30), stop).ConfigureAwait(false);
                }
                catch (IOException error) when (!stop.IsCancellationRequested)
                {
                    // A prematurely closed HTTP body is not a failure writing the destination.
                    if (retries > 0) throw new HttpRequestException("Short HLS byte range.", error);
                    throw Invalid("short-range");
                }
                if (read == 0 && retries > 0) throw new HttpRequestException("Short HLS byte range.");
                if (read == 0) throw Invalid("short-range");
                await RandomAccess.WriteAsync(output, buffer.AsMemory(0, read), part.Start - first + count, stop).ConfigureAwait(false);
                count += read;
            }
            return count;
        }

        async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            try { return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) when (retries > 0 && !stop.IsCancellationRequested)
            { throw new TimeoutException("HLS response headers exceeded their deadline."); }
        }

        InvalidDataException Invalid(string reason)
        {
            reject(reason);
            return new("Transfer.UnverifiedHttpResponse");
        }
    }
}
