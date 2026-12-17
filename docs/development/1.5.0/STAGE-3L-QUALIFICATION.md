# Stage 3L — Qualification

## Starting evidence

The pre-change Release selection covered existing Expert policies, reviewed local source runs, output and Stage 3I artifact tests with the opt-in MKV test armed. The initial test setup omitted the two runtime-specific Expert paths and reported two errors during fixture setup. Repeating against the same starting binaries with both paths set and excluding two unarmed public-service cases yielded 159 executed, 159 passed, zero failed and zero skipped. A separate probe called the existing VOD artifact writer from the starting Release assembly. It verified a single canonical URL and the exact CRLF `[InternetShortcut]` representation for `.url`.

## Native Windows x64 comparison

| Runtime | Verified SHA-256 | Executed | Expected exit 0 | Expected exit 1 | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | 18 | 16 | 2 | 0 |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | 18 | 16 | 2 | 0 |

Both help outputs were saved. The pinned parsers register a filename for `--load-info-json` and independent booleans for both portable shortcut writers. The downloader consumes stored extractor results, can reach media URLs during execution and has a path for re-extracting from `webpage_url` after particular failures. Its shortcut writer uses the saved webpage address. On Windows, `--write-link` selects `.url`. [2026.12.06 parser](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L1536) · [2026.12.12 parser](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1536) · [2026.12.12 implementation](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L3725)

Each runtime generated its own info JSON from a local HTML page and an FFmpeg-generated 0.6-second MP4. All subsequent operations used separate working directories and the saved input. Request counts reflect loopback GETs to the fixture. The field previews returned the saved title `Stage 3L local fixture (1)` and the saved webpage address. Both runtimes produced the same effect per case.

| Case | Requests | Output and status |
| --- | ---: | --- |
| Generate info JSON with `--skip-download --write-info-json` | 1 | Saved info JSON, exit 0 |
| Bare `--load-info-json` | 1 | Media file, exit 0 |
| `--simulate`, `--skip-download`, `--print title`, or `--print webpage_url` | 0 each | No files, exit 0. The print commands showed the requested values. |
| Skip-media with each portable writer and with both | 0 each | `.webloc`, `.desktop`, or both, exit 0 |
| Skip-media with `--write-link` or `--write-url-link` | 0 each | `.url`, exit 0 |
| Both writers with `--simulate` or bare `--print id` | 0 each | No files, exit 0 |
| Print ID with `--skip-download --no-simulate` and both writers | 0 | Both shortcut files, exit 0 |
| Both writers with default media transfer | 1 | Media and both shortcuts, exit 0 |
| Saved media address returns 404 | 1 | No media file, exit 1. This fixture reached the stale media address. |
| Minimal saved title/ID/page without extractor or media facts | 0 | No output, exit 1 |
| Write a controlled YouTube-shaped info JSON from the saved local fixture | 0 | One native-written info JSON for the app's positive case, exit 0 |

Python `plistlib` parsed the native `.webloc` with its exact saved URL. `ConfigParser` read the native `.desktop` as one `Desktop Entry` section with `Type=Link`, `Name`, `URL`, `Encoding` and `Icon`, with no `Exec` or `TryExec`. The Windows `.url` cases had one `InternetShortcut` section with the identical address. The app's Desktop Entry uses the three required keys. Its property list exposes only the `URL` key. [Desktop Entry format](https://specifications.freedesktop.org/desktop-entry/latest/recognized-keys.html)

The original native generic fixture is 1,659 bytes per runtime and remains a preview case. For each runtime a second fixture used a controlled YouTube ID, watch URL, extractor labels and public availability while preserving the original native metadata shape and local media addresses. The executable wrote the adjusted 1,772-byte JSON with `--load-info-json --skip-download --write-info-json`, without consulting YouTube. Both runtime-produced files were used as read-only app inputs. This tests schema handling and canonical export without measuring current provider availability. The 2 MiB app cap also accommodates the MTD comment projection's 1 MiB bound and its surrounding metadata.

## Application evidence

The reader checks the configured byte, depth and token boundaries, UTF-8 BOM, cancellation, truncated input, duplicate keys including a JSON-escaped spelling, wrong value types, missing source and playlist shape. The MTD positive fixture moves a public 3I-style JSON with a comment section near 1 MiB and retains the sanitized fields. The output validation reopens generated files through independent XML and Desktop Entry parsing. The tests verify one exact canonical URL, field and section counts, UTF-8, and exclusion of canaries in streams, headers, comments and paths. Titles exercise Polish and Unicode characters, emoji, XML metacharacters, controls, slashes, reserved Windows names and long names with distinct video IDs.

