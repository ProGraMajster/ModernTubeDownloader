# Local VOD network profiles

The Advanced Options and preset editors share one bounded network intent in snapshot schema 6. The Windows worker applies it to metadata refreshed for the job, native download, and subtitle requests. Source discovery and the initial playlist preview still use the host's discovery configuration, since a download profile may only be chosen after preview. LIVE owns its network behavior separately. Web Remote omits local network presets from its picker and rejects local profile IDs at admission.

| Setting | Scope |
|---|---|
| Proxy | Runtime default, explicitly direct, or a credential-free HTTP, HTTPS, SOCKS5 or SOCKS5h endpoint. Custom endpoints require explicit cookie opt-out. |
| Source routing | IPv4 or IPv6, or a matching explicit source address assigned to an active interface. yt-dlp uses the same parser destination for these options, so the exact source address takes precedence. |
| Safe headers | Bounded `Accept-Language` list. Portable values carry no authorization or cookie header. |
| Socket timeout | 1–120 seconds for native socket operations. Profiled metadata has a separate 90-second overall deadline. Download/subtitle execution remains cancellable by the owning job. |
| Pacing | 0–60 seconds for extraction requests, media start, and subtitle starts. The maximum download delay requires a minimum. |
| Extractor attempts | 0–20 retries. A job that explicitly sets this budget uses one automatic queue attempt. |

`--geo-verification-proxy` and `--xff` remain inventoried. They need a separately reviewed routing contract and controlled source fixtures. The typed profile keeps existing TLS verification. The local HTTP fixtures cover the proxy and direct paths listed in [qualification](STAGE-3C-QUALIFICATION.md). HTTPS proxy, SOCKS and IPv6 transport require independent fixture results.

Stage 3D supplements that evidence with real SOCKS5 address, SOCKS5h hostname and direct IPv6 loopback paths on both stable Windows x64 runtimes. HTTPS proxy with a dedicated test trust root and late interface removal remain open. [Stage 3D qualification](STAGE-3D-QUALIFICATION.md)

The built-in `sleep` choice supplies 0.75 seconds between extraction requests, 10–20 seconds before a media transfer and 5 seconds before subtitle transfer. The latter is relevant only when subtitles are actually requested. Expert simulation emits only the extraction delay. These values do not set the queue's inter-job timer. [Server timestamps and cancellation](STAGE-3N-QUALIFICATION.md)
