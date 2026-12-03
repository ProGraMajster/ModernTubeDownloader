# ModernTubeDownloader 1.4.0 — Stage 6A.3 functional completion

The development baseline was `a282d8eb7321df6159b775414830b1e79a16a21d`. Its hosted push and PR checks passed. The previous functional merge `895bcfc` also passed its two post-merge runs. The stable integration PR #21 stays a draft targeting `master`. The development packages retain ModernFormsNext 1.12.1, the .NET 11 SDK, C# 15, Windows x64 self-contained deployment and version `1.4.0-dev.1`. The latest published version at the baseline is `v1.3.2`. [Baseline push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47161003555) · [Baseline PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47161016474) · [Integration PR](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21)

| Issue | Status | Stage 6A.3 evidence and remaining qualification |
| --- | --- | --- |
| [#12](https://github.com/ProGraMajster/ModernTubeDownloader/issues/12) | IMPLEMENTED / QA PENDING | Confirmed and corroborated relinking, durable intent and duplicate guidance. Native file review and interruption on an isolated Windows profile remain. |
| [#16](https://github.com/ProGraMajster/ModernTubeDownloader/issues/16) | IMPLEMENTED / QA PENDING | Correlated VOD, LIVE and failed parts, Batch and recovery, tools, update service and terminal installer result. Native acceptance remains. |
| [#6](https://github.com/ProGraMajster/ModernTubeDownloader/issues/6) | IMPLEMENTED / QA PENDING | Bounded retention and explicit structured limits under the selected runner. Real long-running LIVE/FFmpeg and the historical incident remain separate qualification. |
| [#17](https://github.com/ProGraMajster/ModernTubeDownloader/issues/17) | IMPLEMENTED / QA PENDING | Optional readiness, mobile viewport tests and simulated reconnect. Physical phone and LAN remain Stage 7. |
| [#13](https://github.com/ProGraMajster/ModernTubeDownloader/issues/13) | IMPLEMENTED / QA PENDING | ACL recovery, unavailable volume alias and return, in-flight change detection and preservation of completion. Native real-media qualification remains. |
| [#10](https://github.com/ProGraMajster/ModernTubeDownloader/issues/10), [#14](https://github.com/ProGraMajster/ModernTubeDownloader/issues/14) | IMPLEMENTED / QA PENDING | Durable priority, restart, pause, due-time admission and DST contracts retained. Native workload and physical clock transition checks remain. |
| [#11](https://github.com/ProGraMajster/ModernTubeDownloader/issues/11), [#15](https://github.com/ProGraMajster/ModernTubeDownloader/issues/15), [#22](https://github.com/ProGraMajster/ModernTubeDownloader/issues/22) | IMPLEMENTED / QA PENDING | Prior product paths retained. Preset layout, native accessibility and isolated real updater restart remain on their respective checklists. |
| [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23) | BLOCKED | The original access-denial cause remains unestablished. Controlled failures and new diagnostics cover recovery and evidence collection. |
| [#19](https://github.com/ProGraMajster/ModernTubeDownloader/issues/19) | NOT IMPLEMENTED | Future feature outside Stage 6A.3. |

## A — History, verification evidence and recoverable relinking

A prior SHA-256 match confirms the candidate bytes. A unique candidate with corroborated source/material identity in a same-stem JSON, recorded size and a bounded FFprobe result is marked probable. The independent probe checks duration, container and streams. Contradictions, inconclusive evidence, incomplete traversal and competing matches keep the candidate ineligible. Search stays within explicit roots and a bounded set of candidates. A confirmation rechecks canonical History/queue identity, digest and file safety. It holds a read-share lease across the writes. Existing verification transfers only with a matching previous digest.

The Organizer owns the journal and mutation gate. It durably records the intent first, saves the unchanged History identity with the new reference, then checkpoints the eligible completed queue reference. The two stores may temporarily differ if the process stops between writes. Recovery rechecks the digest and exact references, accepts a checkpoint already applied and retains the journal if a conflict prevents completion. The user can retry in the Organizer after reopening. The 127-case Release selection included an injected stop after the History checkpoint, fresh services reading the two stores, idempotent recovery, a blocked competing operation, active reservation, unchanged media content, retained IDs/statuses and preserved unknown JSON fields.

The bounded advisory uses the existing History and queue identity, reports local, missing, offline, queued and unconfirmed evidence, and lets the user continue VOD, playlist and Batch preparation. It checks up to 120 sources and three recorded locations per source. [Architecture and tests](development/history-relink.md)

## B — Contextual troubleshooting

Both desktop shells use the same Diagnostics Center for failed VOD, the latest LIVE attempt or prior failed part, a Batch entry or action, Batch recovery, a selected tool's preparation/update and application checks/transfers or the terminal updater result. The launch context supplies typed facts and the exact operation. It can copy a redacted summary and expose related events and the selected ZIP scope. The legacy fallback reports the lack of reliable correlation. Existing retry, queue, storage, authentication and updater guards remain authoritative. Catalog parity covers all 16 locales. [Routes and evidence](development/contextual-troubleshooting.md)

During implementation, 336 focused Release cases passed across these services, Diagnostics Center, localization, queue and storage. A separate 22-case selection verified the added assertions for the fallback, VOD export, LIVE, Batch, failed tool provisioning and persisted installer correlation. The combined source passed 364 focused Release cases. An additional 11-case selection passed covering LIVE stop, reconnect and part recovery, and process output. Hosted CI then found that contextual update actions were included in the seven-button primary action group. The corrected conditional group passed all 10 targeted cases, including the original layout assertions and new visible-failure bounds checks. Native dialogue and accessibility qualification remain for Stage 7. [Original hosted failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47169880365)

## C — Process retention before and after

Both streams continue draining. VOD and LIVE callbacks still receive incremental records and the final VOD path. FFmpeg uses existing progress paths, yt-dlp metadata preserves complete structured output within its explicit cap and FFprobe uses its existing tighter limits. Version and extractor probes use bounded complete capture. The retained stderr diagnostic tail supports terminal error classification. Over-limit structured output has an explicit terminal failure.

The same isolated FakeTool produced one million short records plus one oversized record and a terminal record on each stream. Three runs per configuration measured the runner process. The terminal exit, output path and HTTP 429 remained available.

| Median measurement | Previous | Bounded |
| --- | ---: | ---: |
| Peak private bytes | 258.6 MiB | 28.8 MiB |
| Peak working set | 276.1 MiB | 49.6 MiB |
| Peak managed heap | 230.3 MiB | 15.0 MiB |
| Sampled LOH | 139.3 MiB | 0 MiB |
| Allocations per run | 370.2 MiB | 93.4 MiB |
| Approximate allocation rate | 867 MiB/s | 469 MiB/s |
| Peak handle delta from the warm baseline | 14 | 12 |
| Runner CPU / elapsed | 953 / 427 ms | 531 / 199 ms |
| Retained stdout / stderr lines | 1,000,002 / 1,000,002 | 0 / 256 |
| Retained stdout / stderr characters | 17,888,909 / 17,888,911 | 0 / 2,571 |

The 176-case Release selection covered parallel and repeated processes, simultaneous large streams, cancellation, descendant pipe ownership, terminal failures, structured overflow, and existing LIVE/FFmpeg, VOD, playlist, metadata and tool paths. The controlled measurements do not reproduce the historical 7.5 GB scenario or a real provider stream. [Policies and measurement method](development/process-output-retention.md)

## D — Web Remote, file access and queue regressions

Sharing readiness is opt-in. The authenticated status route exposes engine/tool readiness, recorded storage/queue state and active counts. Chromium headless rendered 320, 360, 390 and 430 px without horizontal overflow. A mocked loss of connectivity preserved page, filter and pending edit. Pairing occurred once. The server rejected one submission for a now-ineligible job and polling recovered current state. Hosted integration also identified an overflow in desktop Settings at the three text scales. The fixed control now participates in the existing responsive rows, and the original assertions passed locally. The first PR attempt on the corrected tree hit a 15-second deadline while loading the loopback home page. The unchanged test passed locally in Debug, and the same hosted head was rerun without changing the deadline or assertions. [Initial hosted layout failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47167012835) · [Hosted timeout attempt](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47169477858/attempts/1)

The focused local set passed 36 Release tests and 97 JavaScript tests. The follow-up passed four Release tests for the three Settings text scales and an in-flight FFprobe file change. The file verification exercised a real deny-read ACL and an isolated SUBST alias, release and retry from the same reference. A held probe rejected timestamp changes, blocked renaming through its read lease, and preserved completed status and media bytes.

The priority admission rule is `H,H,H,H,N,N,L` and skips empty or ineligible lanes. The fairness guarantee is for eligible work at the front of a lane and is measured in admissions. Pause, due time, pace and storage gates can defer admissions. Jobs keep their persistent priorities and scheduled times after restart. The lane cursor starts a new cycle. All 20 priority, queue admission and VOD schedule regression cases passed in a dedicated selection. [Web Remote and regression evidence](development/web-remote-completion.md)

## Integration and CI

| PR | Qualified source head or candidate | Hosted checks |
| --- | --- | --- |
| [#58 Process retention](https://github.com/ProGraMajster/ModernTubeDownloader/pull/58) | `01c30fc` · merged as `7a4a51a` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47163932865) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47163946153) |
| [#59 History relinking](https://github.com/ProGraMajster/ModernTubeDownloader/pull/59) | `b6c6645` · merged as `38acb01` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47166117762) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47166135238) |
| [#60 Web Remote and verification](https://github.com/ProGraMajster/ModernTubeDownloader/pull/60) | `3cd198f` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47169465669) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47169477858) |
| [#61 Contextual troubleshooting](https://github.com/ProGraMajster/ModernTubeDownloader/pull/61) | `120e14c` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47171871563) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47171884981) |

Integration requires terminal success for the exact current candidate and a merge tree equal to the qualified source tree. The PR links record subsequent integration state. The development integration target is `work/issue-8-modernformsnext-1.12.0`.

## Remaining work

No separate product feature is scheduled here for the listed Stage 6A.3 paths. The audit keeps #23 blocked on its incident cause, #19 outside scope and #20 open for release qualification. Stage 6B retains the visual work in the UI/UX audit. Stage 7 retains native real-media, true phone/LAN reconnect, clean Windows without global .NET, physical accessibility, installer restart and a dedicated-session UI soak. The original Stage 3 FAIL and partial metrics retain the user's deliberate interruption. Neither stage started as part of this work. [Milestone audit](MODERNTUBEDOWNLOADER-1.4.0-ISSUES-AUDIT.md) · [UI/UX audit](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) · [Release qualification checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)
