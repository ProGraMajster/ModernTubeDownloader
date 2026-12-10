# ModernTubeDownloader 1.4.1 — first manual test follow-up

The reported session used `d036f634284ae749ba5284f6d1d5bcff3ba47dbb`. This follow-up stays within draft PR #100 and the 1.4.1 feature freeze. Windows x64 continues to use the published ModernFormsNext 1.12.1. The original bundle stays local. [Draft PR #100](https://github.com/ProGraMajster/ModernTubeDownloader/pull/100)

## Organizer

The original scan processed 209 files, including 106 recordings. Identity was available for 103 recordings, of which 102 were outside the list. One row matched, 117 lacked a verified match and four duplicated earlier rows. All 117 were previously blocked because the review used one flag for both unidentified files and incomplete storage reads.

The review now shows confirmed absence, potential absence, available or queued media, rows requiring attention and unidentified recordings with the locally visible reason. Duplicate rows appear in the summary and filter. The potential rows start unselected. The user selects rows and acknowledges the risk of downloading existing media again. Organizer rereads the file-backed list, scans the source again, validates the selected destinations and checks current History and Queue evidence. Any changed eligible data requires a new review. A failed disk scan or unavailable store blocks preparation. The handoff creates or reopens a paused Batch session and leaves the download queue and media files untouched.

Code 8 identifies a forbidden path. The earlier log records one source rejection (context 1) and one destination rejection (context 2). The old launcher placed its download folder under the protected application profile. The updated launcher places `Pobrane` and `Uporzadkowane` in a separate test directory and keeps the application's protected working folder in the profile. Organizer identifies the field and the protected-folder cause, clears corrected errors and shows completion after analysis. The existing journal recovery and file safety rules still apply. [Issue #106](https://github.com/ProGraMajster/ModernTubeDownloader/issues/106)

## Batch Import and Diagnostics 2.0

The original bundle contains 826 events, with 68 warnings, 20 errors and no reported lost or malformed records. Batch analyzed 118 unique rows with one worker in 505,491 ms. The tool completed 98 metadata calls and returned 13 authentication-required and seven unavailable results. The 20 extra application errors came from the generic logger in the Source Check exception handler. Tool events carry the Batch row operation, and failed Batch rows now preserve the typed tool reason and link to their analysis. Malformed metadata and other unexpected application failures record a scoped Error with sanitized exception data. Authentication and cookie policy are the same.

