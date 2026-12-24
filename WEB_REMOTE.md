# Local network remote

The web remote runs **inside** ModernTubeDownloader and uses the same queue, worker, metadata analysis, settings, and history services as the desktop UI. It is disabled by default; no HTTP listener exists until it is enabled in Settings.

In 1.4.0, use the queue and LIVE filters to page through larger collections. Priority changes require Apply and only affect eligible queued jobs. The add form can select an existing named preset, and each required override is reviewed before submission. The app keeps the preset's destination on the desktop. Connection readiness and retained drafts help after a dropped link. [Workflow and connection evidence](docs/development/web-remote-completion.md)

## Enable and connect

1. In **Settings → Local network remote**, choose a stable private IPv4 address and port (default `18765`). Use an existing fixed address or DHCP reservation if available. Save the selected address before enabling access. `127.0.0.1` is for testing on this PC only. LAN access requires both HTTPS and pairing, including after an upgrade.
2. Turn on **HTTPS (LAN)** and **Require pairing**. Generate a certificate for the saved address, check its fingerprint, enable Web Remote and save. **Show QR code** displays the address only. The one-time pairing code is separate.
3. On a device in the same private network, verify trusted HTTPS and enter the code from Settings. **New code** preserves existing sessions. Open **Paired sessions** to check local pairing, activity and expiration times and revoke an individual browser. Confirm the matching session ID before revocation. A browser can read and modify queue and LIVE data. The ID in this list cannot authenticate a client.
4. If Windows Firewall asks about access, allow only private networks you trust. The app does not create firewall rules, enable UPnP, forward ports, or provide a cloud relay. If the page is unreachable, check the selected interface, device network, and firewall policy. The app never binds to `0.0.0.0` or a public IP.

Disabling Web Remote, rotating the certificate or restarting the listener ends existing sessions. Reconnect using a fresh code. The running listener checks its interface and certificate validity every 30 seconds. If the address disappears or the certificate expires, the listener stops. After an address change, select and save the new address, generate the matching certificate and repeat trust verification. A change of scheme, IP address or port gives the browser a different origin. Remove obsolete shortcuts and install again if needed. See the [PWA guide](docs/development/1.5.0/REMOTE-PWA.md).

## Security boundary

Legacy unencrypted HTTP and anonymous mode are limited to `127.0.0.1`. Existing LAN configurations lacking either HTTPS or pairing remain stopped until reconfigured. Do not expose this service through a reverse proxy, public Wi-Fi, port forwarding or a VPN that admits untrusted clients. Binding alone cannot control network forwarding.

An eight-character code (`23456789ABCDEFGHJKLMNPQRSTUVWXYZ`, displayed `ABCD-EFGH`) has 40 bits of entropy, ten-minute TTL and single-use semantics. Attempts are limited to five per minute per client and eight per code across clients; exhausted codes must be regenerated. `POST /api/pair` exchanges it for a fresh 256-bit opaque session, not a shortened bearer. The browser receives an HttpOnly, SameSite=Strict cookie, Secure on HTTPS, with an absolute eight-hour lifetime. Server-side lookup stores a hash. JavaScript cannot read this cookie; localStorage/sessionStorage contain no credentials. Codes and sessions never enter persistence, QR, URLs or logs. Legacy diagnostic bearer authentication remains supported, but is not exposed by browser UI.

Pairing, logout and cookie-authenticated mutations require an exact matching Origin and `X-MTD-Request: 1`. A bearer does not replace these checks on pairing or logout. The server rejects foreign Host and Origin values and does not enable CORS. Private responses use `no-store`. The [public shell](docs/development/1.5.0/REMOTE-PWA.md) has its own cache policy. See the [versioned API](docs/development/1.5.0/REMOTE-API.md).

## HTTPS and certificate trust

The local one-year RSA server certificate names the selected IP in its subject alternative name. Missing, expired, corrupt, replaced or mismatched certificates require review. The host never automatically downgrades to HTTP. Use **Generate / regenerate certificate** explicitly to replace a certificate and check the new SHA-256 fingerprint on the desktop before pairing.

