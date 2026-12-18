# Authentication and extractors

Existing authentication remains owned by `YtDlpAuthenticationProvider`. With host authentication selected, the job follows the current manual cookie file setting or the consented browser synchronization for the origin. The provider materializes the secret input at execution and releases its lease afterward. With explicit opt-out, the worker bypasses preparation and refresh and supplies `--no-cookies` and `--no-cookies-from-browser` together. Snapshots carry that decision and the nonsecret network intent. The browser integration remains the source of consent and cookie refresh.

| Family | Route |
|---|---|
| `--cookies`, `--cookies-from-browser` | Existing managed file or consented extension sync. Browser database paths, profile commands, and raw arguments remain outside the typed profile. |
| User/password, AP credentials, two-factor and media passwords | Future source-specific credential contract with explicit consent and redaction evidence before workflow support. |
| netrc, netrc command, client certificate and key flags | Future local expert context only after credential isolation and process policy review. |
| `--use-extractors` | Versioned Automatic, Generic and YouTube selectors. Each named selector limits extraction to its named extractor. The direct/HTTP proxy test covers Generic. |
| `--extractor-args` | [Windows 3O](STAGE-3O-REPORT.md) accepts only the YouTube comment order, total and per-thread reply count. It emits one extractor mapping in a dedicated local probe. Other keys and raw mappings remain blocked. |
| `--impersonate` | Inventoried. No extra backend was installed. |
| Dynamic MPD and HLS discontinuity pairs | Inventoried. Need bounded real fixture coverage for discovery, resulting formats and publication. |
| `--downloader`, `--external-downloader` | Managed paths stay owned by ToolManager and the separate LIVE/FFmpeg workflow. An external downloader requires a separate tool and argument policy with explicit review. |

The existing browser protocol carries no typed proxy endpoint, routing choice, cookies, or authorization header. A remote request cannot use a local-only named network preset. Synthetic validation covers userinfo and header injection rejection. The approved runtime registrations and remaining platform-specific qualification are described in [runtime compatibility](YTDLP-MULTI-VERSION-RUNTIME.md) and [Stage 3C qualification](STAGE-3C-QUALIFICATION.md).

## Windows 3O invocation boundary

Use the approved Windows x64 2026.12.06 or 2026.12.12 lease and the canonical HTTPS watch URL matching the admitted video. Only the dedicated comment invocation composes `youtube:comment_sort=top;max_comments=25,25,25,2,2` or another validated combination. Newest without replies uses `youtube:comment_sort=new;max_comments=25,25,0,0,1`. Repeating the extractor would replace the earlier mapping. Provider default omits `comment_sort`. The result is checked independently for public availability, extractor identity and video ID when using these overrides.

The probe uses no account, browser synchronization, configuration, plug-ins, remote components, cache or JS runtime. It does not inherit media credentials. One invocation at a time has a 30-second budget, five-second socket timeout, 0.35-second request interval, zero retries and separate 2 Mi-character stream caps. The test-only [offline replay](STAGE-3O-QUALIFICATION.md) adds isolated page fixtures at the process boundary. It adds no product option or launch mode.
