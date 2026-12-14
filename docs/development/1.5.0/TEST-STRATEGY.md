# ModernTubeDownloader 1.5.0 test strategy

Use developer-owned disposable data with explicit profile, tool, work and output paths. Record application commit, tool version/hash, catalog ID, Windows build, profile fixture, framework, display scale and observed results. Separate automated evidence, native Windows observations and physical device qualification.

## Stage 1 baseline

Run the following focused Debug filter against an extracted `v1.4.1` source snapshot outside the production checkout and user profile.

```powershell
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Debug --filter 'FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~ProcessOutputRetentionTests|FullyQualifiedName~HistoryRecoveryTests|FullyQualifiedName~LargeHistoryPerformanceTests|FullyQualifiedName~HistoryPagingIntegrationTests|FullyQualifiedName~WebRemoteSecurityTests|FullyQualifiedName~BatchRecoveryTests|FullyQualifiedName~OrganizerPathRegressionTests' --logger 'trx;LogFileName=stage1-baseline.trx'
```

The focused run completed 172/172 with zero failures and zero skips. The assertions include culture-aware search at 10,000 and 50,003 synthetic History rows, thumbnail memory bounds, malformed and retained process output, recovery and Remote policy. The runner reported 16 seconds for the test phase and 48.3 seconds including restore/build/test. The prior 1.4.1 release engineering reports retain separate native and performance measurements. [Stage 1 report](STAGE-1-REPORT.md) · [1.4.1 final stabilization](../1.4.1/MODERNTUBEDOWNLOADER-1.4.1-FINAL-STABILIZATION-REPORT.md)

The Batch recovery tests are part of `BatchImportTests` and `BatchDashboardPresentationTests`. The follow-up filter matched the recovery method names and also covered LIVE identity, History dashboard and Remote pairing. It completed 47/47 in a six-second test phase.

```powershell
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Debug --no-build --no-restore --filter 'FullyQualifiedName~BatchRecovery|FullyQualifiedName~LiveIdentityRecoveryTests|FullyQualifiedName~HistoryDashboardPresentationTests|FullyQualifiedName~WebRemotePairingTests' --logger 'trx;LogFileName=stage1-workflow-baseline.trx'
```

## Stage 2B focused gates

