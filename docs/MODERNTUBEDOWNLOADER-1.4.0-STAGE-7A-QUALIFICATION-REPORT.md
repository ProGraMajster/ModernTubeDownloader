# ModernTubeDownloader 1.4.0 — Stage 7A qualification report

**Verdict: MANUAL QUALIFICATION REQUIRED**

**Qualification date: 2026-12-05**

The Release candidate passed package validation, four archived updater migrations, a private follow-up update and short real-tool LIVE qualification. The empty History and LIVE smoke discrepancies were traced to the qualification tools. The remaining release gates require a prepared Windows session, clean system images, authorized provider media, isolated volumes and a physical phone. The original Stage 3 soak remains FAIL.

## Repository, package and evidence

| Item | Exact identity |
| --- | --- |
| Candidate source | `2b7c8fda72e436ca31009f6c87e0b13787dd245c`, tree `5bfcafdf37bed3ec86bf0706d1b1c6b7c12a4fdb` |
| Integration | `work/issue-8-modernformsnext-1.12.0`, [draft PR #21](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21) targeting `master`. Qualification documentation and test harness edits are in the local `work/1.4-stage-7a` checkout. |
| Public baseline | [v1.3.2](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.2), `6d4dc520c0936ec83da523fc7971338fc53b086b` |
| Private candidate | `ModernTubeDownloader-1.4.0-dev.1-win-x64.zip`, 154,168,518 B, 823 files |
| Candidate SHA-256 | `792ea8e87f4453ab869bc0c15e4fc1932c0c273cd920b3c77262b0ff4f0ee2fe` |
| Build | SDK 11.0.100, C# 15, Release, Windows x64, self-contained, multi-file, untrimmed, ReadyToRun disabled. Built with `Build-Release.ps1 -DevelopmentPackage`. |
| Runtime | .NET 11.0.0, CoreCLR and hostpolicy commit `297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f`. ASP.NET Core 11.0.0 in the GUI distribution. |
| Dependency versions | ModernFormsNext 1.12.1, SkiaSharp and Win32 native assets 3.119.2, SkiaSharp.HarfBuzz 2.88.7, HarfBuzzSharp and Win32 native assets 7.3.0.1, Windows App SDK Foundation 2.3.12 and Interactive Experiences 2.1.9 projections. |
| Private alternate target | `1.4.0-dev.2`, 154,168,856 B, SHA-256 `0831acf6a8bd03899000fcd96e9f00810a023092965fe9a8ada559a8303fab2e`. Built from an isolated archive of the same source with the real MSBuild product and informational version properties set to `dev.2`. |
| Exact-source CI | PASS. Debug 1,818/1,818, Release 1,818/1,818, JavaScript 97/97, Windows x64 package validation. [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47534138518) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47534142910) |
| Focused Release | PASS, 359 distinct cases across overlapping runs of 305, 48, 13 and the exact #4 second-check regression. Zero failures or skips in those runs. The follow-up filter attempt with zero discovered cases was excluded from the count. |

Evidence filenames in this document are relative to the local ignored `artifacts/stage-7a/` directory, unless stated otherwise. The candidate manifest stores each delivered path, size and SHA-256 in `candidate-2b7c8fd/qualification-manifest.json`. Build output, TRX files, raw attempts, tool hashes and isolated test results remain local. The exact-source CI runs cover the unchanged product and package configuration. The Stage 7A changes to documentation and two external qualification tools fall outside the application build inputs.

**Environment P** is the physical Windows 11 Home build 26300 development machine, Intel Core i9-14900K, filtered user token and several installed global .NET versions. It belongs to an Administrators group whose SID was deny-only in the token. GUI processes ran on uniquely named inactive Win32 desktops with owned process trees. The input desktop was `Default` before and after each run. **Environment H** uses the same machine for Release services, ModernForms TestHost, Chromium headless and background tool processes. A powered-off VirtualBox Windows 11 24H2 lab VM was found. Guest access and a dedicated test session remain unconfirmed. Phone, isolated physical volumes, x86-64-v2-only CPU and clean Windows images were unavailable for automatic qualification.

## 7A.1 — Package, runtime and migration

