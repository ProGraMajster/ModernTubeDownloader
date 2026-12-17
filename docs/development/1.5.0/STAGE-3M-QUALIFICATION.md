# Stage 3M — Qualification

## Starting evidence

The starting Release selection of existing Expert grammar, config and reviewed source invocations executed 24 tests with 24 passes, zero failures and zero skips. The existing resolver owned a single default `--no-cache-dir` and accepted the explicit spelling independently of a source simulation. Stage 3M retains that path and qualifies its override of the new opt-in. The starting Expert binaries and previous qualification reports were used as read-only references.

## Native Windows x64

| Runtime | Verified SHA-256 | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | 13 | 13 | 0 | 0 |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | 13 | 13 | 0 | 0 |

The executables reported the expected versions and emitted help with all three options. The pinned parsers set a shared `cachedir` value for the directory and disable flags. The remove flag is independent and runs against the resolved value. The cache implementation is responsible for JSON saves, loads, and native recursive directory removal. [2026.12.06 parser](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L1565) · [2026.12.12 parser](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1565) · [Cache implementation](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/cache.py)

The fixture initialized a new local user/config/default-cache/temp environment for each build. It verified the directory chain and used `--ignore-config`, no plugins, no cookie inputs and a loopback-only proxy. The proxy had no upstream forwarding. A test certificate was trusted only in the child process. The controlled SoundCloud endpoints returned a synthetic public SDK identifier and one track's metadata. Both Windows executables actually wrote a 76-byte JSON file and later produced a native load trace. The fixture counted the SDK requests that were skipped on a cache hit. No real account, production media transfer or public provider request was needed. [SoundCloud extractor](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/soundcloud.py#L119)

| Native case | Loopback requests | Effect on both builds |
| --- | ---: | --- |
| Default cache, explicit empty A, or empty Unicode/spaced path | 4 each | One native JSON write in the resolved directory. The default resolved under the fixture's `XDG_CACHE_HOME`. |
| Second fresh process with populated A | 2 | Native load trace. The main page and SDK requests were skipped. The metadata and format requests still ran. |
| A then B / B then A | 4 / 2 | The last directory won. Empty B received a write. Filled A received a read. |
| Disabled against the populated default / A then disabled | 4 each | No load or store trace. Existing cache bytes were preserved. |
| Disabled then A | 2 | The last directory won and the process reused A. |
| Explicit directory with a real deny-write ACL | 4 | The metadata command exited 0 with a cache-write warning. The directory remained empty. |
| Remove empty or filled disposable directory | 0 | Native cleanup removed the selected directory. The populated control contained one synthetic 40-byte file. |
| Remove while disabled | 0 | The selected disposable directory and its synthetic 40-byte file were preserved. |

Native directory deletion was armed only after checking each final absolute target against its just-created test parent, checking every ancestor and child for redirection, and verifying that each seeded file had one link. Other profiles and previous artifacts were outside the child environment. The initial matrix attempt used an unsupported redundant switch and exited before invoking the fixtures. The qualified matrix uses the supported reviewed flags and saves the measured exit, requests, trace and before/after checksums for every case.

## Application checks

The private adapter uses a profile-wide gate and partitions by approved executable SHA-256. A successful scoped invocation can import only bounded, verified cache wrappers with a matching save event. The measured SoundCloud case uses the ordinary Expert single-source print plan and the private adapter. Test-only proxy and trust switches connect the native executable to the sealed loopback fixture. The app's production command grammar does not admit those test switches. Native observations are distinct from the planted JSON used in deletion, corruption and process-cut fixtures.

The cleanup fixture starts with three approved entries totalling 132 bytes and one foreign file. It moves one approved original out of the selected path, writes another file at that name with the same byte count, and adds a fifth file after review. Cleanup removed the two unchanged approved files, totalling 88 bytes. The next review found zero verified files and retained three files totalling 72 bytes in the partition. SHA-256 matched the recorded digests for the replacement, the old foreign file, the new foreign file, the displaced original and the unrelated sibling. The real adapter then showed that an emptied valid partition accepts new runtime-produced entries after cleanup.