A late competing file survives with the same digest. The other requested format can complete. The test removes the conflict from the reviewed name by moving the foreign file, then retries just the failed format and verifies the already published file's bytes and last-write time. Controlled available-space exhaustion, a real Windows write-denial ACL and cancellation leave no partial destination file. Reopening the selected file is unnecessary for export. The selection-replacement test confirms that a new on-disk ID after preview cannot redirect the approved URL.

The Release admission regressions check that the Expert command line and ordinary additional-argument tokenizer reject all three raw flags, including unambiguous portable-writer abbreviations. The Review/Export actions are only bound from the new local Expert dialog. The existing Remote and Batch paths still call canonical download admission, and presets still carry the existing VOD option types. The standalone reader and writer have no queue, History, Archive, preset or automation service dependency.

The monitored Modern Dashboard test drove the Expert button, file selection, preview, output review, export and partial retry in an isolated Release test host. The fixture placed loopback addresses in thumbnail and media fields and first made a successful control request to the server. It intercepted the app-owned HTTP client's requests and verified the Windows Job Object counter with a calibration child before opening the metadata. During the measured workflow, the loopback server and app client each recorded zero requests and the Windows job's total process count stayed at 3. The known source identity produced two verified files and the profile retained zero queue jobs, History entries and archive receipts. The monitoring covers the app HTTP boundary, the local origin and processes in the isolated Windows job. It does not represent a system-wide packet capture.

| Release series | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Starting Expert and artifact baseline | 159 | 159 | 0 | 0 |
| Starting VOD Windows shortcut probe | 1 | 1 | 0 | 0 |
| New bounds, format and file-safety tests | 29 | 29 | 0 | 0 |
| Runtime-written info JSON app fixtures, one per reviewed build | 2 | 2 | 0 | 0 |
| ModernForms test host in both shells and all-language resource coverage | 3 | 3 | 0 | 0 |
| Isolated offline and process monitoring | 1 | 1 | 0 | 0 |
| Existing Expert and Stage 3I regressions with the opt-in MKV round trip enabled | 34 | 34 | 0 | 0 |
| VOD `.url`, Stage 3K recovery and storage regressions | 23 | 23 | 0 | 0 |

The VOD selection verified schema 11 and covered both working-audio policies, same-length destination collision and journal recovery after the primary rename. The public comments and MKV regression passed using the same public field projection as the new preview. The final TRX files are `stage3l-final.trx`, `offline-verified.trx`, `regression-expert.trx` and `regression-vod.trx`. `offline-counts.json` contains the monitored request and process counts.

## Reproduction and limits

Raw evidence is in `%TEMP%\MTD-1.5.0-Stage3L-20261217` outside Git. `compare-native.py` reproduces the x64 comparison in a fresh evidence root using the approved yt-dlp binaries and FFmpeg. Each version folder contains its native results with all output filenames, digests, independently parsed fields, request sequences and return codes, plus the saved help and pinned parser sources. The app fixtures preserve their input hashes through inspection and write results only to isolated folders.

Set `MTD_STAGE3L_NATIVE` to the evidence root with the two runtime fixture folders. Run Release tests for `Fixture=Stage3L|Fixture=Stage3LNative|Fixture=Stage3LUI`. Run the monitored `Fixture=Stage3LOffline` alone with `MTD_STAGE3L_OFFLINE=1`. Existing real Expert regressions take `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, a fresh `MTD_STAGE3D_EXPERT` folder, and the four `MTD_STAGE3A_*` paths. The actual Stage 3I MKV round trip requires `MTD_STAGE3I_FFMPEG` and `MTD_STAGE3I_FFPROBE`. Set `MTD_STAGE3J_EVIDENCE` and `MTD_STAGE3J_REQUIRE=1` for the targeted Stage 3K recovery regression.

Windows desktop association and opening a link in macOS or a Linux desktop were not executed. The ModernForms test host exercises the dialog with injected picker selections. Native Windows file-picker automation, real public-provider requests and large or physical-disk-full runs were outside this qualification.
