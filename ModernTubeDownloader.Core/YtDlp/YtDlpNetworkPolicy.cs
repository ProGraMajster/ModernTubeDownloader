using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ModernTubeDownloader.Core.YtDlp;

public enum YtDlpProxyMode { Inherit, Direct, Explicit }
public enum YtDlpIpFamily { System, IPv4, IPv6 }
public enum YtDlpExtractorProfile { Automatic, Generic, YouTube }

public sealed record YtDlpNetworkIntent(YtDlpProxyMode Proxy = YtDlpProxyMode.Inherit, string? ProxyEndpoint = null,
    YtDlpIpFamily IpFamily = YtDlpIpFamily.System, string? SourceAddress = null, int? SocketTimeout = null,
    string? AcceptLanguage = null, decimal? SleepRequests = null, decimal? SleepDownload = null, decimal? MaxSleepDownload = null,
    decimal? SleepSubtitles = null, int? ExtractorRetries = null, bool WithoutCredentials = false,
    YtDlpExtractorProfile Extractor = YtDlpExtractorProfile.Automatic)
{
    // Omit defaults to preserve the serialized bindings of earlier approved jobs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DisableAutomaticXff { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VerificationProxy { get; init; }
    // Keep an explicitly reviewed M-only job inside the same schema-15 boundary.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReviewMainOnly { get; init; }
    [JsonIgnore]
    public bool RequiresRouteReview => ReviewMainOnly || DisableAutomaticXff || VerificationProxy is not null;
}

public static partial class YtDlpNetworkPolicy
{
    public const string Id = "mtd.network.v1";

    private static readonly HashSet<string> options = new(StringComparer.Ordinal)
    {
        "--proxy", "--socket-timeout", "--source-address", "--force-ipv4", "--force-ipv6", "--add-headers",
        "--geo-verification-proxy", "--xff", "--geo-bypass", "--no-geo-bypass", "--geo-bypass-country", "--geo-bypass-ip-block",
        "--sleep-requests", "--sleep-interval", "--max-sleep-interval", "--sleep-subtitles",
        "--extractor-retries", "--use-extractors", "--extractor-args", "--impersonate", "--allow-dynamic-mpd", "--ignore-dynamic-mpd",
        "--hls-split-discontinuity", "--no-hls-split-discontinuity", "--downloader", "--no-check-certificates",
        "--prefer-insecure", "--legacy-server-connect", "--no-plugin-dirs"
    };

    public static bool OwnsOption(string name) => options.Contains(name);
    public static bool UsesCredentials(YtDlpNetworkIntent? intent) => intent?.WithoutCredentials != true;

    public static YtDlpNetworkIntent? Freeze(YtDlpNetworkIntent? intent)
    {
        if (intent is null || intent == new YtDlpNetworkIntent()) return null;
        if (!Enum.IsDefined(intent.Proxy) || !Enum.IsDefined(intent.IpFamily) || !Enum.IsDefined(intent.Extractor) ||
            intent.SocketTimeout is < 1 or > 120 || intent.ExtractorRetries is < 0 or > 20 ||
            !ValidDelay(intent.SleepRequests) || !ValidDelay(intent.SleepDownload) ||
            !ValidDelay(intent.MaxSleepDownload) || !ValidDelay(intent.SleepSubtitles) ||
            intent.MaxSleepDownload.HasValue && (!intent.SleepDownload.HasValue || intent.MaxSleepDownload < intent.SleepDownload) ||
            intent.AcceptLanguage is { } language && (language.Length > 128 || !Languages().IsMatch(language)))
            throw new ArgumentException("Network.Invalid");
        if (intent.Proxy == YtDlpProxyMode.Explicit)
        {
            if (!intent.WithoutCredentials || intent.ProxyEndpoint is not { Length: > 0 and <= 256 } endpoint ||
                endpoint.Any(char.IsWhiteSpace) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var address) ||
                address.Scheme is not ("http" or "https" or "socks5" or "socks5h") || address.Host.Length == 0 ||
                address.UserInfo.Length != 0 || address.AbsolutePath is not ("" or "/") ||
                address.Query.Length != 0 || address.Fragment.Length != 0 || address.Port == 0 || endpoint.Contains('@') ||
                address.Port < 0)
                throw new ArgumentException("Network.InvalidProxy");
        }
        else if (intent.ProxyEndpoint is not null) throw new ArgumentException("Network.InvalidProxy");