Private PFX bytes are encrypted with per-user Windows DPAPI under `WebRemote/certificate.protected`; ACLs restrict the directory to the current user and LocalSystem. Decrypted PFX bytes exist only in memory. Windows TLS uses a transient per-user key container, not a persisted plaintext PFX. Export saves the public certificate only; Settings displays its SHA-256 fingerprint. No root trust or firewall rule is installed automatically.

Self-signed certificates are not automatically trusted by Chrome or phones. Verify the fingerprint and use your device's deliberate trust procedure if desired. Ignoring a warning is not certificate validation. Real Kestrel TLS tests verify the exact certificate/IP and Secure cookies, not phone trust UX. [Kestrel documentation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel?view=aspnetcore-10.0).

## Language

The default **🔄 Follow app / Z aplikacji** setting tracks the desktop language. Both the pairing screen and dashboard check `/api/auth-mode` every three seconds while visible. The public JSON contains only `authenticationRequired` and `desktopLanguage`. Changing the desktop language updates labels, errors and the footer without reloading. Select an individual language or **🌐 Browser language** to override this behavior. The browser saves only your language preference in localStorage. Choose **Follow app** to resume synchronization. The theme follows the browser's preference.

The remote add form accepts only YouTube-family HTTPS URLs (`youtube.com`, its subdomains, `youtu.be`, and `youtube-nocookie.com`) in this MVP. This deliberate narrower scope reduces server-side request forgery risk from untrusted remote clients. The desktop application still supports other yt-dlp HTTP(S) sites. API clients cannot supply paths, shell commands, arbitrary yt-dlp/FFmpeg arguments, tool configuration, or raw logs. They cannot shut down the app.

The queue API returns presentation fields, not local file paths or raw metadata. Thumbnails, when present, are fetched through the existing thumbnail cache and returned as PNG after authentication; the browser does not receive the thumbnail source URL. A failed operation returns a bounded error code; technical details remain in local sanitized logs.

## Remote interface and API

The panel refreshes every three seconds while visible and backs off after connection failures. It shows active and queued items first, with completed items in a collapsed section. The queue countdown uses the desktop scheduler's next admission time. Each row shows position, title, status, progress, speed, ETA, quality, container, selected time range, retry attempt, error message and thumbnail when available. You can add a video or playlist, pause or resume the queue, cancel active work, retry a failed item, remove an inactive item and move a queued item.

Version 1.5.0 adds [authenticated v1 reads](docs/development/1.5.0/REMOTE-API.md) for status and paged queue and LIVE views. A compatible host advertises `X-MTD-API-Versions: 1` on the public bootstrap response. The client negotiates supported reads after pairing, requests only the current pages and uses conditional requests for unchanged data. Older hosts and explicitly anonymous legacy configurations keep their existing routes. A failed negotiation never switches the connected tab to the older API. Re-pair if the desktop revokes the session. If you deliberately change the host's authentication mode, reload the panel.

The LIVE section has separate active, scheduled and partial/recoverable groups, elapsed duration, bytes/speed, part count and next-check/reconnect times; no percentage. `/api/live` observes the desktop `LiveSessionService`, not the ordinary queue. Stop and save, Cancel and Resume call that central service and its independent scheduler. Pausing the VOD queue has no effect on LIVE. Adding an active or upcoming URL through the ordinary add endpoint is deliberately rejected with **Open in desktop app**: starting a long recording requires desktop confirmation. Completed replays remain ordinary VOD downloads.

