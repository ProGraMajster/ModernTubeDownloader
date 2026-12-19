using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

internal sealed record SponsorInterval(double Start, double End, string Category);

// Never share the extractor's handler, proxy, headers or authentication session.
internal sealed class SponsorApi
{
    internal const int MaximumBytes = 256 * 1024;
    private static readonly IPNetwork[] excluded = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.31.196.0/24", "192.52.193.0/24", "192.88.99.0/24",
        "192.168.0.0/16", "192.175.48.0/24", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24",
        "224.0.0.0/3", "2001::/23", "2001:db8::/32", "2002::/16", "2620:4f:8000::/48", "3fff::/20"
    }.Select(IPNetwork.Parse).ToArray();
    private static readonly IPNetwork globalV6 = IPNetwork.Parse("2000::/3");

    internal static bool Public(IPAddress address) =>
        (address.AddressFamily == AddressFamily.InterNetwork || address.ScopeId == 0 && globalV6.Contains(address)) &&
        !excluded.Any(net => net.Contains(address));

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host + ".", token).ConfigureAwait(false);
        if (endpoint.Port != 443 || addresses.Length == 0 || !addresses.All(Public)) throw new IOException();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    private readonly Func<HttpMessageHandler> create;
    internal SponsorApi() : this(() => Handler()) { }
    internal SponsorApi(Func<HttpMessageHandler> create) => this.create = create;
    internal static SocketsHttpHandler Handler() => new()
    {
        UseProxy = false, UseCookies = false, AllowAutoRedirect = false, ActivityHeadersPropagator = null,
        MaxResponseHeadersLength = 16, MaxResponseDrainSize = 0, ConnectCallback = ConnectAsync,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
    };

    internal async Task<SponsorInterval[]> ReadAsync(SponsorServer server, SponsorGrant grant, string id, double duration,
        YtDlpNetworkIntent? network, CancellationToken token)
    {
        if (SponsorServer.Validate(server.Origin) != server.Origin || grant.Revision != server.Revision ||
            SponsorGrant.Hash(server.Origin) != grant.OriginHash) throw new InvalidDataException("SponsorServer.Changed");
        SponsorServer.CheckRoute(server.Origin, network);
        var categories = grant.Categories.Split(',');
        var url = server.Origin + "/api/skipSegments/" + SponsorGrant.Hash(id)[..4].ToLowerInvariant() +
            "?service=YouTube&categories=" + Uri.EscapeDataString(JsonSerializer.Serialize(categories)) +
            "&actionTypes=%5B%22skip%22%5D";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var client = new HttpClient(create());
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.NotFound)) throw new HttpRequestException();
            if (response.Content.Headers.ContentEncoding.Count > 0 || response.Content.Headers.ContentLength > MaximumBytes)
                throw Invalid();
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var buffer = new byte[MaximumBytes + 1];
            var size = 0;
            while (size <= MaximumBytes)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(size), limit.Token).ConfigureAwait(false);
                if (count == 0) break;
                size += count;
            }
            if (size > MaximumBytes) throw Invalid();
            limit.Token.ThrowIfCancellationRequested();
            try { return Parse(buffer.AsMemory(0, size), id, categories, duration, response.StatusCode == HttpStatusCode.NotFound); }
            catch (InvalidDataException) when (grant.Processor == SponsorProcessor.Isolated && response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new InvalidDataException("SponsorCut.Bad404");
            }
        }
        catch (InvalidDataException e) when (e.Message != "SponsorCut.Bad404") { throw Invalid(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException(grant.Processor == SponsorProcessor.Isolated && limit.IsCancellationRequested
                ? "SponsorCut.Timeout" : "SponsorServer.Unavailable");
        }
    }

    private static InvalidDataException Invalid() => new("SponsorServer.Invalid");
    internal static SponsorInterval[] Parse(ReadOnlyMemory<byte> data, string id, string[] categories, double duration, bool requireEmpty = false)
    {
        if (data.Length > MaximumBytes || !double.IsFinite(duration) || duration <= 0) throw Invalid();
        try
        {
            using var json = JsonDocument.Parse(data, new() { AllowDuplicateProperties = false, MaxDepth = 10 });
            var root = json.RootElement;
            if (root.GetArrayLength() == 0) return [];
            if (requireEmpty || root.GetArrayLength() > 64) throw Invalid();
            var prefix = SponsorGrant.Hash(id)[..4];
            var consistentBucket = true;
            var videos = new HashSet<string>(StringComparer.Ordinal);
            var matches = new HashSet<SponsorInterval>();
            var found = false;
            var count = 0;
            foreach (var record in root.EnumerateArray())
            {
                var video = record.GetProperty("videoID").GetString();
                var segments = record.GetProperty("segments");
                if (video is not { Length: 11 } || video.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) ||
                    !videos.Add(video) || (count += segments.GetArrayLength()) > 128) throw Invalid();
                var selected = video == id;
                if (selected && segments.GetArrayLength() > 8) throw Invalid();
                found |= selected;
                // Older mirrors may include unrelated rows alongside a valid exact hit.
                // Only a coherent prefix bucket can establish absence without that hit.
                consistentBucket &= SponsorGrant.Hash(video).StartsWith(prefix, StringComparison.Ordinal);
                foreach (var row in segments.EnumerateArray())
                {
                    var category = row.GetProperty("category").GetString();
                    var pair = row.GetProperty("segment");
                    var reference = row.GetProperty("videoDuration").GetDouble();
                    var action = row.GetProperty("actionType").GetString();
                    if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(action) ||
                        !double.IsFinite(reference) || reference <= 0 || pair.GetArrayLength() != 2) throw Invalid();
                    var start = pair[0].GetDouble();
                    var end = pair[1].GetDouble();
                    if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start) throw Invalid();
                    if (!selected) continue;
                    if (action != "skip" || !categories.Contains(category) || Math.Abs(reference - duration) > .5 ||
                        end > duration || end - start < .1) throw Invalid();
                    matches.Add(new(start, end, category));
                }
            }
            if (!found) return consistentBucket ? [] : throw Invalid();
            var ordered = matches.OrderBy(x => x.Start).ToArray();
            if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.End > pair.Second.Start) ||
                duration - ordered.Sum(row => row.End - row.Start) < .1) throw Invalid();
            return ordered;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw Invalid(); }
    }
}
