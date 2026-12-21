# Local VOD network profiles

The Advanced Options and preset editors share one bounded network intent introduced in snapshot schema 6. The Windows worker applies the ordinary profile to metadata refreshed for the job, native download and subtitle requests. Ordinary discovery and the initial playlist preview use the host configuration. A separate local single-video review can precede discovery in Windows 3U.1. LIVE owns its network behavior separately. Web Remote omits local network presets from its picker and rejects local profile IDs at admission. Schema 15 adds two choices limited to a single approved local job.

| Setting | Scope |
|---|---|
| Proxy | Runtime default, explicitly direct, or a credential-free HTTP, HTTPS, SOCKS5 or SOCKS5h endpoint. Custom endpoints require explicit cookie opt-out. |
| Source routing | IPv4 or IPv6, or a matching explicit source address assigned to an active interface. yt-dlp uses the same parser destination for these options, so the exact source address takes precedence. |
| Safe headers | Bounded `Accept-Language` list. Portable values carry no authorization or cookie header. |
| Socket timeout | 1–120 seconds for native socket operations. Profiled metadata has a separate 90-second overall deadline. Download/subtitle execution remains cancellable by the owning job. |
| Pacing | 0–60 seconds for extraction requests, media start, and subtitle starts. The maximum download delay requires a minimum. |
| Extractor attempts | 0–20 retries. A job that explicitly sets this budget uses one automatic queue attempt. |

The typed profile keeps existing TLS verification. The local HTTP fixtures cover the proxy and direct paths listed in [qualification](STAGE-3C-QUALIFICATION.md).

Stage 3D supplements that evidence with real SOCKS5 address, SOCKS5h hostname and direct IPv6 loopback paths on both stable Windows x64 runtimes. HTTPS proxy with a dedicated test trust root and late interface removal remain open. [Stage 3D qualification](STAGE-3D-QUALIFICATION.md)

## Windows 3U.1 · Choose before analysis

1. In Downloads, enter a single video URL and select **Network for this address**. Opening or editing the form does not analyze it. If ordinary analysis already started, the form warns that the new analysis cannot undo that traffic.
2. Set the main HTTP proxy (M) as `http://IPv4:port`, without credentials. Keep import disabled. Optionally add a distinct verification proxy (G), select Never for automatic XFF, or do both. Approve this analysis and select Analyze. The result names the destinations and XFF setting. The remote thumbnail is omitted.
3. Open Advanced, review the same settings, confirm this job, apply and add. For the opaque combined HLS fixture choose native format `b`. A changed route needs fresh analysis. After an edit, failure, cancellation or successful admission, explicitly select a network again or choose **Use normal network** to return to ordinary Downloads. The latter does not launch a request.

The two approvals have different lifetimes. No imported cookies or credentials still allows server-created session cookies. HTTP may expose those to G for a matching domain. A redirected request may also use G. Never governs automatic XFF in yt-dlp. Neither control guarantees anonymity. Only use trusted endpoints. See [measurements and TLS limits](STAGE-3U1-QUALIFICATION.md).

## Windows 3U · One local video

1. In either Downloads view, analyze one full video. Open Advanced Options, choose Advanced and select Network. Search for `--xff` or `--geo-verification-proxy` to jump directly to a control.
2. Select an explicit main HTTP proxy (M) and opt out of imported cookies and credentials. Use the exact spelling `http://IPv4:port` with decimal IPv4 and port 1–65535. Both addresses require distinct endpoints if a second one is used. Do not enter credentials, hostnames, escaped characters, a trailing slash, paths, query strings or fragments.
3. Keep the yt-dlp default (omit the flag), or disable automatic X-Forwarded-For (`--xff never`). Independently leave verification blank (M) or enter the second proxy (G). Read the destinations and warning, confirm, apply and add to the queue. Editing either destination or either choice resets confirmation. Clear G by deleting the field. Restore XFF by selecting the default. Clearing both preserves M and its opt-out.
4. The choices apply from the queued job's metadata refresh. Initial analysis, thumbnail preview and playlist inspection have already used the host's discovery settings. A new task needs its own approval. Failure never grants permission to use a different proxy. Manual retry reuses the saved intent.

The extractor decides which requests to mark. There may be none, multiple checks, or redirects to another host through G. G can receive IDs, metadata, query parameters and cookies set during this process. Disabling imported authentication leaves this session behavior intact. The XFF switch controls yt-dlp's automatic mechanism only. Existing headers in imported data and headers added elsewhere have separate owners. There is no IP privacy or location guarantee.