`POST /api/pair` and `POST /api/logout` pair and revoke the current session. Versioned reads always require authentication. The unversioned endpoints below require a session or diagnostic bearer when pairing is enabled.

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/status`, `/api/queue` | Queue state and summary |
| GET | `/api/queue/page`, `/api/live/page` | Legacy paging with zero-based `page`, optional `q` and `status`, 30 rows per page |
| GET | `/api/queue/presets` | Eligible named preset IDs and names |
| POST | `/api/queue/{id}/priority` | Change an eligible queued item's priority |
| GET | `/api/queue/{id}/thumbnail` | Cached PNG thumbnail |
| POST | `/api/queue/add` | Analyze URL, validate quality/container/range, queue via existing services |
| POST | `/api/queue/{id}/cancel`, `/retry`, `/up`, `/down` | Bounded ordinary per-item actions |
| DELETE | `/api/queue/{id}` | Remove non-active item |
| POST | `/api/queue/pause`, `/resume` | Queue admission control |
| GET | `/api/live` | Separate safe LIVE session projection |
| POST | `/api/live/analyze` | Bounded classification/title/schedule projection, no raw metadata |
| POST | `/api/live/{id}/stop`, `/cancel`, `/resume` | Central LIVE Stop and save, Cancel, Resume |

The add payload uses `url`, `quality` (`best`, `2160`, `1440`, `1080`, `720`, `480`, `360`, `audio`), `container` (`Auto`, `Mp4`, `Mkv`, `WebM`), `rangeMode` (`full` or `custom`), optional `from`/`to` in `hh:mm:ss`, and optional `useSubtitleDefaults` / `useSponsorBlockDefaults` booleans. It has no raw command-line fields. The two switches can only request the app's saved policy; they cannot specify languages, categories, browsers, profiles, or cookie data. A custom range must have at least one bound; known media durations are enforced. A selected playlist uses one range for all entries; if any selected entry has a known duration shorter than the requested range, the whole add is rejected rather than silently truncated. Custom ranges cannot be combined with enabled subtitle/SponsorBlock defaults; SponsorBlock removal cannot be combined with subtitles.

User-selected Netscape `cookies.txt` authentication, when explicitly enabled in desktop Settings, is used server-side during analysis and download. The remote cannot query, select, or change the file path, and queue responses omit cookie configuration.

## Phone-friendly time range editor

Choose **Custom / Niestandardowy** and enter **Hours / Minutes / Seconds** separately for each bound. Each touch field uses a numeric keyboard, has a visible label and a 48 px minimum height; no colon needs to be typed. Blank components within a nonempty bound mean zero. Leave the entire From group empty to start at the beginning, or To empty to continue to the end. A preview shows the resulting range. Minutes/seconds must be 0–59, the end must be later than the start, and the existing 30-day limit remains enforced. Switching to Full media retains edits for later, disables the hidden fields and sends empty bounds.

The server contract is unchanged: the client assembles `hh:mm:ss` (or `d.hh:mm:ss` above 24 hours), not six new API properties. Tests: `node --test ModernTubeDownloader.Tests/WebRemoteTimeInput.test.cjs`; these 25 cases also run in CI. HTTP integration tests check embedded assets and retain the original API range test.

2026-10-04 physical phone feedback: the user reported working LAN connection/add flow and then a wrong keyboard for the former colon-delimited fields. After the change, the user confirmed the separate numeric fields are substantially better. Chrome checks at 320/390 px portrait, 844 px landscape and 1024 px desktop found no horizontal overflow and retained edits through Full/Custom. A real public Sintel 2–10 s request completed with History, VP9/AAC, 8.0078 s duration and a successful full short decode; the user confirmed playback. This does not validate every phone, token-ON pairing, QR, firewall prompt or the entire LIVE control matrix.

## Validation limits

Real loopback HTTP/HTTPS tests cover opt-in, pairing, single-use/expiry/attempt limits, cookie attributes, logout/restart/auth-mode revocation, Origin/Host checks, queue actions and shutdown. Certificate tests cover SAN, protected storage/ACL, public-only export and regeneration. These are not phone or multi-device LAN tests. Dated 1.0.0 feedback above is historical; candidate evidence and limitations are in [BROWSER_REMOTE_1_1_IMPLEMENTATION.md](BROWSER_REMOTE_1_1_IMPLEMENTATION.md).
