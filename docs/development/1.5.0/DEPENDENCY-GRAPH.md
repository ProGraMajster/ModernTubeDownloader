# ModernTubeDownloader 1.5.0 issue dependencies

The [1.5.0 milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/3) contains [epic #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) and its 24 direct work items. GitHub lists 60 native blocked-by relationships. Arrows run from a requirement to its dependent. The release fan-in is listed in the table so the workflow branches remain readable.

```mermaid
flowchart LR
    n109["#109 Foundation"] --> n111["#111 Typed execution"]
    n110["#110 Catalog"] --> n111
    n111 --> n112["#112 Options UI"] & n113["#113 Format and processing"] & n114["#114 Selection and archive"]
    n111 --> n115["#115 Transfer"] & n116["#116 Output and sidecars"] & n117["#117 Network and runtime"] & n118["#118 Local Expert"]
    n112 & n113 & n114 & n115 & n116 & n117 & n118 --> n119["#119 Parity gate"]
    n109 --> n120["#120 Remote API"] & n121["#121 TLS and pairing"]
    n120 & n121 --> n122["#122 PWA"] & n123["#123 Mobile UX"] & n124["#124 Android decision"]
    n120 & n121 --> n125["#125 Conditional APK"]
    n124 -->|Go decision| n125
    n109 --> n82["#82 Thumbnail retention"] & n126["#126 Maintenance"] & n127["#127 Backup and restore"]
    n82 --> n126
    n109 & n111 --> n103["#103 Diagnostics"]
    n109 & n111 & n114 --> n19["#19 Watch targets"]
    n19 & n114 --> n128["#128 Reconciliation"]
    n119 & n122 & n123 & n124 & n126 & n127 & n128 --> n129["#129 Release gate: full fan-in below"]
```

| Issue | Native blocked by | Interface / evidence |
| --- | --- | --- |
| [#109](https://github.com/ProGraMajster/ModernTubeDownloader/issues/109) | — | Service/ownership baseline and targeted evidence. |
| [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) | — | Version-bound parser/help identity and reviewed catalog policy. |
| [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) | #109, #110 | Typed request/argv/result contract and migration seam. |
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
| [#124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124) | #120, #121 | ADR and physical feasibility evidence supporting an explicit go/no-go. |
| [#125](https://github.com/ProGraMajster/ModernTubeDownloader/issues/125) | #120, #121, #124 | Conditional APK once the owner accepts a go decision. |
| [#19](https://github.com/ProGraMajster/ModernTubeDownloader/issues/19) | #109, #111, #114 | Opt-in watch scope with bounded discovery and canonical admission. |
| [#82](https://github.com/ProGraMajster/ModernTubeDownloader/issues/82) | #109 | Persistent thumbnail disk budget and ownership. |
| [#103](https://github.com/ProGraMajster/ModernTubeDownloader/issues/103) | #109, #111 | Diagnostics provenance and cross-session profiling. |
| [#126](https://github.com/ProGraMajster/ModernTubeDownloader/issues/126) | #109, #82 | Category inventory and owner-approved maintenance. |
| [#127](https://github.com/ProGraMajster/ModernTubeDownloader/issues/127) | #109 | Consistent backup/restore and rollback. Validate final schema against persisted feature models. |
| [#128](https://github.com/ProGraMajster/ModernTubeDownloader/issues/128) | #19, #114 | Saved-list review, History evidence and selective re-download. |
| [#129](https://github.com/ProGraMajster/ModernTubeDownloader/issues/129) | #109–#124, #19, #82, #103, #126–#128 | Release candidate matrix, migration/security tests, physical evidence and owner approval. |

#112 coordinates editor integration with #113–#118 while the implementation slices share #111 as their prerequisite. #127 coordinates retention and disk inventory with #126 and final backup payload contracts with persisted feature owners. #125 stays conditional and outside the desktop release fan-in. If #124 yields a no-go, record the deferred companion decision in #124 and #129.

[Existing stabilization evidence in #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) retains #8, #9, #23, #78, #79 and #98 in their existing scope. #11, #12, #13, #17, #63 and #66 are reused baselines. [GitHub sub-issue API](https://docs.github.com/en/rest/issues/sub-issues) · [Dependency API](https://docs.github.com/en/rest/issues/issue-dependencies)
