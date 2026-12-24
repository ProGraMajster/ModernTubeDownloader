# Windows 3U.1 · Qualification

[Scope](STAGE-3U1-REPORT.md) · [Common Windows lab setup and executable identities](STAGE-3U-QUALIFICATION.md#reproduction-on-a-windows-x64-test-machine)

Entry `79c9541`, characterization `8bd4898`, product `581e6b4`. SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Each Windows x64 EXE passed version and SHA-256 checks before use. The preparation script checked the staged bytes again.

| yt-dlp | SHA-256 |
|---|---|
| 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |

## Isolation and positive controls

A new zero-capability Windows AppContainer hosted the two binaries and three loopback endpoints. The server verifies its token. Only fixture requests receive synthetic data. No forwarding or host networking changes. The test invocation adapter passes the actual argument vector unchanged. Ordinary discovery has D in the environment. The worker has a dead proxy and a bypass wildcard. This is test setup, never a user preference. The host test services use a rejecting in-memory HTTP handler for their shared client and independent thumbnail client. It counts calls before any socket or DNS resolution. Only the known cover request is expected in ordinary mode. Tools come from validated local paths, updates and Remote are off, and each scenario has a separate profile.

Before product edits, Classic .06 and Modern .12 ran the original five sequences. Typing and Enter produced zero calls, then Analyze or the Modern video chip started one process. D received the page, API, node and manifest with XFF every time. This reproduced the distinction that the previous M environment concealed. Paste was traced through its URL assignment in code. No system clipboard or physical desktop was used.

## First analysis and post-restart transfer

Each row describes **one job** on each of Classic and Modern, on each EXE. A cycle lists page, API, node and manifest in order. The body sizes are 46, 200, 60 and 158 bytes. A native transfer adds two M segments, 24,252 and 28,200 bytes. Counts exclude HTTP framing.

| Choice | Discovery | M/G/D bytes at discovery | XFF first | Job refresh | Transfer | XFF job |
|---|---|---|---:|---|---|---:|
| Ordinary, then M | DDDD | 0/0/464 | 4 | — | MMMM MM | 6 |
| M, never | MMMM | 464/0/0 | 0 | MMMM | MMMM MM | 0 |
| M and G | MGMM | 264/200/0 | 4 | MGMM | MGMM MM | 10 |
| M, G and never | MGMM | 264/200/0 | 0 | MGMM | MGMM MM | 0 |
| Ordinary, clear both in Advanced | DDDD | 0/0/464 | 4 | — | MMMM MM | 6 |

Each of the eight never discoveries now has zero automatic XFF across its four requests. Previously all 32 had the header. The 80 subsequent job requests still had zero. Ordinary discovery made one thumbnail attempt before queue admission. Dashboard cards can request it again independently. Reviewed discovery, its worker and the later opens produced zero thumbnail attempts. For the reviewed discovery calls the test checked explicit M, both no-import flags, the two selected options, and that the job dialog opened with identical choices and fresh consent. For every admitted job, the restarted queue retained its identity, the two decoded tracks matched the generated reference independently using FFmpeg with `-xerror` and SHA-256, and two later opens retained Completed, the file, one History row and one archive entry. The combined choice also exercised scheduling and a changed quality default.

The 20 discoveries totaled M 40 requests / 3,968 bytes, G 8 / 1,600 and D 32 / 3,712. There were 12 ordinary .NET thumbnail attempts through the first restart boundary, including four extra card requests, and zero on the reviewed path. The workers totaled M 152 / 1,060,688 and G 16 / 3,200. D received zero. The discovery and transfer totals exclude negative controls and manual retries.

## Faults and route changes

First analysis on each shell and EXE exercised a required G refusal (M 46, G 403/17), M refusal (M 403/17), timeout and cancellation (M 46, G with no response), URL edit and route edit during the wait. No fallback to D, implicit queue, output, History or archive. Replacement with approved M alone produced four M requests with XFF. A YouTube input produced no traffic. Explicitly returning to normal produced DDDD, followed by a newly approved MGMM. Changing the route during the job review invalidated the result. Separate policy checks reject unsupported late results, including playlist and LIVE. Stale-response checks use operation identity and cancellation. The live test interrupts an in-flight call, without fabricating a successful late process result.

On the worker each shell and release covered required G refusal, closed G, timeout, cancellation, M refusal, changed legacy arguments and unavailable tool. Closed G uses the existing post-discovery route review. The latter two produce zero worker calls. Each failure left no output, success History or archive after two more opens. Only an explicit retry of the refusal resumed with the same ID, MGMM MGMM MM, no XFF, matching decoded media and one History and archive record.

## Native controls

Both EXEs ran 15 CLI cases each in the isolated lab. Server-created host-only cookies stayed off the sibling API. A domain cookie reached G for the matching API. A combined 302 test sent the next request to G on a different host without the cookie. Only presence bits were recorded. The [PBS extractor](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/pbs.py#L481-L498) received 403 on optional localization through G, proceeded to a different page on M and ultimately failed on intentionally incomplete data. This was one native invocation with no MTD retry. LeIE's required API refusal stopped extraction.

HTTPS was a separate **auxiliary** CLI test. A 302 from the page or API led to a synthetic TLS responder terminating CONNECT on M or G respectively. It never connected outward. Each EXE and role produced one CONNECT per case. The production trust configuration rejected the private issuer. For process-only trust, `--compat-options no-certifi` and a child-only `SSL_CERT_FILE` allowed one decrypted GET and exit 0 for the matching certificate. Wrong SAN and untrusted issuer each produced zero GETs and exit 1. No system store, application trust policy, executable or certificate checks were changed. No positive production-trust HTTPS claim.

## Reproduction

Use the [3U setup and filters](STAGE-3U-QUALIFICATION.md#reproduction-on-a-windows-x64-test-machine) with a new root. Use the current fixture and temporary three-listener server. For each EXE run the two Boolean combinations of `modern` and `errors` in all four pairings for `Fixture=Stage3UReal`. Also run `Fixture=Stage3U1Fault` filtered by `modern` for each shell. Use fresh evidence directories and lane names. Start and stop the server with the same 3U recipe. For each CLI lane run the existing cli command. For TLS run `./scripts/New-VerificationLabCertificates.ps1 -Root $root` once, copy the media files into the new scratch/tls directory and serve that directory. Run `py -3.10 -I -B $runner run $root py310/python.exe -I -B Qualify-VerificationRoutes.py tls scratch/tls y06.exe` and repeat for y12.exe. Stop all listeners before disposing the profile. Test-host evidence is distinct from physical desktop, public-site or sustained-transfer validation.

## Build and evidence boundaries

The initial Release build took 13.92 s. An intermediate nullable warning on the optional custom path was corrected. The product rebuild (31.92 s) and the test-only rebuild (10.37 s) completed without warnings or errors. `ddce715` includes the final observation corrections. The matrix used the same product at `581e6b4` throughout. First the Windows reader opened the event journal without writer sharing, intermittently preventing the Python listener from appending a cancellation event. It now shares the file with the writer and reads complete records. Also, the original one-thumbnail check was made after admission and observed two requests in Modern. Measuring preview before admission and separately counting the later card captured both. The reviewed zero-attempt assertion extends through the worker and subsequent opens. The two affected cases ran again with fresh MTD profiles and the same limits.

A final UI guard at `cfafdcd` explicitly clears the previous thumbnail binding and disables input-mode changes while guarded. The two rejecting test clients share their owner. A separate Release output during ongoing regressions built in 47.39 s with zero warnings and errors. The 35 focused entry and keyboard/layout cases were repeated there. They include actual dialog invocation, cancellation and explicit return in ModernFormsTestHost at 100% and 150% in EN, PL, DE and JA for both shells, plus resource checks for 16 catalogs. The network matrix was not repeated for this last guard. An early auxiliary totals script shadowed a Python built-in. Correcting its variable and rerunning verified all 16 TLS outcomes and the listener totals.

The version-bound catalog regression suite passed on the read-only 2026.12.06 capture. The progress generator and its check preserved 185 integrations (45 partial), 32 baseline, 16 pending and 17 unavailable across 250 groups and 317 spellings. The verification profile and listeners were closed. The lab discarded temporary signing material and 23 verified staged binaries totaling 448,065,672 bytes. The isolated final build had 155 duplicate dependencies matching the regular build by SHA-256 (480,393,724 bytes). Only these verified copies were removed from that build. Unique evidence and unrelated build trees were preserved. The summed checkout went from 3,446,425,809 to about 3,447,791,786 bytes. Shared product/test bin trees ended at 1,232,654,587 and 991,262,395 bytes. Free space varied from 607.137 GiB at entry to 603.483 GiB after duplicate removal. File sizes do not measure recovered space.

## TRX reconciliation

The accepted selection has 25 new TRX files, 144 passed executions, 91 unique test IDs and names, no failures or skips. This includes 70 boundary/UI/regression checks, 35 final guard checks, 12 lab sequences, five runtime/network cases (including two transport receipts and two real-network receipts), eight 3S/T cases, four 3Q.3 cases, four 3R.1 cases and six 3R.2 cases. The controls include authentication, migration, Remote, presets and scheduling. Use the 3U regression filters for checks, network, c, expert, sponsor, http and segments. The check class now includes the two previously separate boundary checks. No previous-stage result was counted.

All 33 new TRX files together contain 185 executions, 91 unique IDs and names, 183 passes, two failed executions described above and zero skips. Earlier or superseded evidence accounts for 41 executions including both failures. The CLI and TLS cases and the loops inside each test are excluded from TRX counts.

## Repeat after the preview guard, 24 December 2026

The 3W entry build included the guard from `cfafdcd` on top of the 3V baseline `6596f8b`. The uncommitted Expert presentation work was present. This measurement predates the #82 persistent cache changes. The test now loads a real synthetic blue PNG on D, waits for a visible non-null image, then observes the image become null and hidden after protected analysis. The request counter stays at one across that transition.

Release SHA-256 from `%TEMP%/MTD-1.5.0-Stage3W-Q1/build-network.csv`

| Assembly | SHA-256 |
| --- | --- |
| Product | `FE3CB3C7D3E26431EC7B6DAD6CED3AE72E215A43679C263156893298B199E1EE` |
| Tests | `BE1AEDA679F0CC1D644CEA540D3CA1E4021906743208F9899A7FAF7776A08174` |
| FakeTool | `A12792C81510D1A8CB6FC991598B7DB6E1C71959D9C9ED1CBF8D6CCB8FCCDF8A` |

Same procedure as above. Fresh lanes `net{06,12}-{0,1}-{0,1,f}` select the reviewed executable, Classic/Modern and the ordinary, fault or discovery-fault case respectively. All 12 TRX files contain one executed pass each, with 12 server stop markers. The five successful variants across four combinations produced 20 jobs. The test compared SHA-256 of both decoded tracks against the lane reference via FFmpeg and checked queue, History and archive after reopening.

| Variant | Discovery with XFF | Job with XFF | Job routes |
| --- | --- | --- | --- |
| baseline | 16/16 | 24/24 | M 24 |
| never | 0/16 | 0/40 | M 40 |
| second | 16/16 | 40/40 | M 32, G 8 |
| both | 0/16 | 0/40 | M 32, G 8 |
| clear | 16/16 | 24/24 | M 24 |

Independent aggregation of the lane profiles' `routes.json` in `route-review.log` confirms **0/32** and **0/80** for never plus both. No recorded cookie or secret. Protected paths attempted zero thumbnail requests. The discovery controls observed DDDD followed by MGMM. Main and secondary refusal, cancellation, timeout, invalidation, missing/changed state and retry controls passed separately. The isolated Windows lab used synthetic services and both approved executables. No public provider or physical UI result is inferred.