### Runtime and Windows evidence

| Status | Configuration and method | Evidence and remaining scope |
| --- | --- | --- |
| PASS | P, several globally installed .NET versions, empty process-local `DOTNET_ROOT` and refused HTTP proxy. Started GUI, NativeHost with stdin, real updater with parent gate, separate installer observer and authenticated-mode loopback ASP.NET Core. | `runtime-process-only/runtime-evidence.json`. All four process roles loaded .NET 11 CoreCLR and hostpolicy from their package or byte-identical copied runner directories. `/api/auth-mode` returned HTTP 200. NativeHost exited on stdin EOF. |
| PARTIAL | P, native installer with synthetic frames. Captured the actual candidate installer window on an inactive desktop by owned HWND. | `installer-owned-hwnd-retry/`, eight native PNGs including wait, replace, rollback, restart, success, failure and restored. Replacement reads 3/8 and 37%. The Close caption follows Windows locale by design. The capture attempt stopped at the later Recovery Required frame. Full native visibility/UIA script retained its original FAIL at the main-window witness. |
| PARTIAL | P, simulated unavailable HTTP proxy during candidate startup and migration. | Startup evidence and successful loopback. Physically offline boot, first-time tool setup offline and restored connectivity still need a disconnected guest. |
| MANUAL REQUIRED | Clean Windows with zero modern .NET, only .NET 10, or only .NET 11. Genuine non-administrator account. | Use separate guest images and the same ZIP. The filtered administrator token and process-local runtime settings cover different conditions. |
| MANUAL REQUIRED | Windows 11 22631. | Historical compatibility trial. Windows 11 23H2 reached end of servicing for Enterprise and Education on November 10, 2026, following Home and Pro in 2025. Product behavior on 22631 awaits execution. |
| MANUAL REQUIRED | Windows 10 Enterprise LTSC 2019 17763 and supported Windows 11 reference 26100 in a serviced edition. | Microsoft's .NET matrix includes Windows 10 1809 Enterprise. The application declares 17763 via `SupportedOSPlatformVersion`. Windows App SDK lists 17763 as a technical minimum. Application support requires testing the selected OS edition, patch level, native rendering and optional notification path. |
| MANUAL REQUIRED | x86-64-v2 CPU without v3. | .NET 11 requires x86-64-v2. Capture actual CPU flags, GUI render, NativeHost and updater. Independently validate the native libraries and selected tool binaries. |
| PARTIAL | Skia and HarfBuzz rendering on P, supported Windows reference and optional Windows App Runtime variants. | Packaged startup and multilingual TestHost fixtures passed. Native text and notifications with and without Windows App Runtime on the declared floor remain open. |
| PASS | Runtime servicing review on 2026-12-05. | Microsoft metadata lists .NET 11.0.0 as the latest runtime and 11.0.100 as the latest SDK in the 11.0 channel. Repeat the check against the eventual public artifact. |