The reviewed scope is standard selection or explicit native `b`, optional local archive, automatic extractor, default IP settings, optional socket timeout and zero extractor retries. Keep subtitles, additional headers, legacy arguments, named route presets, SponsorBlock and other custom processing off. YouTube, direct manifest URLs and Original are excluded. There is no standalone route entry in Expert or a remote client. See [measurements and limitations](STAGE-3U-QUALIFICATION.md).

The built-in `sleep` choice supplies 0.75 seconds between extraction requests, 10–20 seconds before a media transfer and 5 seconds before subtitle transfer. The latter is relevant only when subtitles are actually requested. Expert simulation emits only the extraction delay. These values do not set the queue's inter-job timer. [Server timestamps and cancellation](STAGE-3N-QUALIFICATION.md)

## Local Expert HTTP client

[Windows 3T](STAGE-3T-REPORT.md) selects one available `--impersonate` value for a separate desktop analysis. The selector does not feed this VOD policy, its headers, routing or TLS settings. A prior raw value can still pass the legacy argument parser and composer where allowed. `YtDlpNetworkPolicy.OwnsOption` already includes this option for conflict detection. No new typed VOD support, import mapping or migration is implied.

## Windows 3Q SponsorBlock requests

For a custom server, the endpoint is a local profile in `sponsor-servers.json`. Store up to 24 names (1–40 letters, digits, spaces, hyphens or underscores) and canonical HTTPS origins. The store read limit is 64 KiB. No credentials, literal IPs, IDNs, fragments, query, non-root paths or ports other than 443 are accepted. Saving replaces the revision. The approval screen shows the destination before any segment lookup.

`SponsorServer.CheckRoute` checks the job at approval and again at execution. Explicit proxies, source binding, forced IP families and Generic extraction are incompatible. Inherit refuses a detected destination proxy or HTTPS_PROXY / ALL_PROXY. Explicit Direct is a deliberate user choice. The separate transport has no proxy support. It never silently converts a proxied job to Direct. Pacing, headers, source authentication and cookies are not forwarded to the service.

`SponsorApi` creates a fresh SocketsHttpHandler per operation. Its connect callback resolves the absolute hostname, rejects mixed or nonpublic answers and connects to the validated numeric addresses with the original TLS name. The conservative range filters use the [IANA IPv4 registry](https://www.iana.org/assignments/iana-ipv4-special-registry/iana-ipv4-special-registry.xhtml) and [IPv6 registry](https://www.iana.org/assignments/iana-ipv6-special-registry/iana-ipv6-special-registry.xhtml). Revisit the exclusions on registry changes. Routing inside private networks that use globally allocated addresses cannot be inferred solely from address bits. No TLS exceptions, redirects, shared cookies, tracing headers or automatic service fallback. The destination learns the connection address, timing, categories and a 16-bit prefix derived from the video ID. It could infer the video. The prefix provides no anonymity guarantee.

The 10-second budget includes connection, headers and body. Headers are capped at 16 KiB, decoded body at 256 KiB with one overflow detection byte, JSON depth at 10, records at 64, segments at 128 across the response and 8 for the matching ID before deduplication. No raw address, request or response is needed in diagnostic messages.

[Windows 3Q.1](STAGE-3Q1-REPORT.md) distinguishes a coherent prefix miss from invalid data and validates a 404 body. The separate default yt-dlp processor shares the extractor's global HTTP headers. Explicit Accept-Language or legacy source headers conflict with native Mark and Remove. The editor keeps the settings intact for review. Off can still send source headers. A manually approved profile remains subject to all routing and consent checks above.

## Windows 3Q.3 · The built-in service

The default destination and processing method are separate choices. For a supported source language, set Accept-Language in Network, then choose MTD in SponsorBlock and approve the job. The source refresh and media requests retain the language. The separate SponsorApi handler has the same routing and response limits as a custom origin. No profile name or address entry is needed. Opening the form, switching choices, searching and cancelling do not contact the service.

The native header conflict remains a hard stop, including resolved legacy headers, Referer, User-Agent and XFF. The isolated method does not accept a legacy argument string. An incompatible route must be reviewed explicitly. No automated change of proxy mode or credentials is made. The built-in destination is fixed in code. The local revocation generation contains no URL or editable profile. [Grant lifetime](YTDLP-JOB-SNAPSHOT-MIGRATION.md#schema-14--windows-3q3)
