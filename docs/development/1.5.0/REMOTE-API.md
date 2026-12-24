# Web Remote HTTP read contract v1

This is the read portion of [#120](https://github.com/ProGraMajster/ModernTubeDownloader/issues/120).
The desktop process owns queue, LIVE, settings and scheduling. The adapter projects the current
desktop services and keeps no separate jobs, page cache or session history. See the
[operator guide](../../../WEB_REMOTE.md) for private binding, TLS and pairing.

## Compatibility and discovery

| Client and host | Contract |
| --- | --- |
| 1.4.x client, 1.5.0 host | Existing unversioned endpoints and bootstrap fields remain available. |
| Client supporting both contracts, older host | No version header. A client with explicit legacy support can use the existing endpoints. |
| Client supporting v1, authenticated 1.5.0 host | Discover the version, authenticate, negotiate capabilities, then read the v1 endpoints. |
| Host deliberately configured for anonymous legacy use | The host omits the version header and denies v1 with 403. The existing legacy behavior is unchanged. |
| PWA or future native client requiring v1 | Stop if version 1 or a required capability is unavailable. Re-negotiate after a host restart or a new session. |
| Browser extension | Existing native messaging and protocol handling are separate. No cross-origin web access is granted. |

1. Read `GET /api/auth-mode` on the selected origin. Its public JSON contains exactly
   `authenticationRequired: boolean` and `desktopLanguage: string`. The response header
   `X-MTD-API-Versions: 1` advertises an available protocol. Interpret version identifiers as
   individual decimal numbers in a comma-separated list. This response exposes no capability,
   session identifier, queue state or readiness.
2. Use the existing same-origin pairing flow. A browser submits `POST /api/pair` with
   `{"code":"…"}`, matching `Origin` and `X-MTD-Request: 1`. The host sets a strict HttpOnly
   session cookie with Secure on HTTPS. Bearer authentication remains available for authorized
   diagnostic clients. Keep tokens out of URLs, browser storage and logs. Prefer a trusted
   HTTPS connection. Version negotiation does not establish trust in a certificate.
3. Call `GET /api/v1/capabilities` and check both `apiVersion` and the required names.
   The optional `require` query accepts up to eight occurrences of 1–64 UTF-16 code units
   each. Names are case-sensitive. For example,
   `?require=queue.page&require=live.page` requires both reads. A missing capability gives
   406 with `{"error":"unsupported-capability"}`. Ignore unrecognized additional capabilities.
4. Treat a 401 as a lost session. Drop client-side validators and private data, then re-pair.
   A 403 indicates an origin, host or access restriction. Never turn either response into
   a retry through another authentication mode, a different origin or a weaker transport.

## HTTP surface

All v1 endpoints use GET without a request body. They inherit the host's exact Host and
Origin checks, private interface selection, authentication, rate limiting and
`Cache-Control: no-store`. The listener is off by default. Local settings control whether
readiness is visible, independently of client capabilities.

| Endpoint | Capability | Query | Successful JSON |
| --- | --- | --- | --- |
| `/api/v1/capabilities` | Authenticated discovery | Optional repeated `require` | `Capabilities` |
| `/api/v1/status` | `status.read` | None | `Status` |
| `/api/v1/queue/page` | `queue.page` | `page`, optional `pageSize`, `status`, `q` | `Page<QueueEntry>` |
| `/api/v1/live/page` | `live.page` | Same names, LIVE status values | `Page<LiveEntry>` |

Every page query parameter occurs at most once. Use decimal digits for integers.
`page` is required and zero-based. `pageSize` defaults to 30 and accepts 1–30.
The offset `page * pageSize` must fit in a nonnegative signed 32-bit integer.
Pages beyond the collection return an empty array with the current matching total.
An absent or empty status selects all rows. Queue filters are `queued` (queued or waiting),
`active` (video, audio, merge or finalization), `failed` and `completed`. LIVE filters
are `active` (including pending), `scheduled` and `recent` (remaining states).

`q` accepts up to 120 UTF-16 code units before trimming. Search is an ordinal,
case-insensitive substring match against the displayed title. Both legacy and v1 views replace
source-URL fallbacks, titles containing a URI scheme separator and fully qualified path
titles with a localized untitled label. Versioned titles are limited to 512 UTF-16 code units without
splitting a surrogate pair. Hidden suffixes and source URLs do not participate in search.
Use `X-MTD-Language: en` or `pl` to select the corresponding display strings. Other values
use the desktop locale. Render server-provided titles and labels as plain text.

## Wire schema

The following TypeScript types describe the JSON keys. All fields are present.
Nullable values use explicit JSON null. IDs are stable UUIDs. Times use ISO 8601 with
an offset. Counts are integers and durations are seconds. Clients should tolerate
new response fields and unknown enum strings. Use the machine values for control flow.

```ts
type Capabilities = {
  apiVersion: 1
  capabilities: string[] // currently status.read, queue.page, live.page
  limits: { defaultPageSize: 30, maxPageSize: 30, maxQueryLength: 120, maxTitleLength: 512 }
}

type Status = {
  apiVersion: 1
  paused: boolean
  count: number
  language: string
  authenticationRequired: boolean
  remainingAdmissionSeconds: number | null
  readiness: {
    engine: string
    ytDlp: boolean
    ffmpeg: boolean
    deno: boolean
    storageBlocked: boolean
    queueBlock: "readOnly" | "diskFull" | "lowSpace" | "directory" | "persistence" | "paused" | "engine" | null
    active: number
  } | null
}

type Page<T> = {
  apiVersion: 1
  page: number
  pageSize: number
  total: number
  items: T[]
}

type QueueEntry = {
  id: string
  position: number // one-based position before filtering
  title: string
  status: string
  statusText: string
  progress: number
  speed: number | null
  etaSeconds: number | null
  quality: string
  container: string
  range: string | null
  retryAttempt: number
  maximumAttempts: number
  priority: string
  priorityText: string
  error: string | null
  hasThumbnail: boolean
}

type LiveEntry = {
  id: string
  title: string
  state: string
  stateText: string
  recordedSeconds: number
  bytes: number
  speed: number | null
  nextCheckAt: string | null
  retryAt: string | null
  scheduledStartAt: string | null
  partsCount: number
  startPolicy: string
  canResume: boolean
  isActive: boolean
  retryCount: number
  quality: string
  container: string
  error: string | null
}
```

The adapter exposes localized known failure messages and omits raw diagnostics. It has no
fields for filesystem locations, metadata blobs, command lines, tool arguments, authentication
material or updates. Text supplied by a media provider remains untrusted.

## Polling and errors

Successful status and page responses include an ETag for the exact serialized projection
and `Vary: X-MTD-Language`. A client already displaying the same URL, query, language and
session may send `If-None-Match`. A matching tag gives 304 without a body. A changed
representation gives 200 with replacement JSON. Retain the current representation in
memory only. Discard validators when the view or identity changes. The host still scans
the current collection and serializes the bounded result on a conditional read.

Desktop state can change between polls and during a page read. Reconcile by ID, recheck
the last available page after deletions and avoid overlapping polls. Abort work for abandoned
views. A tag validates a representation and confers no write permission or mutation revision.
The host forwards cancellation to the authoritative page scans. Pause polling on hidden
pages and back off after network failures or 429 responses.

The embedded client negotiates once per authenticated session and again after a failed
read. Its normal visible interval is three seconds. Failed automatic reads delay the
next attempt by 3, 6, 12, 24 and then 30 seconds. Once the host has advertised a version,
that tab refuses a missing or incompatible offer. A 401 clears the private views and
stops privileged polling until pairing. Unsaved form edits can survive reconnect in
the current tab. The browser keeps up to three conditional responses in memory and
never saves them in localStorage.

| HTTP status | Meaning |
| --- | --- |
| 400 | Invalid or unexpected request data, including duplicate page arguments or invalid filters. API validation returns `{"error":"invalid-request"}`. |
| 401 / 403 | Authentication required or access denied. |
| 404 / 405 | Unknown route or unsupported method. Unsupported versions have no implicit fallback. |
| 406 | A required capability is unavailable. |
| 413 | Declared request body larger than the 8192-byte host limit. Smaller read bodies are also invalid. |
| 429 | Global per-IP budget exhausted. The host permits 120 requests per minute, including other routes. |
| 500 | Unexpected host failure. Clients must tolerate an empty body on errors. |

## Qualification boundary

[WebRemoteApiContractTests](../../../ModernTubeDownloader.Tests/WebRemoteApiContractTests.cs)
uses a loopback listener with a temporary profile, deferred workers and FakeTool.
It covers paired and bearer access, revocation, restart, negotiation, invalid input, bounded
projections, concurrent reads during a desktop edit, conditional requests and direct
cancellation of the page handlers. The existing Web Remote security and integration suites
remain the compatibility checks for legacy clients and HTTPS.

[WebRemoteApiContract.test.cjs](../../../ModernTubeDownloader.Tests/WebRemoteApiContract.test.cjs)
executes the embedded JavaScript against a simulated host and clock. The idle fixture
permits at most 84 requests in its first simulated minute, including bootstrap, locale,
capability and preset requests, with no thumbnails or user actions. It checks zero
requests during a subsequent hidden minute. These bounds describe the fixture only.

No v1 write endpoints are advertised. Existing mutations, presets and thumbnails retain
their unversioned routes. Do not retry an uncertain legacy mutation automatically.
Durable command deduplication, write revisions, transport comparisons and measured mobile
latency, CPU and traffic remain separate acceptance work for #120.