| Private adapter path | 2026.12.06 | 2026.12.12 |
| --- | ---: | ---: |
| Cold analysis, with a native store trace | 4 requests | 4 requests |
| Fresh process after cache reopen, with a native load trace | 2 requests | 2 requests |
| Disabled, with retained entry bytes unchanged | 4 requests | 4 requests |
| Fresh process after confirmed cleanup, with a new store trace | 4 requests | 4 requests |
| Verified native-written payload size | 76 bytes | 76 bytes |

The retained digests were `3dff26cd02313e80140f2d77d53a675dc3531463356963daf297b53abfc6aa60` for 2026.12.06 and `4a2d81e548c1db966faa87a5f9885abbabf275bac21593b9397528878305a3f7` for 2026.12.12. The two skipped requests on each fresh-process hit were the anonymous main page and the SDK script. The warm analysis still queried the track metadata and fixture format.

Other cleanup fixtures replace the partition directory, corrupt the manifest, add a hard link, simulate insufficient space, deny write/delete access with a Windows ACL, cancel and use a real second process to hold the gate. A child process is killed after the first actual handle deletion. Two fresh opens observe identical surviving and missing entries, the earlier plan refuses reuse, and only the new approval removes the survivors. The manifest partitions, fixture inputs and user data remain independent of the VOD publisher and queue snapshots.

The monitored Stage 3L test ran with the Expert cache preference enabled. Preview, shortcut publication and partial retry made zero requests to the fixture and zero requests through the app HTTP client. The Windows Job Object process count remained at 3 after calibration. It verified two shortcuts and zero new queue, History or Archive entries, with no Expert cache directory created during the offline workflow.

| Targeted Release series | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Starting Expert baseline | 24 | 24 | 0 | 0 |
| Stage 3M synthetic filesystem, argument and policy checks | 12 | 12 | 0 | 0 |
| Stage 3M separate-process gate and interrupted deletion | 2 | 2 | 0 | 0 |
| Stage 3M real binaries through the private cache adapter | 2 | 2 | 0 | 0 |
| Stage 3M ModernForms host and localization coverage | 3 | 3 | 0 | 0 |
| Existing Expert and Stage 3I, including actual MKV round trip | 34 | 34 | 0 | 0 |
| Stage 3L monitored offline operations with cache enabled | 1 | 1 | 0 | 0 |
| VOD schema 11, publication recovery and storage regressions | 27 | 27 | 0 | 0 |

The final Stage 3M results are in `stage3m-final.trx`. The targeted regressions are `regression-expert.trx`, `regression-offline.trx` and `regression-vod.trx`. `offline-counts.json` holds the calibrated process and HTTP observations. The real VOD regression includes both working-audio policies, a same-length competing file, cancellation and recovery after the primary rename.

## Reproduction and limits

The raw files reside outside Git at `%TEMP%\MTD-1.5.0-Stage3M-20261217`. `compare-native-verified.py` reproduces the isolated native comparison in a fresh root with the approved tool directory. The per-version `matrix.json` files carry the request paths, save/load signals and per-file SHA-256. The application fixture uses `serve-qualification.py` and exports the loopback address, child certificate and requests record in `ready.json`. Set `MTD_STAGE3M_FIXTURE` to that file and supply the two verified executable paths via `MTD_STAGE3D_OLD` and `MTD_STAGE3D_NEW`. The real application-adapter tests are opt-in. Use `Fixture=Stage3M|Fixture=Stage3MProcess|Fixture=Stage3MUI` for isolated service, child-process and ModernForms host tests.

The native Windows desktop was not operated. ModernFormsNext's test host checked the shared dialog in both shells. Physical disk exhaustion was simulated rather than induced. The reported byte totals are logical sizes. Live YouTube processing, private providers and adapters requiring credentials were outside the qualified native cache path.
