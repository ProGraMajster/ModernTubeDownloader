# ModernTubeDownloader 1.4.1 release qualification

Status as of 2026-12-09. Candidate packages are for isolated manual testing. A release decision still requires the outstanding evidence and owner authorization.

## Passed in the stated environments

- [x] Audit the released 1.3.2 and 1.4.0 sources. Read and correlate all 934 records in the ten supplied support files. The Schema v2 reader also accepted all 934 v1 records.
- [x] Verify the official hashes for 1.3.0, 1.3.1, 1.3.2 and 1.4.0. Their actual updater helpers installed the Diagnostics 2.0 baseline package from `f37a3ca` in isolated, non-elevated Windows 11 installations. Each matched 823 of 823 package paths. ZIP SHA-256 `7eeb2ec310af812c04c72d5c80e6dd4a3188ae16beab5667e9ba7c1a650f71fa`.
- [x] Verify the known clean 1.3.2 → 1.4.0 transition. Reproduce blocked 1.4.0 startup using an incomplete synthetic journal. Confirm the Diagnostics 2.0 startup reason and the preserved journal. Verify automatic restart by the released 1.3.2 helper on the Diagnostics 2.0 code, the bundled .NET 11 runtime, 3,373 History rows and 21 preserved profile files.
- [x] Exercise marked-interruption recovery, a locked target and successful retry, legacy incomplete journals, altered backups, wrong parent identity, wrong declared version and wrong SHA-256. These cases used synthetic installations. The new reason codes distinguished the expected failures.
- [x] Verify palette layout and focus in headless 100–300% simulations in both shells. Verify native geometry at 96 and 216 DPI on the isolated Windows desktop with a virtual 5120 × 2880 display, including absence of a separate taskbar window.
- [x] Run Batch analysis with 10, 100, 350, 1,000, 5,000 and 10,000 synthetic rows and check persistence, reopening and paging.
- [x] Verify Schema v1 and v2, Support Mode, safe ZIP review and scoped fault injection. Measure the six logging modes and reconcile lost and written events in the load fixture. Verify that processed records survive a controlled termination of an isolated process.
- [x] Complete exact-head GitHub pull request and push runs on `f37a3ca`. The PR run recorded 1,854 tests each in Debug and Release, 97 JavaScript tests and the 823-entry package gate. [Pull request CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/48134032183) · [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/48134015807)
- [x] Exercise Organizer selection across three pages, destination retargeting with preserved IDs and hashes, cancellation, more than 100 pending journals, mixed blocked and successful operations, changed evidence after confirmation, safe retry and missing-media handoff to a paused Batch session in controlled tests.

## Partial coverage

| Area | Evidence | Remaining work |
|---|---|---|
| Updater and storage | Archived binaries and controlled rollback, lock and invalid-package fixtures on build 26300. | Staged archive loss, interrupted networking, removable/full volumes, and clean installation without a global runtime across the supported Windows matrix. The original field installer failure remains unresolved. |
| DPI and accessibility | Native 96/216 DPI on a test desktop and test-renderer scale matrix. Keyboard and ownership verified in covered scenarios. | Physical FHD, 1440p, 4K and 5K displays, taskbar auto-hide, live DPI changes during dialogs, and full assistive technology coverage. |
| Batch | Controlled size matrix, metadata cancellation/deadlines, tested session recovery and paging. | Full recovery matrix on unavailable/removable storage and long, real external-tool workloads on the target machine. |
| Organizer | Verified local operation checks, cross-page selection, destination revalidation, missing-media handoff and independent recovery on synthetic data. Shared, damaged or unverifiable journals remain available for individual review. | Physical drive removal, low space, access and sharing variations, and the full physical cross-volume matrix. |
| Memory | Native palette series and phased synthetic workload with Schema v2 resource measurements. | Original field workload and sustained private-memory attribution, including framework surface and bitmap lifetimes. See the stabilization report and [ModernFormsNext #632](https://github.com/ProGraMajster/ModernFormsNext/issues/632). |

## Outstanding release gates

- [ ] Run the [manual user qualification](USER-TESTING.pl.md) on the target computer and review an exported support bundle.
- [ ] Review remaining regressions and physical/storage coverage, then obtain owner authorization for merge, tag and publication.
