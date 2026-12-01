# ModernTubeDownloader 1.4.0 — Stage 6A.2 report

## Baseline

Development started at `69a6a71331616a5c620027dde8fa953032542ca8`. PRs #41 through #45 are merged. Both hosted checks for the integration commit succeeded. The pinned development stack is ModernFormsNext 1.12.1, .NET 11, C# 15, and Windows x64 self-contained `1.4.0-dev.1`. The current public tag is `v1.3.2`. [Development branch CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716688089) · [Integration PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716703691)

## Work status

| Issue | Status | Evidence or next acceptance boundary |
| --- | --- | --- |
| #10 Smart Queue | PARTIAL | Persistent priority, fair admission and local bulk commands with named presets. Web Remote priority controls and native accessibility remain open. |
| #11 Named presets | IMPLEMENTED IN PR | CRUD and application in video, playlist, Batch and Queue actions. Further qualification includes native accessibility, full-format playback, and real download and retry. Web Remote selection is tracked under #17. |
| #12 History location audit and relinking | PENDING | Establish file identity and a recoverable checkpoint across both stores. |
| #13 FFprobe verification | PENDING | Implement bounded read-only verification and persist its result separately. |
| #14 Scheduled VOD | PENDING | Extend queue admission and the existing clock contract with durable UTC due times. |
| #15 Command palette | IMPLEMENTED IN PR | Shared Classic and Modern palette, configurable shortcut, localized search and existing action handlers. Native IME and focus validation remain for Stage 7. |
| #16 Troubleshooting | PENDING | Link the evidence and safe actions from each failed workflow. |
| #17 Web Remote | PARTIAL | Stage 6A paging for VOD remains in place. Extend it after the queue and preset contracts. |
| #22 Startup decisions | PARTIAL | Existing guarded installer retained. Remaining foreground decisions are tracked in the issue. |
| #6 Process API | PARTIAL | Existing tree containment retained, with the remaining evaluation scenarios tracked in the issue. |

## A — Queue priority and bulk actions

One in-memory scheduler turn implements the repeating admission sequence High, High, High, High, Normal, Normal, Low. Vacant lanes are skipped. A continuously eligible Low job at its lane head receives a slot in at most seven admissions, and earlier jobs in the same lane retain FIFO or manual order. The turn restarts when the queue is loaded. Priority and queue order survive reload. Existing jobs default to Normal.

Both downloads layouts open the same Queue actions dialog from the queue menu. Its own status filter selects at most 30 visible rows per page. Page selection and selection of all filtered results are explicit. The preview records exact identities, positions, eligibility and skipped reasons. Confirmation rechecks the approved set within the queue. An admitted job retains its worker ownership through checkpoint completion. Bulk actions write one candidate checkpoint before publishing changes to the runtime queue, preserving active worker references. Global pause affects the whole queue. Record removal leaves media on disk.

Targeted Release validation covered scheduler order, all existing queue processor and recovery tests, 2,700 mixed legacy jobs, stale selection, an in-flight write, a failed write, playlist projection and all locale catalog formats. The test selection passed 65/65. Hosted checks and any remaining functional criteria are linked from each implementation PR.

[Queue priority and bulk actions PR #46](https://github.com/ProGraMajster/ModernTubeDownloader/pull/46) · [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721098279) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721111671)

PR #46 was integrated as `9f22c5f0b295a96db4ab808a0b44f537e0f2bed0` after both runs succeeded on the PR head. [Development merge CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46724758257)

### Named download presets

[Named download presets PR #47](https://github.com/ProGraMajster/ModernTubeDownloader/pull/47)

The shared catalog saves up to 100 presets with stable IDs and schema version 1. The resolver applies global settings, then a named preset, then explicit job options. Video and playlist show effective values before application. Batch stores a separate snapshot with the selected list, preserves an explicitly saved destination, and retains per-row format overrides. Existing Batch metadata uses its recorded destination until the user explicitly edits it. Queue bulk application excludes claimed, active and retry/recovery jobs. Prepared downloads keep their output flags and chosen directory across retries, even after catalog changes. Existing file conflicts use the non-overwriting path for presets.

Release qualification covered 143 queue, Batch, localization, presentation and dependency tests. The 16-case focused qualification passed again after pinning the preset actions to the dialog footer. Tests retained explicit Batch destination and row options on reopen, rejected invalid catalog writes and checked existing job options after preset deletion. The 2,700-record queue round trip took 173 ms in this run and the 1,300-record Batch test took 29.5 s, including analysis, checkpoints and reconciliation. These are isolated test durations. The Stage 3 benchmark remains qualified separately.

| TestHost render | Classic | Modern Dashboard |
| --- | --- | --- |
| Named presets | [Classic](stage-6a2/named-presets-classic.png) | [Modern Dashboard](stage-6a2/named-presets-modern.png) |
| Queue actions | [Classic](stage-6a2/queue-batch-classic.png) | [Modern Dashboard](stage-6a2/queue-batch-modern.png) |

The screenshots show synthetic data with Polish labels. Native window focus, screen readers and physical DPI require the isolated Stage 7 session.

## C — Command palette

The shared palette opens from the window caption or the configured window shortcut. Ctrl+K is the default. Ctrl+Shift+K and disabled are supported. Filtering uses localized names and aliases. The Settings subpalette reuses the established control metadata and reveal path in both shells. History search focuses the current History view. Navigation, diagnostics and the update check call their existing actions. Commands recheck availability before execution.

77 targeted Release tests passed. TestHost covered both shells, shortcut changes, search and keyboard selection, Escape focus restoration, safe command availability and exact Settings option reveal. The native IME and accessibility paths still require an isolated Windows session.

## Stage 6B and Stage 7

The [UI/UX audit](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) and [release qualification checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md) remain the records of remaining presentation and native work. The original Stage 3 soak remains incomplete. Stage 7 retains the isolated Windows sessions, real downloads and installer acceptance.
