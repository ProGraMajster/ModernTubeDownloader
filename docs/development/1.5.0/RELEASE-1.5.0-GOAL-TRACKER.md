# 1.5.0 release goal

Scope from [milestone 3](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/3), [epic #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), its 29 children, the [roadmap](IMPLEMENTATION-ROADMAP.md), [test strategy](TEST-STRATEGY.md) and the owner goal. All 35 milestone items are open. Dependencies below use the current GitHub graph. Evidence through entry `6596f8b` is historical. Each row tracks the whole issue, including its linked acceptance tests. Android qualification is independent of #129. MFN 2.0 migration is a later decision.

| Source | Platform | Acceptance | Status | Depends on | Evidence | Remaining work / next step |
| --- | --- | --- | --- | --- | --- | --- |
| [#109](https://github.com/ProGraMajster/ModernTubeDownloader/issues/109) | Windows | Service boundaries, queue, LIVE, Batch, History, Organizer | partial | — | Stages 1, 2A, 3C | Check cross-shell lifetime and field regressions |
| [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) | Core | Parser, help, identity, drift and signed policy | partial | — | 3E, 3V, reviewed releases | Repeat executable comparison and verify trust inputs |
| [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) | Core/Windows | Resolver, precedence, snapshot, leases, redaction | partial | #109, #110 | 2B, 3D, 3U.1 | Check legacy migration and all admission paths |
| [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) | Windows | Basic, Advanced, Expert, presets, search, reset | partial | #111 | 3D, 3E, 3Q.2, 3V | Full catalog, 16 languages, native focus and DPI |
| [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113) | Windows | Selection, mux, encoding, chapters, SponsorBlock | partial | #111 | 3F, 3I, 3N.1, 3Q.3 | Check remaining grammar and decoded samples |
| [#114](https://github.com/ProGraMajster/ModernTubeDownloader/issues/114) | Windows | Search, list selection, archive, input, stop, join | partial | #111 | 3G, 3H, 3J.1, 3P, optin-default 53-row selection and reopen | Qualify remaining retry and transfer boundaries |
| [#115](https://github.com/ProGraMajster/ModernTubeDownloader/issues/115) | Windows | Pacing, resume, HTTP, DASH, HLS, LIVE | partial | #111 | 3C, 3E, 3R–3R.2 | Check interruption and unqualified protocols |
| [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116) | Windows | Templates, paths, sidecars, metadata, subtitles | partial | #111 | 3B, 3I, 3K, 3L, 3R | Recheck collisions, refresh and publication |
| [#117](https://github.com/ProGraMajster/ModernTubeDownloader/issues/117) | Windows | Network, auth, extractors, signed runtime, JS | partial | #111 | 3C, 3O, 3T, [3U.1](STAGE-3U1-QUALIFICATION.md), [3X](STAGE-3X-AUTH-CHANNELS.md) | Verify credential boundaries and EJS |
| [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) | Windows | Local utility, config, aliases, output, privacy | in progress | #111 | 3P, 3S, 3T, 3V, [3W](STAGE-3W-QUALIFICATION.md) | Reconcile remaining contracts with #119 |
| [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) | Windows | All groups, names, effects and restrictions | partial | #112, #113, #114, #115, #116, #117, #118 | 3X ledger 197 (56 partial), 32 baseline, 4 pending, 17 unavailable | Reconcile every route with real effects and policy |
| [#120](https://github.com/ProGraMajster/ModernTubeDownloader/issues/120) | Remote | Version, paging, grants, retries, idempotency | in progress | #109 | [API](REMOTE-API.md) 9e57f96, be49e7b | Qualify remaining commands and independent host grants |
| [#121](https://github.com/ProGraMajster/ModernTubeDownloader/issues/121) | Remote | Stable TLS origin, pairing, revocation, rotation | in progress | #109 | [LAN and sessions](../../../WEB_REMOTE.md) 6525413, trust4 | Qualify rotation, trust on real clients, permissions and CSRF |
| [#122](https://github.com/ProGraMajster/ModernTubeDownloader/issues/122) | PWA | Manifest, icons, static cache, install, offline | partial | #120, #121 | [PWA](REMOTE-PWA.md) 02dceed | Trusted installation, update and physical clients |
| [#123](https://github.com/ProGraMajster/ModernTubeDownloader/issues/123) | PWA | Mobile views, paging, accessibility, notifications | partial | #120, #121 | Headless Chrome 320–430 CSS px | Physical layouts, accessibility and grants |
| [#82](https://github.com/ProGraMajster/ModernTubeDownloader/issues/82) | Windows | Persistent thumbnail budgets, privacy, ownership | partial | #109 | [Retention](THUMBNAIL-RETENTION.md), 3U.1, d9ddb87, cache1 | Verify native DPI, accessibility and field performance |
| [#103](https://github.com/ProGraMajster/ModernTubeDownloader/issues/103) | Windows | Diagnostics, timing, retention, support bundle | partial | #109, #111 | 1.4.1 diagnostics | Add correlation and measure redaction and overhead |
| [#126](https://github.com/ProGraMajster/ModernTubeDownloader/issues/126) | Windows | Disk inventory, dry run, leases, revalidation | partial | #82, #109 | d9ddb87, cache1 thumbnail inventory, stale and locked files | Map owners and qualify remaining stores before deletion |
| [#127](https://github.com/ProGraMajster/ModernTubeDownloader/issues/127) | Windows | Portable manifest, quiescence, restore, rollback | not started | #109 | Architecture audit | Define verified snapshot and transaction recovery |
| [#19](https://github.com/ProGraMajster/ModernTubeDownloader/issues/19) | Windows | Opt-in watch, bounded polling, approved scope | not started | #109, #111, #114 | 3H selection | Add durable discovery and notify-only default |
| [#128](https://github.com/ProGraMajster/ModernTubeDownloader/issues/128) | Windows | Reconcile saved lists, missing media, retry | not started | #19, #114 | #66 baseline | Match History and approve selective admission |
| [#129](https://github.com/ProGraMajster/ModernTubeDownloader/issues/129) | Windows/PWA | Migration, rollback, security, UI, performance, packages | in progress | #19, #82, #103, #109, #110, #111, #112, #113, #114, #115, #116, #117, #118, #119, #120, #121, #122, #123, #126, #127, #128 | c0a0631 publication scan, 6657588 test accounting | Resolve historical profile paths with owner, run candidate gates after implementation |
| [#130](https://github.com/ProGraMajster/ModernTubeDownloader/issues/130) | Core | Portable targets, resolver, identity, recovery | partial | #109, #110 | 2A, 2B, Alpha C | Check contracts and reference closure across hosts |
| [#124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124) | Android | Dual-mode ADR, standalone feasibility | partial | #109, #110 | 2C, Alpha B | Review Remote architecture after trust contract |
| [#131](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131) | Android | Packaged Python, yt-dlp, FFmpeg, JS, ABI | partial | #110 | 2C.2, Alpha B/C | Verify licenses, ARM64 and actual page sizes |
| [#132](https://github.com/ProGraMajster/ModernTubeDownloader/issues/132) | Android | Worker, scheduler, storage, recovery | partial | #130, #131 | Alpha C | Alpha D background, History, presets and SAF |
| [#133](https://github.com/ProGraMajster/ModernTubeDownloader/issues/133) | Android | Native Local UI, target choice, accessibility | partial | #132 | Alpha C | Complete Local flows and device UX |
| [#125](https://github.com/ProGraMajster/ModernTubeDownloader/issues/125) | Android | Paired PC client and independent Local jobs | not started | #120, #121, #124 | Alpha E | Use trusted API with scoped identity and retries |
| [#134](https://github.com/ProGraMajster/ModernTubeDownloader/issues/134) | Android | Signed APK/AAB, physical qualification | partial | #125, #133 | Alpha C emulator | Alpha F physical tests with separate authorization |
| #8, #9, #23, #78, #79, #98 | Windows | Framework, startup, memory, updater, physical QA, Batch warnings | partial | #109 | 1.4.1 stabilization | Reproduce and qualify on isolated profiles, retain field gaps |
| #11, #12, #13, #17, #63, #66 | Windows/Remote | Presets, relink, FFprobe, mobile controls, cleanup, missing media | partial | #109 | Closed baseline issues | Repeat affected regressions |
| Goal §4.A | Windows | 3W and 12 sequences of 3U.1 with decoded A/V | qualified in lab | #117, #118 | [3U.1](STAGE-3U1-QUALIFICATION.md) c897a87, [3W](STAGE-3W-QUALIFICATION.md) 46ced84 | Repeat affected lanes at candidate |
| Goal §4.B | Windows | 12 credential and certificate groups, consent, redaction | in progress | #117 | [One-shot checks](STAGE-3X-AUTH-CHANNELS.md) a0c51d4, bf61d3b | Resolve four provider groups and remaining lifecycle and exposure gaps |
| Goal §6 | Windows/PWA/Android | Voluntary support link, explicit activation, failure and copy | partial | — | [Support](SUPPORT-DEVELOPMENT.md) 23cda29 | Physical, installed and Android gates |
| Goal §7 | Windows | Reproduce and report confirmed MFN 1.12.1 defects | in progress | #8 | [MFN #864](https://github.com/ProGraMajster/ModernFormsNext/issues/864) | Nested levels and hit tests passed in TestHost, verify rendered desktop |
| Goal §8 | Windows/PWA | Release notes, manifests, hashes, isolated updater, Orionis scope | not started | #129 | Local packaging scripts | Verify distribution contract and prepare unsigned candidate |

## Resume

Start with the [release decision and ordered next steps](1.5.0-RELEASE-READINESS.md).
The latest application revision is `d9ddb87`. Changes through `197a503` also
remove local account paths from three working reports. Their historical copies
remain flagged by the publication scan. Do not rewrite history or waive the scan.
The two failures in progress3 below were corrected in `bea6eec` and passed
in trust4 and progress4. No owner deferrals were assumed.

### Latest checkpoint on 2026-12-24

Tests through `f65f396` are local. At `6657588`, Debug had 2,619 passed and
76 skipped. Release had 2,618 passed, 76 skipped and a PNG cleanup failure.
Both Core runs passed 31/31. The updated 3G Release group passed 20/20 and
the PNG case passed five more times. See [the corrected results](1.5.0-RELEASE-READINESS.md#corrected-windows-counts).
The prior four unconfigured cases must not be credited as successes.

The initial available balance was about 2,411 credits. With about 500 left,
preserve the approximately 20% reserve for stabilization, qualification and
packages. Do not start a large new feature on that reserve. Recheck the
balance, Goal readback, `git status --short --branch` and local log on resume.
Next, review the eight historical paths in `public-post.log` without rewriting
history, then start #103 and the remaining #126 owners before #127, #19 and #128.
For broad reruns restore each configuration separately, use an isolated Debug
output while NativeHost is active and split by `FullyQualifiedName~ExperiencePresentationTests`
and its complement. Set only `MTD_PWA_BROWSER`, `MTD_STAGE3I_FFMPEG` and
`MTD_STAGE3I_FFPROBE` to verified local executables for the latter. The
3W AppContainer was retired. Retain the Q1 evidence and use a new root.

### Earlier Windows integration on 2026-12-24

All changes remain local. The PWA and credential checkpoints are `02dceed` and
`a0c51d4`. Work on #121 is next. Trackers and test reports use the evidence
root below. The uncommitted trees used in the experiments are identified by
build CSV hashes, since their source revisions preceded the local commits.

- `progress1` was interrupted after three minutes without new test results.
  Windows reported 2,433 passed, 26 failed and 58 skipped. A running Expert
  window test was listed on exit. This alone did not identify a cause.
  Core had 30 passed and one missing BCL reference allowance. Core repeated
  successfully with 31/31. Preserve the blame sequence and TRX.
- `f62a226` and `9b55ddb` cover probe fixtures, scroll restoration, portable
  reference checks, thumbnail initialization and layouts. `fix1` passed 56/57.
  The remaining Organizer failure reproduced in `fix2` (18/19) because the
  sanitized JSON omitted the input address. `daa9cc7` binds it to the list job
  using the publication journal. `fix3` passed 100/101 including the Expert
  window. The new digest check compared different hexadecimal cases.
  `fix4` passed all 10 with normalized casing, same-length sidecar tampering,
  three Batch formats, real Kestrel and the isolated Chrome worker.
- `progress3` split Windows into non-overlapping filters. The two TRX files
  contain 2,645 distinct test IDs with zero duplicates. 2,570 passed, 73
  skipped and two failed. Investigate `BatchReportsExpectedToolFailuresAndCorrelatesUnexpectedMetadataErrors`
  and `AdvancedMediaEditorValidatesAndAppliesAnOrderedNativeSort` before the next
  regression. The Experience split finished 263 passed and 51 skipped.
  Core passed all 31. Node `node-pwa2.log` passed 58/58, plus the separate
  320–430 CSS pixel keyboard, reconnect, priority and support test.
- Native task owners handled disjoint files. Support updated the probe
  fixture and scroll assertions. Thumbnails corrected both views. Remote
  prepared the static shell and worker. The coordinator reviewed the diffs,
  wired the application, added negative and browser cases and ran the builds.
  Prior results are separate runs and do not establish candidate readiness.

Use the existing `work/1.5.0` checkout. Keep the two pre-existing untracked documents, 3F.5 copies and previous labs. Local master and the release tag resolve to `adb46a5`. Remote master is `70dc229` with funding metadata. Check `git status --short --branch` before each checkpoint. Follow [risk register](RISK-REGISTER.md) stop criteria. No publication or MTD issue changes.

3W evidence is under `%TEMP%/MTD-1.5.0-Stage3W-Q1`. Baseline 47 passed. Both binaries completed the source, redirected and private console probes. The 12 network lanes passed with 20 decoded jobs. Preserve the logs and profiles. Check the w06, w12, v06 and v12 TRX files and server stop markers before a rerun. See [3W qualification](STAGE-3W-QUALIFICATION.md) for mixed-script, timeout and Expert regression evidence. [Local AI review](LOCAL-AI-REVIEW.md)

The local Codex app-server initially returned a null goal. After setting the requested objective for this conversation via thread/goal/set, a new thread/goal/get and a read-only status check returned active. The counters were still zero at readback. Keep the durable tracker as the resumption point. No owner deferrals or release authorization recorded.
