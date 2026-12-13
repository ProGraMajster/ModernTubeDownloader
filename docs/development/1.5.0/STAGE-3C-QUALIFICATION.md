# Stage 3C qualification

| Slice | Evidence | Result and boundary |
|---|---|---|
| 3C.0 | Official Windows x64 stable 2026.12.06 and 2026.12.12, independent clean-PATH runs | 20 focused tests passed for each build. These runs include real subtitle and multi-artifact media. The selection regression checks retaining the prior runtime when the newer executable's bytes no longer match. |
| 3C.1 | Schema/legacy review, runtime profile, selection grammar, preview admission, preset and Batch checks | 21 focused tests passed in the runtime and selection run. The managed lazy subset has a 200-item cap; unbounded native lazy loading and full filter grammar have no parity claim. |
| 3C.2 | Archive import, duplicate claims, idempotent journal recovery, publication, selection/preset and Batch checks | 16 focused tests passed. Journal recovery reopens published final bytes and persists one archive record. Physical power failures were outside this run. |
| 3C.3 | Transfer policy, archive, queue and real HTTP fixtures | 18 focused checks passed in the initial slice. The approved 2026.12.12 executable made exactly two media requests after a single HTTP 503. It preserved 261,120 bytes after one connection drop and used the matching Range on retry. The full and resumed bytes matched the source by SHA-256. |
| 3C.3 expanded | HTTP 429, cancellation during backoff, native HLS | The native HTTP downloader rejected 429 after one request. Cancellation during 503 retry backoff prevented a second request. Strict HLS mode stopped on the missing middle fragment. Explicit skip allowed an FFprobe-readable MPEG-TS result. |
| 3C.4 | Profile validation, local HTTP proxy and direct execution, credential canary, Remote and cookie regressions | 106 focused Windows tests with the 2026.12.12 runtime selected for real fixtures. Managed IPv4 VOD published 6,917 bytes in one queue attempt. The profiled socket timeout stopped a single stalled request. The YouTube selector rejected the generic source before sending a request. Explicit cookie opt-out worked with the synthetic configured cookie file held exclusively. |
| Shared Core | Portable reference boundary and existing resolver contracts | 12 focused tests passed. Parsing an IP address uses only a .NET base-library reference. Connection checks and process execution stay on Windows. |
| Earlier runtime | Repeat the three real HTTP, HLS and managed network fixtures with 2026.12.06 | 3 passed. The same three cases passed inside the 2026.12.12 Windows run. |
| Final Windows regression | Runtime replacement, playlist policy, archive/journal, storage safety, subtitle/media resolver, Web Remote, cookie and Stage 3C transfer/network cases | 148 targeted tests passed. Release test build succeeded with zero warnings and errors. The test process used PATH without global FFmpeg and the FakeTool from that build. |

The real HTTP transfer fixture isolates the native behavior from the Windows queue and verifies the bytes on both paths. Resolver and snapshot tests cover the supported configuration surface. The isolated Windows network fixture passes a proxy-only host to the production metadata runner and a direct loopback source through the production queue. It observes the header at the server, locks the synthetic cookie file and checks the published result. It also checks partial History status under explicit fragment skipping and the managed workspace's exact executable digest. The server fixtures use local synthetic data.

The local run stores TRX and fixture observations under the Stage 3C temporary evidence directory. The repository retains the reproducible fixture source and results in this report.

## Pending qualification

- Transfer: map HTTP 429 behavior through the Windows queue, qualify application restart during native HTTP/HLS/DASH transfer, and add corruption and DASH fixtures. Measure rate limiting and fragment concurrency, verify exhausted-disk behavior with local fixtures, and distinguish materially changed origin responses from same-resource range continuation.
- Network: use an isolated trust root for HTTPS, add a credential-free SOCKS fixture, cover IPv6 and late interface removal, measure deadlines per context, and exercise YouTube extraction with the named filter. Qualify routing and pace choices separately.
- Desktop: run Classic and Modern native UI automation for PL/EN navigation, workflow search, preset restoration and large playlist paging. Run crash-point injection across every journal/History/archive/queue boundary.
- Android, PWA and release: independent qualification remains under the existing platform and release gates.
