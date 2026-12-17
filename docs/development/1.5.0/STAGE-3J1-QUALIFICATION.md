# Stage 3J.1 — Windows qualification

## Starting state

Baseline `fdd740594b2619e18a0e7cabcb90448b32ded628` on `work/1.5.0` contains `5d8fe68`, `cf40e5a` and `fdd7405`. The `master` and peeled `v1.4.1` refs resolve to `adb46a5961c69d270e4ed872e0a6cd383981b493`. The build uses .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1. The pre-edit Release selection with the required tool paths executed 12 cases and passed all 12.

The implementation was reviewed against the current roadmap and the format, selection, transfer, output and coverage work items. [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113) · [#114](https://github.com/ProGraMajster/ModernTubeDownloader/issues/114) · [#115](https://github.com/ProGraMajster/ModernTubeDownloader/issues/115) · [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116) · [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119)

## Measured storage

Each run used the same three generated MP4 files at 96×64, 25 fps and 48 kHz. The staged inputs totalled 19,992 B. The local concat list was 123 B. The joined MP4 was 17,268 B and had the same SHA-256 on all publication paths. The original source files and fixture seed files are excluded from the additional allocation.

| Publication path | Peak additional file lengths | Logical payload written by a successful attempt | Result left on disk |
|---|---:|---:|---:|
| Stage 3J baseline, C: → C: | 54,651 B | 54,651 B | 17,268 B |
| Stage 3J.1 adoption, C: → C: | 37,383 B | 37,383 B | 17,268 B |
| Stage 3J.1 verified copy, C: → D: | 37,383 B on C: + 17,268 B on D: | 54,651 B | 17,268 B on D: |

The payload column counts the byte lengths of newly written input snapshots, the concat list, the FFmpeg output and any publication copy. It excludes journal bookkeeping, file-system block rounding and in-place mux or metadata writes. The peak column measures simultaneous file lengths. It is not a volume allocation or device write-counter reading.

The baseline retained the prepared output while it wrote and flushed a separate staged copy. The final rename replaced that staging name in place, keeping the prepared copy until cleanup. With adoption the only output exists first in the workspace, then under the journal's stage name, then under the user filename. It never needs a second full output on the shared volume. The cross-volume test observed both copies at the staging checkpoint. In all three paths the input snapshots are released after completion. C: and D: were independently resolved fixed NTFS volumes. Test profiles and destinations were newly created for the qualification. [Windows file identity](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info) · [Windows handle rename](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_rename_info)

## Recovery and media

| Controlled process cut | Joined file at the cut | FFmpeg starts across cut and recovery |
|---|---|---:|
| FFmpeg had started | Unverified workspace output, when present | 2 |
| Verified result checkpoint | Prepared workspace file | 1 |
| After adoption, before staging checkpoint | Owned stage under the journal's recorded identity | 1 |
| After final rename, before publication checkpoint | User-facing final file | 1 |
| After verified copy staging on D: | Prepared file on C: and journal-owned stage on D: | 1 |

Each cut reopens the isolated profile to read the interrupted state, to retry and to verify the result after retry. All three source hashes and the existing archive record match. The loopback server saw zero requests during the join and recovery cases. Each operation writes one joined History record and leaves one output. A foreign file inserted at the final name after adoption stays intact. The journal can finish once the fixture moves that file away. An ACL denial retains the verified workspace output for explicit retry. The tests also exercise source replacement with equal-length bytes, disappearance and relink, and cancellation of an active join.

The single-slot order test still reports three GETs for 53, zero for 21 and three for 47. Position 47 finishes first, the application reopens, then 53 finishes. Decoded color and audio frequency samples surround both boundaries of the approved 53 → 21 → 47 output. Tool build `N-126435-gf93cd72dde-20260906` performs packet-level validation and the test media decoding. The VOD fixture uses reviewed yt-dlp 2026.12.06.

The 21- and 53-clip cases persist and reopen a bounded manifest and verify the resulting copy and every packet in the checked sequence. The tested AAC boundary is 39,936 samples at 48 kHz, or 0.832 seconds. The MP4 also reports a final AAC frame. The duration assertions use those fixture parameters with 1 ms tolerance. The large-clip-count tests use short synthetic media. The GiB and hour ceilings and simultaneous reservations are exercised with calculations and controlled free-space readings.

| Parts | Persisted manifest | Final MP4 | Duration | Elapsed after queue reopen | Sampled test-host working set before / peak |
|---|---:|---:|---:|---:|---:|
| 21 | 9,277 B | 112,572 B | 17.461 s | 3.183 s | 194,113,536 / 195,141,632 B |
| 53 | 23,037 B | 281,954 B | 44.085 s | 5.803 s | 188,903,424 / 193,847,296 B |

Elapsed time covers source verification, the local join, publication and completion. Working set was sampled at 100 ms in the managed test host and excludes tool processes. These figures are bounded test measurements from one run. The separate active-cancellation case cancels an FFmpeg join, retains the sources and completes on retry. The parallel case verifies that the second join observes the first reservation, and that falling free space before publication retains the first verified result for recovery.

## Test environments

The ModernFormsNext deterministic host tests both interface modes. A completed picker goes to position 201, selects it, moves it across a page boundary and retains inclusion and order after review. Windows native UI automation, physical power loss and removable media are outside this run.

`MTD_STAGE3J_EVIDENCE` and the four `MTD_STAGE3A_*` tool paths are checked before media tests can proceed. In a normal selection these tests are explicitly skipped when preconditions are missing. With `MTD_STAGE3J_REQUIRE=1` a missing executable or required evidence path fails the test. The cross-volume case additionally takes an isolated absolute destination parent from `MTD_STAGE3J_SECOND_VOLUME`.

The configured Release qualification passed 28 of 28 cases with zero skips. The targeted storage, Batch, playlist and publication regressions passed 39 of 39. The final model and presentation recheck after adding pending download sizes to the volume estimates passed 13 of 13. The control without the evidence setting executed eight model and host cases and reported ten explicit skips. xUnit reports one skip per unavailable theory. The forced control reported the missing FFmpeg executable as a failure, before any media work. The option ledger matched under `--check`.

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --filter 'Fixture=Stage3J|Fixture=Stage3J1|Fixture=Stage3JMedia|Fixture=Stage3JProcess'
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```

TRX and native-size evidence are kept outside the checkout under `%TEMP%\MTD-1.5.0-Stage3J1-20261217`.
