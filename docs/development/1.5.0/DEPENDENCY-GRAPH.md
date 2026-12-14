# ModernTubeDownloader 1.5.0 issue dependencies

The [1.5.0 milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/3) contains [epic #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) and all 29 direct work items. Read-back confirmed 67 native blocked-by relationships after the Android scope update. Arrows run from a requirement to its dependent. The table gives the full desktop release fan-in.

```mermaid
flowchart LR
    n109["#109 Foundation"] --> n111["#111 Typed execution"]
    n110["#110 Catalog"] --> n111
    n111 --> n112["#112 Options UI"] & n113["#113 Format and processing"] & n114["#114 Selection and archive"]
    n111 --> n115["#115 Transfer"] & n116["#116 Output and sidecars"] & n117["#117 Network and runtime"] & n118["#118 Local Expert"]
    n112 & n113 & n114 & n115 & n116 & n117 & n118 --> n119["#119 Parity gate"]
    n109 --> n120["#120 Remote API"] & n121["#121 TLS and pairing"]
    n120 & n121 --> n122["#122 PWA"] & n123["#123 Mobile Web UX"]
    n109 & n110 --> n124["#124 Dual-mode ADR"] & n130["#130 Shared Core"]
    n110 --> n131["#131 Stage 2C • Local runtime proof"]
    n130 & n131 --> n132["#132 Local queue and storage"]
    n132 --> n133["#133 Standalone Android UI"]
    n124 & n120 & n121 --> n125["#125 Android Remote Mode"]
    n125 & n133 --> n134["#134 Independent Android release gate"]
    n109 --> n82["#82 Thumbnail retention"] & n126["#126 Maintenance"] & n127["#127 Backup and restore"]
    n82 --> n126
    n109 & n111 --> n103["#103 Diagnostics"]
    n109 & n111 & n114 --> n19["#19 Watch targets"]
    n19 & n114 --> n128["#128 Reconciliation"]
    n119 & n122 & n123 & n126 & n127 & n128 --> n129["#129 Desktop/PWA release gate"]
```

| Issue | Native blocked by | Interface / evidence |
| --- | --- | --- |
| [#109](https://github.com/ProGraMajster/ModernTubeDownloader/issues/109) | — | Service/ownership baseline and targeted evidence. |
| [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) | — | Version-bound parser/help identity and reviewed catalog policy. |
| [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) | #109, #110 | Stage 2B puts the typed request, argv, result, snapshot and compatibility seam into production for Windows subtitles. The remaining typed families retain their existing blockers. |
| [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) | #111 | Shared editor with catalog search and effective options. |
| [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113) | #111 | Format, encoding, chapters and postprocessing. |
| [#114](https://github.com/ProGraMajster/ModernTubeDownloader/issues/114) | #111 | Bounded playlist selection, input and archive semantics. |
| [#115](https://github.com/ProGraMajster/ModernTubeDownloader/issues/115) | #111 | Retry, pacing and transfer policy. |
| [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116) | #111 | Output/sidecars and workspace publication contract. |
| [#117](https://github.com/ProGraMajster/ModernTubeDownloader/issues/117) | #111 | Network/auth/source/runtime profile boundary. |
| [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) | #111 | Separate desktop Expert utility lifecycle. |
| [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) | #112–#118 | Every public option/alias accounted for with route-specific evidence. |
| [#120](https://github.com/ProGraMajster/ModernTubeDownloader/issues/120) | #109 | Versioned DTOs, idempotency, capabilities and paging. |
| [#121](https://github.com/ProGraMajster/ModernTubeDownloader/issues/121) | #109 | Stable trusted TLS origin and explicit pairing/revocation. |
| [#122](https://github.com/ProGraMajster/ModernTubeDownloader/issues/122) | #120, #121 | Installed PWA and private/offline behavior. |
| [#123](https://github.com/ProGraMajster/ModernTubeDownloader/issues/123) | #120, #121 | Bounded mobile workflows and safe opt-in notifications. |
| [#124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124) | #109, #110 | Dual-mode ADR, staged local runtime proof and separate Remote proof when the API and TLS contracts are available. |
| [#130](https://github.com/ProGraMajster/ModernTubeDownloader/issues/130) | #109, #110 | Platform-neutral Core and execution-target boundary. Coordinate resolver work with #111. |
| [#131](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131) | #110 | Standalone Stage 2C Python/yt-dlp/FFmpeg/FFprobe/JS/EJS proof using #124's Local design constraints and the portable policy contracts. Windows runtime receipts do not certify Android. |
| [#132](https://github.com/ProGraMajster/ModernTubeDownloader/issues/132) | #130, #131 | Authoritative phone queue, OS lifecycle and verified artifact publication. |
| [#133](https://github.com/ProGraMajster/ModernTubeDownloader/issues/133) | #132 | Native standalone workflows and visible, explicit execution targets. |
| [#125](https://github.com/ProGraMajster/ModernTubeDownloader/issues/125) | #120, #121, #124 | Optional Remote Mode in the same Android app, using the PC queue. |
| [#134](https://github.com/ProGraMajster/ModernTubeDownloader/issues/134) | #125, #133 | Separately signed and qualified dual-mode Android package. Reuse shared parity and desktop evidence as applicable. |
| [#19](https://github.com/ProGraMajster/ModernTubeDownloader/issues/19) | #109, #111, #114 | Opt-in watch scope with bounded discovery and canonical admission. |
| [#82](https://github.com/ProGraMajster/ModernTubeDownloader/issues/82) | #109 | Persistent thumbnail disk budget and ownership. |
| [#103](https://github.com/ProGraMajster/ModernTubeDownloader/issues/103) | #109, #111 | Diagnostics provenance and cross-session profiling. |
| [#126](https://github.com/ProGraMajster/ModernTubeDownloader/issues/126) | #109, #82 | Category inventory and owner-approved maintenance. |
| [#127](https://github.com/ProGraMajster/ModernTubeDownloader/issues/127) | #109 | Consistent backup/restore and rollback. Validate final schema against persisted feature models. |
| [#128](https://github.com/ProGraMajster/ModernTubeDownloader/issues/128) | #19, #114 | Saved-list review, History evidence and selective re-download. |
| [#129](https://github.com/ProGraMajster/ModernTubeDownloader/issues/129) | #109–#123, #19, #82, #103, #126–#128 | Independent desktop/PWA release candidate matrix, migration/security tests, physical evidence and owner approval. |

#112 coordinates editor integration with #113–#118 while the implementation slices share #111 as their prerequisite. #127 coordinates retention and disk inventory with #126 and final backup payload contracts with persisted feature owners.

Stage 3C links the exact runtime evidence (#110, #117, #119) to the typed contract (#111) before enabling the bounded selection and archive (#114), transfer (#115) and source profiles (#117). Those three categories supply qualification evidence to #119. The archive receipt and local publication journal provide inputs to #19, #127 and #128. Pure workflow values feed #130, while the Windows runtime and filesystem adapters stay outside Core. Multistream and format probes follow the existing artifact contract (#113, #116). Basic and Advanced share that qualified evidence under #112, and #118 owns the separate Expert execution prerequisite. [Stage 3C report](STAGE-3C-REPORT.md)

Stage 3D establishes the desktop Expert utility boundary (#118) and shared navigation (#112) over #110/#111. The native resolver and independent publication contract (#113/#116) jointly qualify one MKV topology. The safe transfer fallback (#115) is a prerequisite for increasing native download scope. Stage 3E signed runtime refresh under #110/#119 and the Expert configuration effect planner under #118 proceed independently. [Stage 3D report](STAGE-3D-REPORT.md)

## Experimental Android Alpha

The delivery graph refines work within the existing issues. The early host smoke scopes the MFN backend and lifecycle. The full #133 Local experience still requires #132 queue support.

```mermaid
flowchart LR
    Host["A · MFN 1.12.1 host (#124, #133)"] --> Runtime["B · Packaged runtime (#131)"]
    Runtime --> Local["C · Local UI and queue (#130, #132, #133)"]
    Local --> Background["D · History, presets and background (#132)"]
    Host --> Remote["E · Remote Mode (#125)"]
    Trust["#120 + #121 · trusted host API"] --> Remote
    Background --> MobileGate["F · Independent package qualification (#134)"]
    Remote --> MobileGate
```

The desktop release gate #129 can complete independently. MFN 2.0.0 migration is a later track per platform. [Alpha roadmap](ANDROID-MODERNFORMSNEXT-ALPHA-ROADMAP.md)

Local design under #124/#130 uses the #109/#110 baseline and can proceed while external v1.4.1 checks are still open. Stage 2C #131 supplies Local evidence to #124 while the ADR's separate Remote evaluation can await #120/#121. GitHub now links #131 to #110 directly. #130 and #131 can advance independently after the relevant design inputs. Integrate both modes for #134, retaining Local as a first-class product goal if either mode encounters a blocker. Desktop/PWA release qualification proceeds through #129 separately. [Stage 2C plan](ANDROID-RUNTIME-POC-PLAN.md)

[Existing stabilization evidence in #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) retains #8, #9, #23, #78, #79 and #98 in their existing scope. #11, #12, #13, #17, #63 and #66 are reused baselines. [GitHub sub-issue API](https://docs.github.com/en/rest/issues/sub-issues) · [Dependency API](https://docs.github.com/en/rest/issues/issue-dependencies)