        if (intent.RequiresRouteReview)
        {
            if (intent.ReviewMainOnly && (intent.DisableAutomaticXff || intent.VerificationProxy != null) ||
                intent.Proxy != YtDlpProxyMode.Explicit || !intent.WithoutCredentials ||
                !IsHttpRoute(intent.ProxyEndpoint) || intent.SourceAddress is not null || intent.IpFamily != YtDlpIpFamily.System ||
                intent.Extractor != YtDlpExtractorProfile.Automatic || intent.ExtractorRetries is not (null or 0) ||
                intent.AcceptLanguage is not null || intent.SleepRequests is not null || intent.SleepDownload is not null ||
                intent.SleepSubtitles is not null)
                throw new ArgumentException("Network.RouteScope");
            if (intent.VerificationProxy is { } second && (!IsHttpRoute(second) || second == intent.ProxyEndpoint))
                throw new ArgumentException("Network.RouteInvalid");
        }

        if (intent.SourceAddress is { } source)
        {
            if (!IPAddress.TryParse(source, out var ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                ip.AddressFamily != (intent.IpFamily == YtDlpIpFamily.IPv4 ? AddressFamily.InterNetwork :
                    intent.IpFamily == YtDlpIpFamily.IPv6 ? AddressFamily.InterNetworkV6 : ip.AddressFamily))
                throw new ArgumentException("Network.InvalidAddress");
            intent = intent with { SourceAddress = ip.ToString() };
        }
        return intent;
    }

    // Compare the entire original spelling. URI canonicalization alone accepts escaped authority
    // delimiters, shortened numeric hosts, stripped whitespace and normalized dot segments.
    public static bool IsHttpRoute(string? value) =>
        value is { Length: > 0 and <= 256 } && Uri.TryCreate(value, UriKind.Absolute, out var address) &&
        address is { Scheme: "http", Port: > 0, HostNameType: UriHostNameType.IPv4 } &&
        IPAddress.TryParse(address.Host, out var ip) && ip.GetAddressBytes()[0] is > 0 and < 224 &&
        value == $"http://{ip}:{address.Port.ToString(CultureInfo.InvariantCulture)}";

    public static IReadOnlyList<string> Arguments(YtDlpNetworkIntent intent, YtDlpOperation context)
    {
        if (Freeze(intent) is not { } normalized) return [];
        intent = normalized;
        var arguments = new List<string>();
        if (intent.Proxy != YtDlpProxyMode.Inherit) Add("--proxy", intent.ProxyEndpoint ?? string.Empty);
        if (intent.RequiresRouteReview)
        {
            if (context is not (YtDlpOperation.Vod or YtDlpOperation.Metadata)) throw new ArgumentException("Network.RouteScope");
            Add("--geo-verification-proxy", intent.VerificationProxy);
            if (intent.DisableAutomaticXff) Add("--xff", "never");
            if (intent.ExtractorRetries is null) Add("--extractor-retries", 0);
        }
        if (intent.SourceAddress is { } ip) Add("--source-address", ip);
        else if (intent.IpFamily != YtDlpIpFamily.System) arguments.Add(intent.IpFamily == YtDlpIpFamily.IPv4 ? "--force-ipv4" : "--force-ipv6");
        if (intent.AcceptLanguage is { } language) Add("--add-headers", "Accept-Language:" + language);
        Add("--socket-timeout", intent.SocketTimeout);
        Add("--extractor-retries", intent.ExtractorRetries);
        Add("--sleep-requests", intent.SleepRequests);
        if (context == YtDlpOperation.Vod)
        {
            Add("--sleep-interval", intent.SleepDownload);
            Add("--max-sleep-interval", intent.MaxSleepDownload);
        }
        if (context == YtDlpOperation.Subtitles) Add("--sleep-subtitles", intent.SleepSubtitles);
        if (intent.Extractor != YtDlpExtractorProfile.Automatic)
            Add("--use-extractors", intent.Extractor == YtDlpExtractorProfile.Generic ? "generic" : "youtube");
        if (intent.WithoutCredentials) arguments.AddRange(["--no-cookies", "--no-cookies-from-browser"]);
        return arguments;

        void Add(string name, object? value)
        {
            if (value is not null) arguments.AddRange([name, Convert.ToString(value, CultureInfo.InvariantCulture)!]);
        }
    }

    private static bool ValidDelay(decimal? value) => value is null || value is >= 0 and <= 60 && decimal.Round(value.Value, 3) == value;

    [GeneratedRegex(@"\A[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*(?:, ?[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*){0,7}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Languages();
}
