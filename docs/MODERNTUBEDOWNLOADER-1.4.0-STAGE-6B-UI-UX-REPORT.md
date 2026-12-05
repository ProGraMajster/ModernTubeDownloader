# ModernTubeDownloader 1.4.0 — Stage 6B UI/UX and functional freeze

The Stage 6A.4 baseline is `b4c90ad758983543522cc416fdb092379d4f8be9`. Its post-integration push and pull-request workflows completed successfully. The logged baseline was 1,812 .NET tests per configuration and 97 JavaScript tests. The release target remains Windows x64 self-contained, ModernFormsNext 1.12.1, .NET 11, C# 15, and development version `1.4.0-dev.1`. The open integration PR targets master in draft. [Baseline push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47513551052) · [Baseline PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47513554817) · [Integration PR](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21)

## A — Diagnostics Center and Batch recovery

- The Overview groups process CPU, private bytes, working set, managed heap, responsiveness, logger and event loss. The status shows the age of the last process sample, including an explicit stale state, and the monitor reports disabled, paused, awaiting a sample or active.
- Log results use the framework grid with up to 40 entries per page. The level is readable as text and color. The wide table adds outcome. The compact filter surface, active filter names and structured property panel share the existing query, cancellation, follow, copy and export contracts. The evidence test checks filtered paging, late arrival and exact failed-operation scoping.
- Charts show real sample bounds, time labels, units and distinct series. Pointer readout uses available observations and gaps in the series remain visible. Operation timelines label modules and indent child work. Update stages retain installation, rollback and restart as distinct event types in the correlated scope. Native discovery and screen reading remain release checks.
- Batch recovery lists up to 25 sessions per page with status and separate readable, recoverable and review counts. Longer technical values are disclosed on demand. The action set follows the canonical recovery result, including read-only export for partial recovery. Counts and issue status come from the original session store.

## B — Queue, presets, History and commands

- Queue actions label the filter, operation and priority. Position, material, status, priority and selection are separately aligned within the existing 30-row bound. Page selection and the filtered set have distinct captions. The commit preview retains eligible and skipped counts and revalidates exact selected jobs. The queue retains its priority admission cycle, scheduling and global pause.
- The preset editor groups quality, format, destination, file metadata and advanced options. The preview describes the value resolved from Settings or explicitly from the preset. The editor applies the saved definition and identifies that action separately from saving edited fields. The VOD and playlist confirmation highlights explicit quality, container and enhancement overrides. Batch identifies an explicitly chosen list destination. Durable preparation snapshots remain the authority for task-specific settings.
- The History audit lists title, file status and candidate count separately. Candidate evidence remains in the detail panel and the existing relink review explains digest confirmation versus probable identity. Verification and duplicate guidance retain their current read-only evidence and modification boundaries.
- The command palette uses a denser selected-command preview with the existing icon kit and search context. TestHost covered both shells, arrow and Enter activation, alternate shortcut, Settings search and focus restoration after Escape.

## C — Organizer and managed tools

