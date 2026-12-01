# ModernTubeDownloader 1.4.0 — Stage 6A.2 report

## Baseline

Development started at `69a6a71331616a5c620027dde8fa953032542ca8`. PRs #41 through #45 are merged. Both hosted checks for the integration commit succeeded. The pinned development stack is ModernFormsNext 1.12.1, .NET 11, C# 15, and Windows x64 self-contained `1.4.0-dev.1`. The current public tag is `v1.3.2`. [Development branch CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716688089) · [Integration PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716703691)

## Work status

| Issue | Status | Evidence or next acceptance boundary |
| --- | --- | --- |
| #10 Smart Queue | PARTIAL | Persistent priority, scheduler fairness, and paged bulk selection and commit. Applying a named preset and remote priority controls depend on #11 and #17. Native accessibility remains part of Stage 7. |
| #11 Named presets | PENDING | Build durable presets, verified effective options and all application routes. |
| #12 History location audit and relinking | PENDING | Establish file identity and a recoverable checkpoint across both stores. |
| #13 FFprobe verification | PENDING | Implement bounded read-only verification and persist its result separately. |
| #14 Scheduled VOD | PENDING | Extend queue admission and the existing clock contract with durable UTC due times. |
| #15 Command palette | PENDING | Route the shared palette to canonical handlers and validate keyboard ownership. |
| #16 Troubleshooting | PENDING | Link the evidence and safe actions from each failed workflow. |
| #17 Web Remote | PARTIAL | Stage 6A paging for VOD remains in place. Extend it after the queue and preset contracts. |
| #22 Startup decisions | PARTIAL | Existing guarded installer retained. Remaining foreground decisions are tracked in the issue. |
| #6 Process API | PARTIAL | Existing tree containment retained, with the remaining evaluation scenarios tracked in the issue. |

## A — Queue priority and bulk actions

One in-memory scheduler turn implements the repeating admission sequence High, High, High, High, Normal, Normal, Low. Vacant lanes are skipped. A continuously eligible Low job at its lane head receives a slot in at most seven admissions, and earlier jobs in the same lane retain FIFO or manual order. The turn restarts when the queue is loaded. Priority and queue order survive reload. Existing jobs default to Normal.

Both downloads layouts open the same Queue actions dialog from the queue menu. Its own status filter selects at most 30 visible rows per page. Page selection and selection of all filtered results are explicit. The preview records exact identities, positions, eligibility and skipped reasons. Confirmation rechecks the approved set within the queue. An admitted job retains its worker ownership through checkpoint completion. Bulk actions write one candidate checkpoint before publishing changes to the runtime queue, preserving active worker references. Global pause affects the whole queue. Record removal leaves media on disk.

Targeted Release validation covered scheduler order, all existing queue processor and recovery tests, 2,700 mixed legacy jobs, stale selection, an in-flight write, a failed write, playlist projection and all locale catalog formats. The test selection passed 65/65. Hosted checks and any remaining functional criteria are linked from each implementation PR.

## Stage 6B and Stage 7

The [UI/UX audit](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) and [release qualification checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md) remain the records of remaining presentation and native work. The original Stage 3 soak remains incomplete. Stage 7 retains the isolated Windows sessions, real downloads and installer acceptance.