Missing-media review and revalidation emit counts, coverage and consent with linked plan and review identifiers. The events contain no URLs, file names or paths. The offline integration test covers the original Batch outcome mix and a separate malformed response. [Issue #107](https://github.com/ProGraMajster/ModernTubeDownloader/issues/107)

The ZIP session matches the local log in a profile with the original launcher's `d036f63` marker. Support Mode started before application startup with the expected 30-minute duration. The local onboarding record shows that the upgrade choice was applied, and the first settings save was recorded at 15:48:33. The export reads current settings during ZIP generation. Both the ZIP and the local profile after shutdown show automatic checks and installation on startup enabled, with mode `InstallOnExit`. The upgrade wizard can save all three preferences. The five successful settings saves before export do not record which fields were changed. The evidence confirms the launcher profile, and the exact command and initial values are unavailable. The new load/save records include the two booleans, update mode and isolated QA profile flag. No raw settings or profile path are added to the export.

## Memory and performance

The ZIP shows 100 samples over 17 minutes 26 seconds after the first sample. From first to last sample, Private Memory was 53.5 → 317.0 MiB, Working Set 125.9 → 464.8 MiB, Managed Heap 15.9 → 57.5 MiB, GDI 47 → 310, USER 32 → 202 and process handles 595 → 1,158. Peak sampled Private Memory and Managed Heap were 484.1 and 236.1 MiB. The final cumulative allocated counter was 38.12 GiB, with 2,209 Gen 0, 178 Gen 1 and 63 Gen 2 collections. The peak interval rate was 214.0 MiB/s. Allocations between samples were 5.13 GiB before Batch analysis, 23.85 GiB during it and 9.13 GiB afterwards. Boundary intervals can include work from both phases. The exported timeline has bursts outside analysis and before the first export. These counters establish substantial allocation churn and higher retained resources at the last sample. They cannot attribute native ownership or prove a leak.

The bounded comparison uses EventPipe GC allocation ticks on an inactive Win32 desktop, with the Modern Dashboard, simulated 216 DPI, empty history and 122 synthetic metadata calls through a real fake-tool process. Large sampled application allocations included buffering in the atomic metadata writer and reading the row journal tail. The changes reduce those buffers and use stack memory for the backward search while preserving validation and the atomic publication and flush checks. External-tool memory is excluded from the parent-process trace. Tool output reader allocations and framework text, layout and drawing are separate sampled costs. The fixture has no representative thumbnail or real remote metadata load. The long field workload is still tracked under #9. [Issue #9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9)

The comparison uses the `d036f63` package and an optimized Release build with the same buffer changes and packaged dependencies. The post-change runs added a view-switch and dialog cycle after Batch, so compare the 10–40 second Batch interval and the two write stacks, with results rounded to MiB.

| Sampled allocations | Standard before → after | Support before → after |
|---|---:|---:|
| 10–40 seconds inside Batch | 45.1 → 24.7 | 44.3 → 24.0 |
| Atomic metadata writer | 24.9 → 3.2 | 25.1 → 2.3 |
| Journal tail validation | 16.8 → 0.8 | 16.8 → 1.1 |
| Whole 60-second trace | 105.5 → 123.2 | 105.2 → 123.0 |

Final Private Memory was 747–748 MiB before and 788–790 MiB after the extra UI cycle in the traced process. Final GDI was 77 before and 80 after, USER was 62–64 across the four runs, and process handles ended at 628–630 before and 645–649 after. These short captures under trace and UI automation differ in workload and are insufficient to establish a native-resource plateau. The reduction in attributed Batch allocations is reproducible in both logging modes. The field allocation bursts and longer-term retained growth remain open. No forced collections were used.

## Temporary data

The prior cleanup inventory lists 39 isolated scratch directories and 40,730,458,665 logical bytes (37.93 GiB). The automatic review had rejected the recursive removal. Those directories and the original logs were kept. The local `scratch-inventory.csv` records each absolute path, measured size and test purpose. This follow-up separately removed 519,288,245 logical bytes from two new staging directories after verifying their equivalence to the retained program and symbols. Free volume space increased by 518,737,920 bytes during that operation. The tracing comparison reused existing dependencies through same-volume hard links and a separate application assembly.

## Qualification and manual kit

The focused regressions cover the original 122/106 fixture, duplicate detection, selecting a subset with explicit consent, paused session reuse, locked sidecars, damaged History, and changed list and target. The Batch integration fixture verifies 98 ready, 13 authentication-required, seven unavailable, four duplicates, and a separate sanitized error with malformed metadata.

See the [Polish manual guide](USER-TESTING.pl.md) and the [release checklist](RELEASE-QUALIFICATION-CHECKLIST.md). The kit's `BUILD.json` identifies the exact package commit, archive checksum and expected executable hashes. The launcher checks its binaries and creates a separate profile with downloads and updates initially paused or disabled. The second physical user run should verify the corrected Organizer flow at 225% scaling and compare sustained interaction with the final idle period. The original 17-minute workload, the target 5K screen and physical removal of a storage device remain unqualified. The previously documented ModernFormsNext issues contain reproduction and acceptance criteria and remain in its 1.12.2 milestone. [ModernFormsNext #627](https://github.com/ProGraMajster/ModernFormsNext/issues/627) · [#628](https://github.com/ProGraMajster/ModernFormsNext/issues/628) · [#632](https://github.com/ProGraMajster/ModernFormsNext/issues/632)