- The Organizer reduces setup spacing and keeps missing-media preparation visible in its fixed footer. Its caption describes preparation in Batch. The review shows scoped absence, effective options and the paused handoff. The normal destination revalidation, bounded table, reviewed moves, journal recovery and Undo remain in use.
- Tool storage uses clear columns for tool, version, logical size and reason. A selected unproven installation shows an explanation and a guarded Open Folder action. The actual v1.3.2 schema retained current and pending pointers and a downloaded package hash. It had no inventory of obsolete files or their hashes. The historical installer normally removed the staged archive. Exact independent asset evidence could support a future inventory, but there was no confirmed matching archive or production file inventory for this incident. The isolated legacy-format fixture inspected ten FFmpeg pairs, started the active one without downloading and kept nine older pairs with zero eligible reclaimable bytes. Physical savings on the reported 9 GB install are unknown. [Legacy audit](development/tool-retention.md#stage-6b-legacy-upgrade)

## D — Startup, Web Remote, localization and shared presentation

- The startup offer identifies the installed and offered versions separately. Choice buttons remain in the footer while long text scrolls. Its disabled install state still follows the guarded offer. The installer presentation shows counts and percentage when it has a measured total and uses a wider native dialog. Transfer, installer transactions, old-version recovery and restart retain the existing service and progress contracts.
- Web Remote presents a connection loss near the status indicator and keeps the existing edit and filter state. Readiness, LIVE/VOD pagination and small-screen controls were checked with real Chromium on a synthetic loopback server. The matrix covered 320, 360, 390 and 430 CSS pixels, separate LIVE/VOD pages, one exact priority submission, re-pairing, and preservation of the unsubmitted URL, preset, quality and priority.
- The 16 catalogs pass the existing key, duplicate, placeholder, format and persistence tests. New strings were edited in Polish and English and localized in the other catalogs. Stage coverage includes representative German, French and Japanese wrapping and accessibility checks. Independent native-speaker review of every unchanged string was outside this evidence.
- TestHost exercised both interface modes, light and dark variants and 80%, 100%, 150% and 200% text scaling in the selected screens. Shared typography, button states, checkbox behavior, paging, label fit and contrast assertions are included in the targeted regression. A full cross-product of every screen, locale, scale and theme remains unmeasured.

## Visual evidence

These are isolated screenshots from the production controls in ModernFormsTestHost and from Chromium, using synthetic profiles and browser responses. Performance charts show the available live samples from the short TestHost observation. The diagnostic screenshots include actual sampler observations and synthetic events. The queue evidence has different fixture row counts before and after. The modal review uses the same service and summary model as the Organizer action. Physical monitor DPI, operating-system screen reader and the native installer window were not captured in this stage. The repository hygiene check pins the exact PNG hashes.

| Surface | Presentation | Baseline | Stage 6B |
| --- | --- | --- | --- |
| Diagnostics overview | Modern / dark | [Before](stage-6b/before/diagnostics-modern-Dark-Overview.png) | [After](stage-6b/after/diagnostics-modern-Dark-Overview.png) |
| Event table | Modern / dark | [Before](stage-6b/before/diagnostics-modern-Dark-Logs.png) | [After](stage-6b/after/diagnostics-modern-Dark-Logs.png) |
| Performance charts | Modern / dark | [Before](stage-6b/before/diagnostics-modern-Dark-Performance.png) | [After](stage-6b/after/diagnostics-modern-Dark-Performance.png) |
| Operation timeline | Modern / dark | [Before](stage-6b/before/diagnostics-modern-Dark-Operations.png) | [After](stage-6b/after/diagnostics-modern-Dark-Operations.png) |
| Batch recovery | Classic / light | [Before](stage-6b/before/recovery-classic-Light.png) | [After](stage-6b/after/recovery-classic-Light.png) |
| Batch recovery | Modern / dark | [Before](stage-6b/before/recovery-modern-Dark.png) | [After](stage-6b/after/recovery-modern-Dark.png) |
| Named presets | Modern / dark | [Before](stage-6b/before/named-presets-modern.png) | [After](stage-6b/after/named-presets-modern.png) |
| Queue operations | Classic / dark | [Before](stage-6b/before/queue-batch-classic.png) | [After](stage-6b/after/queue-batch-classic.png) |
| Organizer | Modern / dark | [Before](stage-6b/before/organizer-modern.png) | [After](stage-6b/after/organizer-modern.png) |
| Organizer | Classic / light | [Before](stage-6b/before/organizer-classic.png) | [After](stage-6b/after/organizer-classic.png) |
| Missing-media review | Classic / light | [Before](stage-6b/before/missing-classic.png) | [After](stage-6b/after/missing-classic.png) |
| History audit and candidate review | Modern / dark | [Before](stage-6b/before/history-modern.png) | [After](stage-6b/after/history-modern.png) |
| Managed tools | Classic / light | [Before](stage-6b/before/tools-classic.png) | [After](stage-6b/after/tools-classic.png) |
| Command palette | Modern / dark | [Before](stage-6b/before/palette-modern.png) | [After](stage-6b/after/palette-modern.png) |
| Startup offer | Shared / Polish / 100% | [Before](stage-6b/before/startup-pl-100.png) | [After](stage-6b/after/startup-pl-100.png) |
| Blocked startup offer | Shared / German / 200% | [Before](stage-6b/before/startup-de-DE-200.png) | [After](stage-6b/after/startup-de-DE-200.png) |
| Web Remote readiness | Chromium / 320 px | [Before](stage-6b/before/remote-320.png) | [After](stage-6b/after/remote-320.png) |
| Web Remote VOD queue | Chromium / 430 px | [Before](stage-6b/before/remote-430-queue.png) | [After](stage-6b/after/remote-430-queue.png) |
| Web Remote disconnect | Chromium / 430 px | [Before](stage-6b/before/remote-430-offline.png) | [After](stage-6b/after/remote-430-offline.png) |

## Qualification and integration

| PR | Candidate or functional commit | Verification |
| --- | --- | --- |
| [#71](https://github.com/ProGraMajster/ModernTubeDownloader/pull/71) | `cf212b0` · merged as `5aa5b0d` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47527860131) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47527862953) |
| [#72](https://github.com/ProGraMajster/ModernTubeDownloader/pull/72) | `3631947` · merged as `8316b17` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47527879477) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47527885651) |
| [#73](https://github.com/ProGraMajster/ModernTubeDownloader/pull/73) | `f7f4294` · merged as `b0b25fc` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47528398654) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47528402520/attempts/2) |
| [#74](https://github.com/ProGraMajster/ModernTubeDownloader/pull/74) | `bb0eab8` and `eb2ed6b` and `84fadc7` plus this evidence | [Candidate checks](https://github.com/ProGraMajster/ModernTubeDownloader/pull/74/checks) · [Integration checks](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21/checks) |

Local Release selections passed 62 cases for A, 31 for B, 122 for C and 135 for D, followed by 126 combined presentation, locale and scoped regression cases. A separate 31-case Debug rerun passed the asynchronous log correction and dependent failure navigation. A separate shared-shell and Dashboard selection passed 163 cases. The final explicit-override and locale selection passed 12 cases. All eight installer progress cases passed after synchronizing the bar and caption. These selections overlap. The original A candidate exposed an unsafe concurrent grid mutation and stale test selectors. The archived results remain available. The final D presentation selection passed after the startup footer was separated from its scrollable content. An earlier integration selection had one intermittent startup-preparation failure, which passed in isolation and the final presentation run. The first hosted C pull-request attempt timed out in the unchanged Batch completion startup test. That test passed on the local integrated services and the hosted retry passed on the same source with the original assertions and timeout. [Original C failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47528402520/attempts/1) · [Original A failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47526856344)

## Milestone and remaining qualification

All issues below were open at the Stage 6B audit. Functional scope is frozen for this release train. Native acceptance, final packaging evidence and unresolved production incidents remain part of the release decision. [Milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1)

| Issue | Remaining work |
| --- | --- |
| #4 | Second-check updater deadline regression acceptance on the exact final package |
| #5 | Runtime and supported clean Windows matrix |
| #6 | Final long LIVE and FFmpeg process retention and real tools |
| #8 | Native framework qualification, physical DPI and taskbar limitation |
| #9 | Final performance and isolated soak matrix |
| #10 | Native queue actions and persistence across restart |
| #11 | Native preset application, explicit options and durable snapshots |
| #12 | Native location audit, real volumes, relink and duplicate advisory |
| #13 | Real media verification and native failure/retry |
| #14 | Native VOD scheduling, time-zone changes and missed starts |
| #15 | Native command navigation, IME, accessibility and focus |
| #16 | Native diagnostics entry points and export |
| #17 | Physical phone, LAN and reconnect with the final package |
| #18 | Native locale and accessibility coverage |
| #20 | Final release qualification |
| #22 | Native startup choices, installer progress, rollback and restart |
| #23 | Original journal access denial root cause remains unknown |
| #28 | Native Batch recovery and interruptions |
| #32 | Native Charts, Logs, Timeline and responsiveness qualification |
| #63 | Real managed assets and physical savings verification |
| #64 | Native Organizer target-edit and offline volume recovery |
| #65 | Native confirmed bulk actions and accessibility |
| #66 | Real scoped missing-variant and Batch admission acceptance |

The automatic taskbar hiding problem remains explicitly deferred. The reported historical 7.5 GB process incident remains unqualified. The interrupted Stage 3 soak retains its original result and partial measurements. Stage 7 owns the isolated Windows matrix, physical DPI, screen reader and native smoke, actual releases and updater/restart, real LIVE/VOD tools and source media, and final soak. [Checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)
