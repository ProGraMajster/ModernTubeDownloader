using System.Text.Json;
using System.Text.Json.Nodes;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

internal static class LocalRouteOutput
{
    internal static bool Conflicts(string token)
    {
        if (!token.StartsWith('-')) return false;
        var name = token.Split('=', 2)[0];
        return name is "--load-info-json" or "--cookies" or "--cookies-from-browser" or "--username" or "--password"
            or "--config-locations" or "--user-agent" or "--referer" or "--exec" ||
            YtDlpOptionCatalog.ReviewedLegacy.FindExact(name) is { } option && YtDlpNetworkPolicy.OwnsOption(option.Name);
    }

    private static bool ContainsRoute(string text, YtDlpNetworkIntent route) =>
        text.Contains(route.ProxyEndpoint!["http://".Length..], StringComparison.OrdinalIgnoreCase) ||
        route.VerificationProxy is { } proxy && text.Contains(proxy["http://".Length..], StringComparison.OrdinalIgnoreCase);

    internal static ProcessRunRequest Protect(ProcessRunRequest request, YtDlpNetworkIntent route)
    {
        var argv = request.Arguments;
        var expected = YtDlpNetworkPolicy.Arguments(route, YtDlpOperation.Metadata);
        var index = argv.Count - 2 - expected.Count;
        if (index < 0 || argv[^2] != "--" || !argv.Skip(index).Take(expected.Count).SequenceEqual(expected) ||
            argv.Take(index).Any(value => value.Split('=', 2)[0] is "--proxy" or "--geo-verification-proxy" or
                "--xff" or "--geo-bypass" or "--no-geo-bypass" or "--geo-bypass-country" or "--geo-bypass-ip-block" or
                "--add-header" or "--add-headers" or "--cookies" or "--cookies-from-browser" or "--load-info-json"))
            throw new ArgumentException("Network.RouteJob");
        return request with
        {
            StandardErrorLine = null,
            StandardOutputLine = request.StandardOutputLine is not { } output ? null : line =>
            {
                if ((line.StartsWith(YtDlpProgressParser.Prefix, StringComparison.Ordinal) ||
                     line.StartsWith("MTD_FILE|", StringComparison.Ordinal)) && !ContainsRoute(line, route))
                    output(line);
            }
        };
    }

    // Only selected metadata fields cross the local profile boundary. Never persist transport
    // state, media links, session cookies or inherited headers for later replay.
    internal static ProcessRunResult Filter(ProcessRunResult result, YtDlpNetworkIntent route, bool structured)
    {
        if (!result.IsSuccess)
        {
            var diagnostic = result.StandardErrorText;
            var reason = diagnostic.Contains("HTTP Error 403", StringComparison.OrdinalIgnoreCase) ? "HTTP Error 403" :
                diagnostic.Contains("timed out", StringComparison.OrdinalIgnoreCase) ? "Connection timed out" :
                "Network request failed";
            return result with { StandardError = [reason], StandardOutput = [] };
        }
        if (!structured) return result with { StandardOutput = [], StandardError = [] };
        try
        {
            if (result.OutputTruncated || JsonNode.Parse(result.StandardOutputText) is not JsonObject info)
                throw new JsonException();
            if (info.ContainsKey("entries") || info["_type"]?.GetValue<string>() is not (null or "video") ||
                info["extractor_key"]?.GetValue<string>().StartsWith("youtube", StringComparison.OrdinalIgnoreCase) == true ||
                info["webpage_url"]?.GetValue<string>() is { } page &&
                (!LocalRouteApproval.SupportsSource(page) || YtDlpMetadataService.IsPlaylistUrl(page)))
                throw new JsonException();
            foreach (var key in info.Select(p => p.Key).ToArray())
                if (key is not ("id" or "title" or "extractor" or "extractor_key" or "uploader" or "channel" or
                    "duration" or "formats" or "is_live" or "live_status" or "_type" or "availability" or "has_drm") ||
                    key != "formats" && info[key] is JsonObject or JsonArray) info.Remove(key);
            if (info["formats"] is not JsonArray formats) throw new JsonException();
            foreach (var entry in formats)
            {
                if (entry is not JsonObject format) throw new JsonException();
                foreach (var key in format.Select(p => p.Key).ToArray())
                    if (key is not ("format_id" or "ext" or "protocol" or "vcodec" or "acodec" or "height" or "width" or
                        "fps" or "tbr" or "vbr" or "abr" or "filesize" or "filesize_approx" or "has_drm") ||
                        format[key] is JsonObject or JsonArray) format.Remove(key);
            }
            var json = info.ToJsonString();
            if (ContainsRoute(json, route)) throw new JsonException();
            return result with { StandardOutput = [json], StandardError = [] };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("Network.RouteJob"); }
    }
}
