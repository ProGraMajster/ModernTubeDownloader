# ModernTubeDownloader 1.5.0 Stage 1 report

The initial Stage 1 audit completed on 2026-12-11. The repository and issue plan have a verified 1.4.1 baseline, and the yt-dlp review is bound to the exact Windows executable and release parser. The scope revision adds a shared-core design and Android platform assessment for a full standalone downloader and its optional Remote Mode. Runtime integration, option feature acceptance and physical qualification remain tracked in their issues.

## Repository and GitHub

| Item | Observed state |
| --- | --- |
| Release baseline | Local `master`, remote `master` and the peeled annotated tag `v1.4.1` resolved to `adb46a5961c69d270e4ed872e0a6cd383981b493`. GitHub records the stable release at 2026-12-10 18:08:32 UTC with the Windows x64 ZIP, SHA-256 file and both symbol packages. |
| Development branch | `work/1.5.0` created from the peeled release tag. The original checkout provides sufficient separation. A future 1.4.2 hotfix can branch independently from `v1.4.1`. |
| Existing work | The local untracked `AGENTS.md` and 1.4.1 publication report were preserved. Two other registered worktrees retain their starting branches and commits. |
| Dependencies | `global.json` pins .NET SDK 11.0.100. Source still has product version 1.4.1 and exact ModernFormsNext 1.12.1. |
| Planning metadata | Milestone #3 includes epic #108 and its 29 registered sub-issues, including #130–#134. Read-back verified the 67 native blocked-by edges. Local Android work tracks #124's standalone proof, and desktop/PWA qualification #129 can complete independently of the separate mobile gate #134. |
| Stabilization | #8/#9/#23/#78/#79/#98 remain separate follow-up evidence. No issue was closed. |

[Release](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.4.1) · [Roadmap](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [Milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/3) · [Dependencies](DEPENDENCY-GRAPH.md)

## Delivered evidence

| Check | Result and coverage |
| --- | --- |
| Focused 1.4.1 Debug baseline | 172 passed, 0 failed, 0 skipped. Exact-tag snapshot. Custom argv, process retention, History recovery/paging/large inputs, Organizer path cases and Remote security. Test phase 16 s. Restore/build/test 48.3 s. |
| Additional workflow baseline | 47 passed, 0 failed, 0 skipped. Targeted Batch recovery/presentation (28), LIVE identity/recovery (7), History dashboard presentation (7), and Remote pairing (5). Test phase 6 s. Reused the isolated Debug build. |
| Actual yt-dlp inventory | Captured `2026.12.06 --version` and real help with config ignored. Matched release `8e2116f51251506f0f041f089695a375b528ed4b`. Reviewed 250 public groups, 317 public spellings (287 long, 30 short), five preset values and 73 parser-only groups. The formatter displays 280 spellings. All public groups have exactly one route and test card. |
| Drift vs 1.4.1 | Embedded snapshot lists 292 groups and 363 spellings. Release parser has 323 groups and 394 spellings including 31 deprecated no-op registrations absent from the embedded extractor's original output. No spelling was removed or regrouped and no shared spelling changed arity. This is a comparison with the embedded parser snapshot. |
| Catalog verification | Matched binary digest against the official published digest and checksums file. Verified source/help hash checks, help/parser agreement for displayed and additional aliases, exact-version policy, invalid schema, altered capture, missing row, changed arity diff and missing policy route. Generated stable Markdown and JSON; runtime tokenizer/resource are outside this documentation update. |

The focused runs test release source with synthetic profiles. The retained release qualification includes native Windows observations on isolated desktops. Original field update and long-session History/memory investigations, taskbar autohide, live DPI changes, physical Organizer/Batch storage conditions and physical device checks still need the evidence tracked in 1.4.1 follow-ups. [Validation details](TEST-STRATEGY.md) · [1.4.1 release qualification](../1.4.1/RELEASE-QUALIFICATION-CHECKLIST.md)

Local receipts are stored outside the repository under the current user's temporary directory, `MTD-1.5.0-Stage1-20261211`, with `capture/evidence.json`, reviewed JSON, and `test-results/stage1-baseline.trx` / `stage1-workflow-baseline.trx`. The two TRX receipts retain the exact filters and outcomes. The isolated source can be reproduced from the tag. Automatic command review blocked removal of that temporary source/build tree and its source snapshot archive with the reason `blocked by policy`. Their measured logical size is 1,021,354,629 bytes. They remain outside the repository with the local receipts.

## Android scope update

Reviewed the revised #108, #124, #125 and #130–#134, and checked the current MTD service and model boundaries. The recommended extraction shares domain state transitions, typed catalog/resolution, format and metadata rules, presets, History and diagnostic contracts through `ModernTubeDownloader.Core`. Windows keeps its current platform owners. Android Local Mode owns on-device tools, queue and storage; Remote Mode continues to use the paired PC's authority.

The assessment uses pinned MFN stable and development source, NuGet metadata, pinned yt-dlp source and platform guidance. MFN 1.12.1 has tangible Android UI and SAF capabilities with experimental support. The candidate comparison calls for native .NET Android and MFN to be tested against the same view data and actual packaged workload. Standalone physical-runtime proof, framework selection and signed device testing are pending. The scope review involved documentation and GitHub planning metadata. [Android platform assessment](ANDROID-PLATFORM-ASSESSMENT.md)

## Issue acceptance and recommended next order

1. **Finish #109 foundation implementation and review #110 integration requirements.** Begin with equal-input tests around desktop/Batch/Remote request preparation and storage/cancellation seams. Capture targeted benchmark samples only where the audit identifies a cost. Keep real-user v1.4.1 qualification on its independent line.
2. **Coordinate #111 and #130 against the reviewed catalog.** Start with pure rules, preserve Windows store schemas and add immutable job snapshots, invocation-aware resolution and precise per-platform capability selection. Qualify Windows through existing fake-tool, recovery and browser/Remote boundaries before widening the surface.
3. **Ship a narrow desktop vertical slice in #112/#113/#116.** Demonstrate both shells, actual media results and filesystem ownership before enabling wider transfer, selection and network categories or isolated Expert utility. #119 owns functional parity evidence.
4. **Prepare the #124 ADR and future Local proof.** When Android implementation is authorized, prove self-contained tools with the PC unavailable, then qualify the local queue/storage (#132) and standalone UI (#133). Develop the #120/#121 contract independently for PWA and #125 Remote Mode. Release Android separately through #134.

[Architecture audit](ARCHITECTURE-AUDIT.md) · [Capability matrix](YTDLP-CAPABILITY-MATRIX.md) · [Implementation roadmap](IMPLEMENTATION-ROADMAP.md) · [Risk register](RISK-REGISTER.md)