Run the portable contract tests and the scoped Windows tests with a temporary profile. Include queue persistence and retry, Settings and preset migration, Batch/Remote admission, History and LIVE recovery, Organizer integration, authentication redaction, process retention and FakeTool argv comparison. Use the filtered suites and receipts in the [Stage 2B report](STAGE-2B-REPORT.md#validation). The real fixture has a separate opt-in category so a routine test run needs no real executables.

For the real qualification set `MTD_STAGE2B_EVIDENCE` to an isolated evidence directory and `MTD_STAGE2B_YTDLP`, `MTD_STAGE2B_FFMPEG`, `MTD_STAGE2B_FFPROBE` and `MTD_STAGE2B_DENO` to the verified executables. The Stage 2B baseline prepended FFmpeg to the test PATH. On the Stage 3A branch the VOD runner supplies its leased installation to each child, so keep the test PATH free of FFmpeg to detect environmental dependencies. Use a short generated fixture on loopback. Keep the TRX, actual media results, FFprobe output and tool hashes outside the repository. Run:

```powershell
dotnet test ModernTubeDownloader.Core.Tests -c Release -m:1 /p:UseSharedCompilation=false
dotnet test ModernTubeDownloader.Tests -c Release -m:1 /p:UseSharedCompilation=false --filter 'Fixture=Stage2BRealMedia'
```

The opt-in test asserts actual output containers, audio/video streams, expected subtitle stream codecs and sidecar behavior. A run without the evidence setting yields no real-media qualification.

## Stage 2C.1 physical gates

Check the original ARM64 APK's digest, signing certificate, manifest and native layout before installing it on the explicitly confirmed USB device. Use the same APK for baseline execution. Keep physical ARM64, x86_64 emulator, translated ARM64 and actual 16 KiB results distinct. Physical startup requires `RUNTIME_READY`, a matched ABI and versions, and the actual OS page size. A later candidate needs its own digest and evidence. [Device qualification](ANDROID-PHYSICAL-DEVICE-QUALIFICATION.md) · [ARM64 diagnostics](ANDROID-ARM64-DIAGNOSTICS.md)

Run the bundled fixture with both Wi-Fi and mobile data off on the handset. After restoration, run TLS verification and the direct HTTPS MDN MP4/M4A tests with the desktop downloader unavailable. For a live authorized YouTube case, require positive solver evidence for the same operation as extraction, along with format and FFprobe observations. Record cancellation and lifecycle only when the intended phase and resulting process/artifact state are observable. [Regression matrix](ANDROID-RUNTIME-REGRESSION-REPORT.md)

## Stage 3A focused gates

Stage 3A uses focused resolver, runtime, persistence and host workflow tests, plus an opt-in real-media queue slice. Run `Fixture=Stage3ARealMedia` together with `Fixture=Stage2BRealMedia` using verified tool paths and a fixture test PATH with no global FFmpeg. Separate snapshot/argv correctness from verified resolution, frame rate, stream essence, codec, container, alternate audio and subtitle output. When using `--artifacts-path`, check that the test directory holds the FakeTool from that build; the legacy test copy target can otherwise select a stale repository `bin` copy. [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)

## Stage 3B focused gates

Retain the Stage 2B and Stage 3A opt-in fixtures with the exact yt-dlp fingerprint, absolute tool paths and no global FFmpeg on PATH. The current real-media fixture also probes recode, audio transcodes, cover art, tags, chapters, removals and typed sidecars. Keep the current FakeTool next to the test assembly and verify its help or digest after each rebuild. Use the organizer and publication fixtures for Windows names, recovery and canonical references. Record removable or secondary-volume cases separately. Validate the public coverage join with `Update-YtDlpOptionProgress.py --check`. [Stage 3B qualification](STAGE-3B-QUALIFICATION.md)

## Capability matrix test cards

Stage 3C records scope-specific evidence for exact runtime selection, ordered playlist admission, publication recovery, native HTTP errors and continuation, and local profiles. Record real executable, real bytes, FakeTool, negative fixture, and partial grammar independently. Keep the 17 unavailable routes distinct from work awaiting implementation. The remaining transport cases, native UI automation and storage injection are listed with the detailed results. [Stage 3C qualification](STAGE-3C-QUALIFICATION.md)

Stage 3D adds exact-runtime Expert argv and cancellation, FFprobe ordered-stream and encoded-essence checks, localized headless option navigation at two scales and origin-change recovery across durable queue state. Use isolated roots for all fixtures. A rendered UI host and a physical native session are separate evidence. [Stage 3D qualification](STAGE-3D-QUALIFICATION.md)

Stage 3E adds signed-manifest recovery and withdrawal tests with ephemeral keys, HTTP range and durable prefix verification, controlled faults after journal publication, snapshot readback, and Expert review and execution with two exact runtimes. Count HTTP requests separately from elapsed time for one and many formats. Record a live JavaScript solve only when there is positive evidence from the selected provider. Use the Android Alpha host and package gates independently. [Stage 3E qualification](STAGE-3E-QUALIFICATION.md) · [Android Alpha gates](ANDROID-MODERNFORMSNEXT-ALPHA-ROADMAP.md)

Each public group inherits its referenced card. Run its alias, arity, value grammar and default/override tests first, then test the outcome expected by its route. VOD and metadata builders can use `ModernTubeDownloader.FakeTool` for argv/output confirmation. Real fixtures verify streams, files and native status where behavior depends on upstream execution.

| Card | Focused coverage and acceptance |
| --- | --- |
| A1 | Fake argv and result-contract tests for single metadata, playlist, bounded preview, subtitle-only, VOD and LIVE. Fixture coverage for repeat order, negation, missing values, tool version, Unicode, argument boundaries, invalid option contexts, secret-safe errors, file marker, structured output and cancellation. |
| B1 | Fake releases, checksums and tool validators for active/staged/custom binaries, checksum mismatch, Deno missing/old, FFmpeg/FFprobe capability, activation after lease drain, and current vs approved catalog. Verify exact version/digest in diagnostics. |
| B2 | Supported Sources reads paired native lists with timeout and cancellation. Verify cold/hit/reload under tool replacement and advertised vs actual source capability. |
| LIV1 | Deterministic clock and fake extractor for due time, waiting, expiry, cancellation and VOD/LIVE independence. Use short local capture/interrupt with verified previous-part preservation and new part after reconnect. |
| L1 | Local utilities only. Validate exit, output mode/encoding, large output cap and cancellation. Verify utility results leave queue, LIVE and History bytes unchanged. |
| L2 | Parse approved config/alias/preset effects with inert inputs, ordered resets and nested includes. Review explicit local path ownership and result destination; verify no hidden credentials or unintended writes. |
| L3 | Deny unavailable options and disallowed context before process start. Assert no raw argument fields on Remote/extension, no privilege escalation or implicit credentials, cleanup on cancel and no secret-bearing logs. |
| S1 | Bounded playlist/import preview, order/ranges, skip/break, consent, unknown IDs, duplicate events and stable admission after restart. |
| S2 | Known and unknown size/age/dates, inclusive filter boundaries, ordered terms, canceled preview and mutually exclusive combinations. |
| S3 | Archive scope, verified success-only writes, recovery, failed/canceled admission and concurrent update. Test explicit local force-write independently. |
| D1 | Validate retry counts, clocks and budgets. Measure per-process rate semantics with a local HTTP server. Cover stalled/canceled transfer, queue limits, fragment retries and negative values. |
| D2 | Local HTTP/HLS/DASH with discontinuities, missing fragments and interrupted partials. Check workspace paths/cleanup, FFmpeg lease and cancellation. Use independently owned temporary outputs. |
| F1 | Small synthetic media with multiple formats, language/codec/HDR/FPS choices and range cuts. Compare effective argv, actual FFprobe streams and duration, optional container/selection constraints. |
| F2 | Verify remux vs transcode, audio-only encoders, chapters/artwork/subtitles, metadata transformations, multiple results and retention of original after failure. Assert actual outputs, hashes where meaningful and tool lease coverage. |
| F3 | Mock SponsorBlock API/categories, deterministic ranges and disabled state, partial matches, unavailable service and redaction. Probe real media output from permitted controlled inputs. |
| O1 | Windows reserved names, Unicode, long paths, absolute templates, collision/reparse points, stage/final destination validation, atomic commit and failure recovery. Preserve unrelated files on cancel or rollback. |
| O2 | Language/format selection, native/managed sidecar outputs, bounded and sanitized metadata/image files, explicit count and ownership of outputs. Exercise unsupported platform behavior without upgrading it to a support claim. |
| N1 | Local proxy/server and fake extractor runtime for routing, IP family, optional dependencies, no trust downgrade, unsupported targets, bounded attempts and cancellation. Validate permitted real source cases separately. |
| N2 | Consent, expiry, revocation, missing/locked browser data and credentials. Synthetic secret canaries in nested metadata, signed URLs and errors; verify app output, backup, diagnostics and Remote never persist them outside their owner. |

## Development gates by workflow

| Work | Existing focused suites or fixture owners | Add for the new contract |
| --- | --- | --- |
| #109/#111 shared preparation and lifecycle | `WorkflowIntegrationTests`, queue admission/safety, named presets, `BatchImportTests`, `LiveSubsystemTests`, `ProcessOutputRetentionTests`, `ExpertArgumentSecurityTests` | Same typed request in both shells, Batch and Remote; frozen intent on retry; localized rejection; no duplicate admission; mutation blocked after load failure. Check view disposal while metadata, thumbnail and source refresh tasks are active. |
| #110/#119 catalog | Capture exact exe/help and parser, validate reviewed rows, compare to prior catalog JSON | One route per public identity, displayed aliases plus hidden extra alias accounting, hidden/deprecated classification, version/hash, changed grammar, negative fixtures and no generation of runtime policy on mismatch. Distinguish algorithm tests from native functional coverage. |
| #112 UI | Presentation tests and focused native smoke | Scope and preset apply confirmation, keyboard/focus, dark/light, PL/EN and fallback, 100/225% DPI, 200% text, missing editable features and bounded rendering. |
| #120–#123 Remote and PWA | `WebRemoteIntegrationTests`, `WebRemoteSecurityTests`, `WebRemotePairingTests`, existing JS tests | Typed contract, compatibility, bounded paging and reconnect/replay; security policy and fail-closed certificate rotation. Inspect installed cache/storage, offline/revoked flow and physical mobile trust. |
| #130 Core | Existing Windows queue/recovery/format/preset/History tests plus common target | Dependency boundary and reference closure; golden JSON/API snapshots; deterministic target-aware admission, state transitions and recovery across fake and native adapters. |
| #124/#131–#133 Android Local | Shared contract tests, packaged-runtime probe and physical arm64 handset once authorized | PC unavailable throughout clean install and usage. Analyze/download/probe authorized media, exercise JS/merge/subtitles, check background lifecycle, URI publication and recovery. |
| #125 Android Remote | Fake host contract and physical handset after native API/TLS design | Trusted pairing/revocation, permissions, rotation and ambiguous reconnect. Check independent Local state, target visibility and no duplicated admission. |
| #82/#126/#127/#128 storage | `HistoryRecoveryTests`, `BatchRecoveryTests`, Organizer recovery suites, `ToolManagerTests`, `StorageSafetyTests` | Versioned profile roundtrip, untouched originals, write-denied/full disk, watch/queue identity, staged restore crash points, dry-run vs actual reclaim and protection for active leases. |
| #103 diagnostics | Structured events, retention, support bundle and process metrics tests | Correlated operation IDs, stable category/route status, bounded redaction in every sink, low-verbosity coverage, and paired snapshots under identical fixture/load conditions. |

## Desktop/PWA release gate (#129)

Run complete Debug/Release and JavaScript suites once the release candidate is stable. Verify self-contained package, immutable source/asset stamps, hashes, native logging and update rollback. Upgrade isolated 1.4.1 installations through the packaged updater, cover interrupted and locked storage, and verify pending LIVE/Batch/Organizer work after reopen. Measure cold/warm startup, History load/search/append, thumbnails, dispatcher delay and Remote mobile overhead against the v1.4.1 fixture. Report per-operation latency, allocations, private bytes, handles and disk independently. Establish thresholds from repeatable baselines before enforcing a regression gate.

Record real Windows taskbar and mixed-DPI results, browser/extension cookie sync, target LAN certificate trust and PWA installed mode. Use the existing release qualification evidence and pending [v1.4.1 user scenarios](../1.4.1/USER-TESTING.pl.md). Leave unqualified environments visible and keep issue closure tied to acceptance evidence. [Risk register](RISK-REGISTER.md) · [Release issue #129](https://github.com/ProGraMajster/ModernTubeDownloader/issues/129)

## Independent Android release gate (#134)

- **Core and targets.** Run the same pure rules on the portable test target and through Windows and Android adapters. Compare results with platform-specific capability overlays. Fault-inject disconnect/revoke during Remote admission and overlap job IDs on both targets. Check explicit target choice, safe retries and absence of duplicate or rerouted jobs.
- **Clean and upgrade package.** Verify signing, APK/AAB contents, supported ABI/API, all native dependencies including 4 KB/16 KB compatibility, package sizes and component manifests. Validate clean install, signed update and supported recovery from interrupted work. An emulator supplements the physical arm64 matrix.
- **Local physical proof.** Keep the PC unavailable. Analyze an authorized source, inspect formats, download video and audio, exercise a supported JS-dependent source path, merge/remux or extract, save selected subtitles and verify streams with the bundled FFprobe. Confirm Local History across a new process and open/share the final URI.
- **OS and storage faults.** Check screen-off, Activity recreation, background restrictions, foreground text/actions, metered and network changes, OS/system cancellation, force-stop and explicit restart. Inject revoked URI grant, full storage, absent SD and kill between publication and History commit. Preserve partial/verified output and job identity; distinguish interrupted, pending publication and completed states.
- **Remote and UX.** Verify TLS trust and host identity, revoke/rotate, PC unavailable while phone transfer continues, inbound share, PL/EN and fallback, accessibility/TalkBack, rotation, scaling and notifications. Keep the same Android app with separately owned Local data and PC records.

Record measured runtime identity, option routes, devices, interruption outcomes, unresolved workflow limits and an explicit mobile release decision without making Android a desktop publication prerequisite. [Android platform assessment](ANDROID-PLATFORM-ASSESSMENT.md) · [Mobile release issue #134](https://github.com/ProGraMajster/ModernTubeDownloader/issues/134)