[.NET release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json) · [.NET 11 Windows matrix](https://github.com/dotnet/core/blob/main/release-notes/11.0/supported-os.md#windows) · [Windows 11 23H2 servicing](https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-23h2) · [LTSC 2019 lifecycle](https://learn.microsoft.com/en-us/lifecycle/products/windows-10-enterprise-ltsc-2019) · [CPU requirements](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements) · [Windows App SDK versioning](https://learn.microsoft.com/en-us/windows/apps/get-started/versioning-overview)

### Archived updater and real restart

All rows used P, separate extracted ZIP installations, synthetic profiles, the archived worker's normal request file, verified full ZIP checksums, and a real process restart. The restart reached its application startup terminal with local .NET 11. The verification covered unchanged old-only binaries and a user-owned file in the install directory. It compared queue, History, an empty Auth cookie sentinel, a Batch JSON sentinel and an opaque preset-shaped user file byte-for-byte. The language, pause setting and update opt-out were validated semantically. Imported authentication and preset schema acceptance, exercising an actual earlier Batch session and completing the setup/update prompts require the manual journey. The public release feed applies stable-only policy.

| Source ZIP | Source SHA-256 | Target | Process and fixture result |
| --- | --- | --- | --- |
| [v1.2.1](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.2.1) | `705f48799797ce3d15ad0eba9eff20587971daabe4b79b15299bd17d3cd62cbb` | `dev.1` | PASS |
| [v1.3.0](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.0) | `bf323df6514b64539fc295cf5ed4e6bfc814c82bb367b9e327ee80e6e075862a` | `dev.1` | PASS |
| [v1.3.1](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.1) | `8901835fb0c8168ed72dba92b8f248f7a86e2d088bb5581d859a2eb9ff2e1a00` | `dev.1` | PASS |
| [v1.3.2](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.2) | `8e93dcbf96325618f5e8e16b2cb9d295b28b97c9f1b14378ab0e695c3a8dbbd2` | `dev.1` | PASS |
| Private candidate | Candidate hash above | `dev.2` | PASS, actual private binaries and matching target product version |

Evidence is `official/official-assets.json`, `migration-summary.json`, each `migration-from-*/result.json` and `issue-4-second-check.trx`. All 823 candidate paths matched the expected content hashes after each of the four official upgrades in `migration-installed-sha256.json`. #4 is eligible for owner review based on the deterministic regression and the exact-source hosted runs. The native second offer after a restarted installation remains a separate journey.

| Status | Scenario | Evidence and remaining scope |
| --- | --- | --- |
| PASS | P, candidate worker commit and bad SHA-256. Interrupted observer and interrupted waiting worker. | `runtime-process-only/`. Valid transaction committed after parent exit, bad digest preserved original and user files, terminated observer did not stop the installation, a killed waiting worker produced no false terminal result. |
| PARTIAL | P/H, rollback and update options. | Focused Release covered version mismatch, policy, startup choices, controlled access/share failures and restoration paths. Pending interactive now/later/skip, update on close, real disk-full and denied writes inside a disposable install, interruption during replacement and a subsequent exact-package restart/rollback check. |
| BLOCKED | Original intermittent updater journal replacement access denial, #23. | Archived updates on P succeeded. The original handle owner and trigger remain unknown. Controlled recovery evidence and the original incident stay separate. |

For a damaged v1.3.1 updater, exit the application, back up the profile and retain the original installation. Verify the complete approved ZIP and extract it to a new writable directory. Launch it with the copied profile, check preserved data, then repair optional registration if the path changed. Preserve failed installer journals until reviewed. [Update guide](../UPDATES.md)

## 7A.2 — Real tools, media and data integrity

Use environment H for the upstream binaries and service tests and P for packaged LIVE. Original generated audiovisual and subtitle fixtures avoid third-party credentials and permit exact file hashes. Upstream asset SHA-256 and sizes were matched to GitHub metadata before use. Versions were yt-dlp 2026.11.23, FFmpeg and FFprobe N-129528-gc707d0ca31, and Deno 2.9.8. [yt-dlp release](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.11.23) · [FFmpeg build](https://github.com/yt-dlp/FFmpeg-Builds/releases/tag/autobuild-2026-12-04-22-07) · [Deno release](https://github.com/denoland/deno/releases/tag/v2.9.8)

| Status | Scenario | Evidence and remaining scope |
| --- | --- | --- |
| PASS | H, real yt-dlp downloads an owned loopback MP4, with info JSON and exact source/output SHA-256. Deno executes a small JS check. FFmpeg verifies audio extraction, scaled range to MKV with subtitles, metadata and thumbnail output. | `real-media/` retains generated files, FFprobe track/format reports, versions, original media and yt-dlp output. This row details CLI media processing. |
| PASS | P, the packaged VOD worker starts from a seeded synthetic queue item and real owned HLS. | `real-media/packaged-vod.json`. Completed with one persisted History entry and an FFprobe-verified 16.02 s MKV, 3,799,693 B, video and audio. Provider/GUI admission remains independent. |
| PASS | P, packaged LIVE against original rolling HLS with an explicit 640×360 variant. Stop and save via the normal loopback endpoint. | `real-media/live-stop.json`. Completed with one History part and an MKV with audio and video. FFprobe and FFmpeg decode succeeded. Recorded 11.68 s, 2,750,911 B. |
| PASS | P, packaged LIVE while terminating its owned yt-dlp child once, retries disabled. | `real-media/live-interrupted.json`. Partial, one preserved History part, audio and video verified, 11.56 s, 2,751,918 B. No LIVE job leaked into the normal queue store. |
| PASS | P, packaged LIVE while terminating its owned yt-dlp child once, retry enabled. | `real-media/live-retry.json`. Recording resumed and then stopped with Completed and two distinct History parts. Both files passed FFprobe and FFmpeg decode. The second part is 11.68 s and 2,750,911 B. |
| MANUAL REQUIRED | Provider end-to-end single VOD, short playlist, Shorts, representative sources, native option mapping, actual VOD pause/retry/resume and network-loss recovery of LIVE. | Use owner-authorized fixtures. Controlled downloader termination and owned HLS establish narrower behavior. Long real LIVE/FFmpeg needs a dedicated Windows session. |
| PASS | H, managed tool retention with three genuine upstream FFmpeg pairs, verified yt-dlp and Deno, real-time VOD decoding and FFmpeg live-generated input under canonical `ToolUsageLease`. | `real-tool-retention.json`. Pending pair held until release, previous verified pair, custom tool and unknown folder retained. Exclusive file lock prevented cleanup with zero bytes removed. Retry removed 533,352,025 logical B. C: free space increased 533,454,848 B during the retry interval, a host-volume observation subject to other activity. |
| PARTIAL | #63 complete application Settings and active provider workload. | Verify retention via both native shells while real provider downloads remain active. Stage 6B correctly retained nine historical folders with unverified provenance. The reporter's disk reclaim is unmeasured. |
| PASS | H, same-volume Organizer service with real generated media and two list inputs. | `organizer-real-media/`. Verified identities, no-write plan, retained selection scope on destination change, collision, file and sidecar hashes through move and Undo. An injected fault after History save and before queue save was reconciled in a separate process with the same profile. Both stores converged and Undo restored exact bytes. |
| PARTIAL | #64, #65, #66 end-to-end Organizer. | Focused tests also exercised missing paths, variant evidence, restricted incomplete-scan outcomes and guarded Batch preparation. Native review, distinct isolated volumes, real large library and provider admission verification remain. |
| PARTIAL | #10 Smart Queue and #11 Named Presets. | Service and prior TestHost evidence plus intact fixture persistence across real restart. Actual provider jobs, canonical admission after Batch and preset changes, preserved override/preset snapshots and accessibility remain. |
| PARTIAL | #12 History Relinking, #13 FFprobe verification. | Focused Release covered ambiguity, references, two-store recovery and output state guards. Real FFprobe was used on generated VOD and finished/partial LIVE outputs. Native verification and restart during the two-store gap remain. |
| PARTIAL | #14 Scheduled VOD and #28 Batch Recovery. | Release services covered the relevant recovery and scheduling contracts. Need aged and due jobs, DST/clock adjustment, actual incomplete Batch sessions, retained unknown fields, canonical job identities and restart between durable writes on the packaged application. |

Three original LIVE attempts exercised incomplete fixture metadata, expected HTTP 403 for a POST missing required headers, and a Windows PowerShell 5 JSON array mismatch in the smoke script. A real MKV and History row survived the latter attempt. Kept each attempt and reran both terminal cases using the production same-origin headers and corrected verifier. No application permissions or allowlists changed.

## 7A.3 — Native UI, performance, diagnostics and Web Remote

### Performance matrix

P used the same Stage 3 fixture generator for official 1.3.2 and candidate 1.4.0-dev.1 launches. For every size and shell it observed the `ui.input-ready` marker on the first and repeated process launch. It retained 40/40 successful observations and per-process memory and runtime telemetry in `perf-package-startup/`. These are process and OS-cache observations. The first visible window, desktop-compositor timing and physical input latency require the interactive lane. A separate H Release TestHost run measured History and sampled after two roundtrips. Each pair of runs used 40 requested cached image fixtures and mixed data at supported scales. The full time series includes CPU time, allocation totals, GC collections and pauses, handles, native metrics where reported and pump gaps.

| History | Shell | Package ready 1.3.2 first/repeat (ms) | Package ready candidate first/repeat (ms) | TestHost History / search / filter (ms) | TestHost WS / private / managed / LOH (MiB) | Handles |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 0 | Classic | 2032 / 1281 | 1323 / 1188 | 50 / 25 / — | 129.6 / 75.2 / 30.1 / 3.7 | 359 |
| 0 | Modern | 2060 / 2425 | 2180 / 2185 | 103 / 45 / 46 | 158.1 / 99.5 / 35.9 / 16.4 | 359 |
| 1,000 | Classic | 1384 / 1385 | 1286 / 1243 | 257 / 966 / — | 162.0 / 102.8 / 31.8 / 14.5 | 360 |
| 1,000 | Modern | 2084 / 2751 | 2235 / 2108 | 732 / 1919 / 59 | 206.5 / 141.2 / 51.4 / 31.4 | 366 |
| 10,000 | Classic | 1553 / 1546 | 1395 / 1360 | 253 / 1173 / — | 185.1 / 125.7 / 41.9 / 24.6 | 361 |
| 10,000 | Modern | 2508 / 2425 | 1992 / 2103 | 485 / 2447 / 55 | 214.7 / 149.7 / 93.5 / 24.6 | 368 |
| 50,000 | Classic | 2225 / 2199 | 1759 / 1695 | 219 / 1358 / — | 302.9 / 243.7 / 130.2 / 41.2 | 361 |
| 50,000 | Modern | 2968 / 3677 | 3639 / 2305 | 420 / 2583 / 55 | 320.5 / 255.6 / 133.1 / 38.7 | 368 |
| 100,000 | Classic | 2655 / 2554 | 2373 / 2115 | 238 / 2594 / — | 393.7 / 332.9 / 255.9 / 93.8 | 360 |
| 100,000 | Modern | 3940 / 3927 | 3103 / 3773 | 1079 / 3744 / 76 | 411.4 / 347.0 / 211.3 / 38.3 | 366 |

The search measurement includes publication and the TestHost pump. Empty-history timing verifies the zero-match state. Both initial zero-record trials failed because the probe always expected one match for its fixed query. The test-only conditional was corrected and both reruns passed. The 100k Modern search took 3.744 s in this sample. That latency remains an interactive release-review item. The 50k TestHost trials sampled Standard, DEBUG and TRACE configuration. The separate real Organizer workload emitted zero DEBUG/TRACE events in Standard, 26 DEBUG and zero TRACE in DEBUG, and 26 DEBUG and one TRACE in TRACE. The single service trial per setting took 407/418/432 ms and allocated 41.7/42.0/42.0 MB. These samples cover an actual scan and move, with a larger repeated packaged workload pending for release overhead estimates. Evidence is in `performance-summary.csv`, `perf-headless/` and `organizer-real-media/`.

### Native and remote acceptance

| Status | Scenario | Evidence and remaining scope |
| --- | --- | --- |
| PARTIAL | P/H, both shells and UI presentation. | Startup markers from both shells, targeted semantic tests, Stage 6B theme/text-scale coverage and candidate installer captures from a native HWND. Physical DPI, monitor handoff, Snap, resize, native navigation and accessibility remain. |
| PARTIAL | H, 16 locale catalogs and Web Remote narrow viewports. | Locale registry tests passed. Chromium reproduced 320, 360, 390 and 430 px, pairing scenario, priority submission, pagination and emulated reconnect. Browser contract harness uses controlled endpoints. P served actual packaged ASP.NET Core on loopback. |
| MANUAL REQUIRED | Actual LAN and phone, pairing and revocation, priority/preset/range actions, pagination, VOD/LIVE, network drop and retained draft. | Physical phone unavailable. Keep server LAN-only and use actual remote sessions. |
| PARTIAL | Diagnostics Center and contextual evidence. | Focused tests cover reader, limits, correlation, redaction/export and monitor semantics. P recorded process and dispatcher telemetry during packaged startup and actual correlated LIVE outcomes. H produced TRACE entries during a real Organizer operation. Native panels, lock/sleep, minimize/recover, prolonged TRACE and real ZIP UI checks remain. |
| DEFERRED | Auto-hide taskbar issue tracked in [#8](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8). | #8 is open. The historical [framework #534](https://github.com/ProGraMajster/ModernFormsNext/issues/534) concerns the pinned taskbar and was already closed. No separately linked open framework issue for the newer auto-hide report was verified. Independently exercise pinned taskbar, maximize, Snap, DPI and monitor transitions. |
| MANUAL REQUIRED | Dedicated uninterrupted 60-minute native soak and an independent sustained real LIVE/FFmpeg trial. | No dedicated session was available. Historical original result remains FAIL. |

### Historical Stage 3 soak

Original ID `stage3-soak-3600-run3/qualification.json`, SHA-256 `66d56e90119dd9f4380aa4f1ac30292cd1d1fc5106ed0254407a5a649cd6a1ac`. The user deliberately stopped the shared-desktop trial on November 27, 2026 because repeated foreground activation interfered with Discord and a livestream. It lasted 1,914.26 of 3,600 seconds, reached 63 rounds and 26 History pages, and recorded 384,585,728 B peak private bytes and 237.18 ms peak heartbeat age. The `NavOther` visibility timeout is consistent with the separate minimized-window repro. Its exact foreground state at failure was unrecorded. The reported historical 7.5 GB scenario remains unresolved.

Six Batch `session.json` hashes changed and six `updates.jsonl` files appeared. Original entry journals, queue, History and LIVE hashes stayed intact. The deterministic reconciliation replay documented phase 0 to 6 and two already-completed linked jobs per synthetic session. The source fixture remained intact. The Batch changes are a separate persisted reconciliation result. [Stage 6A evidence](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A-REPORT.md) · [Reconciliation verifier](../scripts/Test-SyntheticBatchReconciliation.ps1)

## Milestone disposition

All 23 milestone issues were open when checked. Closure eligibility is limited to #4 after owner review of its deterministic deadline boundary. Keep the remaining issues open through the listed acceptance work or the owner's explicit decision. [Live milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1)

| Issue | Stage 7A disposition |
| --- | --- |
| #4 | Closure candidate. Exact deadline/second-check regression exercised and passed. |
| #5 | Clean-runtime matrix, native floor and v2-only hardware. |
| #6 | Sustained real process output, LIVE and FFmpeg. |
| #8 | Physical DPI and native device acceptance. Auto-hide taskbar deferred. |
| #9 | Native launch and large-History latency, hour soak and historical memory incident. |
| #10 | Real queue workload and native bulk actions. |
| #11 | Actual preset use in VOD, playlist and Batch, and restart semantics. |
| #12 | Native relink and process interruption between data stores. |
| #13 | Real download-to-verification and persistence in the UI. |
| #14 | Native scheduling, clock changes and durable scheduled admission. |
| #15 | Native Ctrl+K, focused editing, IME and screen reader. |
| #16 | Contextual native failure routing and scoped export. |
| #17 | Physical phone/LAN and actual reconnect. |
| #18 | Native accessibility, long translations and installer locales. |
| #20 | Remaining final acceptance and owner release decision. |
| #22 | Native startup choices, real transfer and terminal UI. |
| #23 | Original intermittent access denial remains undiagnosed. |
| #28 | Native recovery and interrupted canonical Batch handoff. |
| #32 | Native diagnostics, session transitions and real TRACE workload. |
| #63 | Genuine package retention passed at service level. Native Settings and concurrent provider workloads available for owner qualification. |
| #64 | Native retained analysis and revalidation on isolated volumes. |
| #65 | Native reviewed, multi-page move and Undo on two volumes. |
| #66 | Complete scan, real variants and confirmed Batch admission. |

## Release decision

Proceed to manual qualification on the identified ZIP. Reopen release review when the supported OS/runtime floor, native journeys, media/provider matrix, dedicated soak and physical LAN evidence are available. Evaluate the 100k search samples and original access-denial and memory risks with independent evidence. The two QA harness corrections carry no product changes. Integration PR #21 remains draft and the latest public stable is v1.3.2. [Manual QA](MODERNTUBEDOWNLOADER-1.4.0-MANUAL-QA.md) · [Release checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)
