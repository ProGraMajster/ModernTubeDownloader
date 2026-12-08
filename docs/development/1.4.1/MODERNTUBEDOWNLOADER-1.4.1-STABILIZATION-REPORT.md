# ModernTubeDownloader 1.4.1 stabilization

Assessment date: 2026-12-08. Release readiness: **blocked pending qualification**.

## Repository and plan

`master` and GitHub `origin/master` agreed at `c8a9d14` after fetch. The two commits beyond the released 1.4.0 source add Polish release documentation. There were no open PRs at the start. The implementation uses `work/1.4.1-stabilization` in the main checkout. The local maintenance file and the two existing worktrees were preserved. The 1.3.2 and 1.4.0 source commits are `378d0bba96df98be3a99192f89095d5f333bd990` and `6972390e566e50fab375c0c93fc75df324b389ec`.

The tag-to-tag diff covers 339 files, 27,800 insertions and 1,657 deletions. The transition moved from .NET 10 to bundled .NET 11, pinned ModernFormsNext 1.12.1, added startup update admission and installer presentation, added Batch recovery and diagnostic evidence, split Organizer source analysis from destination revalidation, introduced named presets and the command palette, and added managed tool retention. Published assets and current source were checked independently.

The [1.4.1 milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/2) sequences updater compatibility and recovery [#96](https://github.com/ProGraMajster/ModernTubeDownloader/issues/96) before package qualification. The palette [#97](https://github.com/ProGraMajster/ModernTubeDownloader/issues/97), missing Batch manifests [#98](https://github.com/ProGraMajster/ModernTubeDownloader/issues/98), Batch input/timeout/export [#91](https://github.com/ProGraMajster/ModernTubeDownloader/issues/91), [#92](https://github.com/ProGraMajster/ModernTubeDownloader/issues/92), [#93](https://github.com/ProGraMajster/ModernTubeDownloader/issues/93), and Organizer preset qualification [#90](https://github.com/ProGraMajster/ModernTubeDownloader/issues/90) can be verified independently. Cross-module and physical qualification follows the targeted fixes under [#8](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8), [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9), [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23), [#78](https://github.com/ProGraMajster/ModernTubeDownloader/issues/78), [#79](https://github.com/ProGraMajster/ModernTubeDownloader/issues/79), [#86](https://github.com/ProGraMajster/ModernTubeDownloader/issues/86) and [#88](https://github.com/ProGraMajster/ModernTubeDownloader/issues/88). #96–#98 were opened for this audit. #23 is the existing journal replacement denial investigation.

## Field diagnostic sessions

All ten JSONL files parsed. The 934 records consist of 8 Trace, 352 Debug, 536 Info, 34 Warn and 4 Error records. The table uses abbreviated session IDs and Central European Time (UTC+01:00) on 2026-12-07. The private source files, paths, raw records and profile remain outside the repository.

| Session | Version | Events | Time | Observed outcome |
|---|---|---:|---|---|
| `c2a8e542` | 1.3.2.0 | 45 | 19:27:50–19:28:47 | Prior installer result failed at 19:27:53.059 (`2052fda9`). History loaded and shutdown completed. |
| `ece903ef` | 1.3.2.0 | 51 | 19:29:02–19:31:05 | Startup, Batch recovery warnings and normal shutdown. |
| `c6761c8d` | 1.3.2.0 | 66 | 19:31:13–19:32:25 | Release checks, download, parent shutdown and updater handoff. |
| `764e07a1` | 1.3.2.0 | 58 | 19:32:46–19:35:48 | Matching updater operation failed. Settings, Queue and History persisted at shutdown. |
| `9520ed74` | 1.4.0 | 1 | 19:37:37.927 | Startup recovery denied, operation `3813c607`. |
| `f10ed4a0` | 1.4.0 | 1 | 19:37:48.858 | Startup recovery denied, operation `4ec40eb7`. |
| `d0d40a23` | 1.4.0 | 1 | 19:37:57.870 | Startup recovery denied, operation `0053121e`. |
| `c8f20a63` | 1.4.0 | 1 | 19:38:02.905 | Startup recovery denied, operation `0bfffcff`. |
| `00af89a7` | 1.4.0 | 150 | 19:40:39–19:53:58 | Startup completed. Organizer opened and closed. Normal shutdown. |
| `b06076a6` | 1.4.0 | 560 | 19:54:18–20:23:05 | Startup, History filter, Organizer validation and previews, Batch import and analysis. Last record is a tool event. |

The captured environment was Windows 11 build 22631, i7-10700K, Radeon Pro 5500 XT, 23.85 GiB RAM, 5120 × 2880 at 216 DPI, a non-elevated x64 process and 3,373 History entries. The successful 1.4.0 sessions report ModernFormsNext NuGet 1.12.1 and bundled .NET 11. The assembly version printed for ModernFormsNext is 1.12.0.0, which is independent of the package version.

## Updater and startup recovery

- At 19:31:53.693 download operation `6cc1bed7` started. Checksum verification completed at 19:32:07.000 and extraction of 823 files at 19:32:08.357. Transfer completed with 154,171,304 bytes, the size of the official x64 ZIP.
- Handoff `6badcdf4` was requested at 19:32:24.668 and started at 19:32:25.028. The next 1.3.2 GUI reported `Updater.Result.Failed` for that same operation at 19:32:49.780. Code 0 is the restart-unconfirmed flag being clear and context 0 is unknown recovery. The result consumer also emits these counters if the child has no result. There is no child terminal record with the primary installation exception in the supplied export.
- The four 1.4.0 startup records are `Application.Recover.Denied`, `InvalidData`, HRESULT `0x80131501`. `VerifyStartupInstallation` runs before normal services. A syntactically readable but incomplete or invalid transaction envelope can produce that exception. A synthetic incomplete journal reproduced the same denial in the **published 1.4.0 executable** on an inactive Windows desktop. Its journal and synthetic History hashes were preserved. A stopped transaction, a mismatched journal installation path, and the original updater failure remain separate questions.
- In the old installer `WaitForParentAsync` rejects a live PID with a different process start time. A disappeared parent is allowed to be gone. A startup-initiated request additionally requires its exact commit token. The shipped 1.3.2 installer has no `VerifyProductVersion` call. 1.4.0 verifies the PE product version after checksum and extraction when the request declares one. The 1.3.2 GUI's Polish `Updates.InstallFailed` says the installation state could not be verified and refers to the update log. The 1.4.0 Polish `Startup.Recovery` says to preserve recovery files and extract a full package into a new directory. Neither records the exact wording seen by the user. Package product-version rejection, PID reuse and #23 access denial remain unproven for this incident.
- Released 1.3.2 uses `Global\ModernTubeDownloader.Update.<hash>`. 1.4.0 uses `GlobalModernTubeDownloader.Update.<hash>`, with no namespace separator. The updater and startup guard now acquire both names, in the same order, and release both on failure. This coordinates a 1.4.1 participant with either released family. Pre-existing 1.3.2 and 1.4.0 executables retain their own behavior. Journal schema writes remain compatible. Older incomplete journals lacking original hashes are retained for manual recovery.
- The current installer logs expected and detected version strings only when they pass the bounded version grammar. It identifies lock and journal failures and keeps child operation correlation. Startup classifies invalid, incomplete, unreadable and mismatched journals. Missing result files produce an explicit unavailable event. These additions use the existing bounded redacted logging pipeline.
- A real, non-elevated 1.3.2 helper updated into 1.4.0 from the public assets in a new isolated installation with spaces and Unicode. The helper waited for the controlled parent, returned success and wrote a completed journal. All 823 candidate paths matched their archive SHA-256 values. A synthetic installation file and the isolated profile sentinel retained their hashes. The clean-path success establishes a supported transition under those conditions. The original field installer failure remains unresolved.

Use the [manual recovery guide](UPDATE-RECOVERY.md) for a blocked installation. Do not copy a package over the affected folder.

### Candidate package qualification

Source `db9197aa270d8ca32192f7478658a95ed0b9cf11`. The local self-contained x64 ZIP has 823 entries, 154,180,403 bytes and SHA-256 `e661b2706f82754124aad7d0d544fa8637dd11646f98cee884a12dcfd6c21e46`. All four [published](https://github.com/ProGraMajster/ModernTubeDownloader/releases) source ZIPs matched their official checksum files. Each archived helper waited for a live controlled parent and installed into an isolated directory containing spaces and Polish characters on Windows 11 build 26300 with a non-elevated token.

| Published source | Exit code | Candidate payload | Installation sentinel and external synthetic profile sentinel |
|---|---:|---|---|
| 1.3.0 | 0 | 823/823 SHA-256 matches | Preserved |
| 1.3.1 | 0 | 823/823 SHA-256 matches | Preserved |
| 1.3.2 | 0 | 823/823 SHA-256 matches | Preserved |
| 1.4.0 | 0 | 823/823 SHA-256 matches | Preserved |

The released 1.3.2 updater automatically restarted the candidate on an inactive Win32 desktop and reported `restartPending: false`. The restarted application read 3,373 History rows and loaded coreclr and hostpolicy from its own bundled .NET 11 runtime. All 21 checked synthetic History, Queue, LIVE and Batch files kept their original hashes. An earlier candidate built before the final presentation changes exercised sharing rollback with the released 1.4.0 updater: all 823 original files matched, the journal completed, and retry after releasing the handle installed all 823 candidate files. A real-journal fixture with an interrupted, marked executable write recovered and installed again with both the released and candidate helpers. An incomplete legacy journal without hashes was retained and the helper refused to proceed. Negative fixtures rejected a wrong checksum, wrong parent start time and wrong expected product version while preserving source bytes. The candidate helper logged expected `1.4.2`, detected `1.4.1`, and the same operation ID across its validation and result records. Qualification on an OS without a global .NET installation and actual detached/full storage remains open.

## Batch Import

Each of the six normal starts reports four opened recoverable/unfinished sessions and four unreadable candidates. `Batch.Recover.Failed` code 1 means missing `session.json` in both tags. `Items` counts opened sessions and `Errors` counts unreadable ones. 1.3.2 logs each failure, while 1.4.0 logs once per error reason plus a summary. This accounts for all 24 Batch warnings. Neither the observed payload nor source diff supports a schema-version diagnosis. The preserved Batch files are required to distinguish an abandoned import from later manifest loss.

In 1.4.0, recovery inspection can read validated base rows from `entries.jsonl` or `entries.tmp` without a manifest, offer export, and retain the original. It will not resume an unverified queue handoff. The missing-manifest, interrupted journal, malformed data, concurrent queue and storage regressions are covered by isolated fixtures. A malformed CSV header now enters the rejected-import path. Export stages output beside the destination, publishes a completed file without overwriting an existing file and passes the active operation token. Analysis distinguishes a row deadline from outer cancellation.

At 20:13:21.336 Batch imported 350 rows (`98736a4f`, 26 ms). Analysis began at 20:17:01.143 (`6d34f1c5`) and has no terminal event in the capture. The 67 matching metadata invocations have a mean duration of 5,368 ms and sum of 359,665 ms (range 4,954–5,888 ms). The tool operation intervals in the capture are consistent with one active row at a time. A serial extrapolation is 31.3 minutes before other overhead. A single import worker is the default, and the source dispatches 1–8 workers using a shared cursor. The capture has no configured worker count. New diagnostics report the configured count and peak concurrency, with completed rows counted only after persistence. The Batch view reports completed, waiting, active and failed analyses and estimates remaining time from completed per-row durations at observed concurrency. A paused run suppresses the estimate. The separate queue transfer estimate remains under #88. Simulated analysis avoids requests to external services.

The workflow uses bounded import parsers, separate metadata files, pausable workers, append-only row updates, persistent queue reconciliation and paged views. Manual selection and action filters are applied to the session according to their existing contract. The hot path still writes analysis transitions per row and refreshes the projection of the session when its revision changes. The field trace cannot attribute the observed memory increase to either mechanism.

## Organizer

- At 20:08:01 operation `5632fdb5` failed output-root validation; at 20:09:03 `c86c8f5d` failed scan-root validation, planning and preview. `Validate.Unavailable` records drive type `NoRootDirectory` and a failed root-attribute probe. In `Validate.Failed`, code 1 means drive unavailable, context 3 means the output root, and context 1 means the scan source. `DirectoryMissing` is the underlying exception. The 1.4.0 app already distinguishes unavailable drive from missing folder in its localized UI. The hardware cause and exact affected paths are absent from this export.
- At 20:10:58–20:10:59 operation `0c0e94c0` scanned 202 files, including 101 media and 101 sidecars, for 350 list rows, with 0 verified and 350 missing. Scan, matching and total preview took 24, 976 and 1,189 ms. Later preview `2eb2169a` reused the plan without a scan (127 ms). Explicit reanalysis `7bb6fa9e` scanned again and returned the same counts. These counts do not establish that the library contained matching identities. The scan had no ownership or media evidence for the 350 URLs in the supplied data.
- The matcher binds canonical source identity based on History or completed Queue paths and qualifying adjacent sidecar URL/ID, then checks requested range, container, quality and canonical provenance. It never uses a similar name alone to authorize a move. An actual source bug in #90 used raw row quality for Organizer matching when Batch had resolved a named-preset override. Matching, duplicate classification and subsequent move validation now use the same effective quality. The regression covers a wrong 720p variant, a valid 1080p variant and an explicit 720p override.
- Destination-only revalidation is already implemented in 1.4.0 under #64. It retains verified source IDs, media hashes and manual evidence, checks target conflicts again and invalidates the previous actionable plan. #65 implements filtered/cross-page review and all-verified moves, and #66 is missing-media handoff. Existing move tests cover hash checks, retained originals on failed copy, no overwrite, durable recovery, Undo and canonical reference updates. UNC and network destinations are outside the current local-drive contract. Physical removable-volume removal, letter changes and full-disk behavior remain separate qualification cases.

## Palette, DPI and framework

The published 1.4.0 palette reproduced the reported layout at native 216 DPI on the virtual 5120 × 2880 monitor. Its 1530 px HWND contained a list still reporting its default 120 logical pixels in UI Automation, and the search and results overlapped. The app registered `SizeChanged` after adding the fill panel and had no first-layout call. 1.4.1 lays out before first reveal and again on logical-size and text-scale changes. It hides managed and system chrome, focuses search and restores prior focus on dismissal. The shortcut editor moves to Personalization. The test host covers the initial viewport, 100–300% simulated render scale, keyboard actions and both shells.

The native test also isolated a framework defect independent of the app layout. A minimal ModernFormsNext 1.12.1 app with one button and a `CenterParent` dialog on mixed-DPI displays was offset by 1,461 × 539.5 physical pixels. The framework centered the owner's client size using the new dialog's initial scale. This is tracked in [ModernFormsNext #627](https://github.com/ProGraMajster/ModernFormsNext/issues/627), which includes the minimal source and native reproduction steps. The app maps the centered position through the owner's existing `PointToScreen` transform. It uses the same stable ModernFormsNext package and has no hard-coded monitor scale.

The final package's native 216 DPI palette had a 1265 × 882 px owned HWND and a 528 logical-pixel results list (1188 device pixels). The center differed by 0 × 1 px from the measured owner. On the 96 DPI monitor the center differed by 0.5 × 0 px. The 225% screenshot shows search focus, visible list selection, and no title bar or minimize or maximize buttons. The window had an owner and no separate app-window taskbar flag. Physical monitor configurations, taskbar auto-hide, OS DPI changes while the modal is open and full screen-reader qualification remain open under #8, #78 and #86.

## Memory, retention and migration

| 1.4.0 field sample | Working set | Private bytes | Managed heap |
|---|---:|---:|---:|
| 19:54:20.524 | 163 MiB | 75 MiB | 23 MiB |
| 19:59:58 | 434 MiB | 331 MiB | 40 MiB |
| 20:09:58 | 605 MiB | 480 MiB | 42 MiB |
| 20:19:50 | 1,058 MiB | 936 MiB | 98 MiB |
| 20:23:00.522 | 1,057 MiB | 933 MiB | 82 MiB |

Peak working set was 1,100 MiB. Over 28m40s of sampling, handles rose from 548 to 859 and threads fell from 24 to 19. Total managed allocation was about 11.02 GiB, and cached thumbnails occupied 6.62 MiB against a 32 MiB logical budget. Growth was already present before the Organizer preview and Batch analysis. The counters do not isolate Skia surfaces, native heap ownership or an idle plateau. New GDI and USER object counts and tracked child counts help classify future runs. These are aggregate samples at the existing cadence, with no forced collection.

Both retention operations completed with five items, zero retired bytes and zero errors. They do not prove the old 9 GB still existed or that those files were eligible for automatic deletion. Ownership metadata, active leases, pinned versions and verified FFmpeg/FFprobe pairs constrain local deletions. Unproven legacy payloads are reserved for manual review.

`Migration.Load.Completed` covers experience storage. The snapshot's `setup: InProgress` is the onboarding marker. Its `existingProfile: true` profile takes the existing-user branch and does not resume fresh setup from that marker. Settings, History and LIVE are readable in the snapshot. Confirming why the marker was written requires the profile's experience record. All six normal starts read exactly 3,373 History rows. The last session reported a 4 ms History match over 3,373 rows in its service metric. UI timing also includes input debounce and rendering.

## Controlled performance measurements

The Release Batch probe ran in a new local synthetic profile per row count with four workers, immediate fake metadata and the real session persistence path. It checks each result from the reopened store and verifies that no jobs entered the queue. The pre-publication app keeps the explicit flush-to-disk before raw JSON publication and removes redundant write-through buffering for the temporary file. The before/after points are single observations from the same development machine and should be treated as indicative.

| Rows | 1.4.0 analysis + persistence | 1.4.1 analysis + persistence | 1.4.1 import | 1.4.1 reopen | Last page | 1.4.1 private bytes at end |
|---:|---:|---:|---:|---:|---:|---:|
| 10 | — | 47 ms | 113 ms | 15 ms | 0.68 ms | 19.2 MiB |
| 100 | — | 193 ms | 103 ms | 15 ms | 0.68 ms | 35.6 MiB |
| 350 | 846 ms | 632 ms | 110 ms | 17 ms | 0.71 ms | 36.6 MiB |
| 1,000 | 2,658 ms | 2,043 ms | 110 ms | 31 ms | 0.75 ms | 38.0 MiB |
| 5,000 | — | 11,353 ms | 129 ms | 71 ms | 1.52 ms | 46.1 MiB |
| 10,000 | — | 21,999 ms | 161 ms | 132 ms | 1.93 ms | 56.5 MiB |

The controlled History test opened 3,373 records, filtered and switched between Downloads and History 15 times in Modern Dashboard using the test renderer. Time to first History view was 1,284 ms on 1.4.0 and 622 ms on 1.4.1. Filter control to settled view took 96 and 89 ms. Private bytes after navigation were 113.1 MiB and 123.5 MiB. Managed heap after navigation was 52.9 MiB and 31.9 MiB. The measurements do not establish an improvement or regression in native rendering or a fix for the reported memory growth.

The native 1.4.0 idle reference captured 30 seconds of managed GC EventPipe events on an inactive desktop. With 3,373 synthetic History rows, private bytes sampled at approximately 102.7, 99.5 and 99.8 MiB. Windows reported both a 1920 × 1080 monitor at 96 DPI and a virtual 5120 × 2880 monitor at 216 DPI. An initial candidate showed 93 additional GDI objects and about 30 additional USER objects after 30 native palette cycles and a short idle period.

A minimal ModernFormsNext 1.12.1 reproduction isolated resource ownership in `Form.Image`. In 30 modal cycles, the control case went from 56 to 62 GDI objects and 53 to 53 USER objects. Assigning the same bitmap to each new modal produced 63 to 159 GDI objects and 57 to 87 USER objects. The backend creates an `HICON` without retaining it for destruction. The minimal source and measurements are in [ModernFormsNext #628](https://github.com/ProGraMajster/ModernFormsNext/issues/628). The titleless palette no longer assigns an unused native icon and still explicitly disposes its control tree. The final package kept 74 GDI objects across 30 open/Escape cycles, with USER counts of 64 to 66 and private bytes of 721.3 to 721.9 MiB. The native run resized its owner during the DPI transition, so these absolute values are not comparable to the hidden idle reference. Other branded dialogs await the framework ownership fix. This establishes the source of the per-dialog handle growth, while the field workload's sustained private-memory growth remains under investigation.

## Qualification and handoff

Initial focused run: aborted after 144 passes due to an off-dispatcher test click during an animated page switch. The fixture invokes the click on the ModernForms dispatcher now. The subsequent focused run passed 41/41. The initial local full Debug run ended after 1,384 passes when the 10,000-row I/O performance case exceeded the test host's three-minute inactivity budget alongside the suite. The workload now runs as a standalone probe and passed all six sizes. The restarted local suite passed Debug 1841/1841, Release 1841/1841 and JavaScript 97/97 on the implementation before the final centering and Batch status refinements. Focused validation of those refinements passed 92/92.

The [first exact-head hosted PR run](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/48122325574) passed 1839/1841 Debug tests. It exposed an incomplete locale catalog for the Batch analysis summary and a sharing failure during release-notes fixture teardown. The Batch summary now has entries in all 16 catalogs. Application shutdown drains admitted release-note work, closes admission to later fetches and bounds cache replacement retries to transient Windows sharing and lock errors. The test evidence does not establish who held the temporary file. The fixes passed 60/60 focused tests with all locale placeholders checked and a controlled pending-fetch shutdown regression. The updated package hygiene check passed with 823 entries. The [qualification checklist](RELEASE-QUALIFICATION-CHECKLIST.md) records the remaining release gates. [Release-notes issue #101](https://github.com/ProGraMajster/ModernTubeDownloader/issues/101)

Publication remains blocked by the long-running native memory investigation and the incomplete physical and fault matrix. The field update failure and the contents of the old journals were not recovered. Organizer can retry interrupted move journals individually after review. Collective review and retry of multiple move journals is tracked in [#99](https://github.com/ProGraMajster/ModernTubeDownloader/issues/99).
