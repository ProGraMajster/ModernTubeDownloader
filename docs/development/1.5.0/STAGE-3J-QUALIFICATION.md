# Stage 3J — Windows qualification

## Baseline

The work began at `bf2a8353fc4b5365b536890c082a98b3b84c061e` on `work/1.5.0`, with Stage 3I commits `601a9b6`, `6c0fd51` and `bf2a835` present. The hotfix base `master` and peeled `v1.4.1` resolved to `adb46a5961c69d270e4ed872e0a6cd383981b493`. The build uses .NET SDK 11.0.101, the project's C# 15 configuration, and ModernFormsNext 1.12.1. The pre-edit Release baseline passed 73 targeted tests.

## Native yt-dlp

| Windows x64 | Verified SHA-256 | Parser |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [Pinned options.py](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [Pinned options.py](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) |

Both help captures and parsers expose `never`, `always`, and `multi_video`, with `multi_video` as the default. Both executables gave the outcomes below. Ordinary lists were served through the generic extractor and through a controlled local information file. The latter preserved `entries` and the explicit `_type` with `--no-clean-info-json` on the synthetic fixture. The three media URLs were loopback routes. The matrix used `--keep-video` so two-part concatenation could show its output alongside the input files.

| Input | Default | `never` | `always` | `multi_video` | `always` then `never` | `never` then `always` |
|---|---|---|---|---|---|---|
| Ordinary two-item playlist | Separate | Separate | Joined | Separate | Separate | Joined |
| Two-item `multi_video` | Joined | Separate | Joined | Joined | Separate | Joined |
| Ordinary single item | Original name | Original name | Renamed | Original name | Original name | Renamed |
| Single-item `multi_video` | Renamed | Original name | Renamed | Renamed | Original name | Renamed |
| Ordinary and multipart with a failed part | Exit 1 | Exit 1 | Exit 1 | Exit 1 | Exit 1 | Exit 1 |

In the incomplete case the successful item remained on disk and no joined file appeared. The single-item rename can occur even with `--keep-video`. The Windows managed route has independent approval and publication semantics. [FFmpeg concat demuxer](https://ffmpeg.org/ffmpeg-formats.html#concat)

## Managed media and recovery

The fixture uses 0.8-second H.264/AAC MP4 files at 96×64 and 48 kHz. The planned sequence is 53 (blue, 550 Hz), 21 (green, 440 Hz), and 47 (red, 330 Hz). A verified source receipt for 21 is present before admission. Only one worker slot is available. The join is moved to the front of the queue, 47 finishes first, the application profile reopens with the same saved plan, and 53 then finishes. The joined file is checked with decoded RGB samples and PCM zero crossings at 0.73, 0.94, 1.55, and 1.76 seconds. All three source SHA-256 hashes stay unchanged. FFmpeg and FFprobe are from Windows build `N-126435-gf93cd72dde-20260906`.

The missing-file test reports position 47. Restoring same-length changed bytes still fails. The fixture moves the verified bytes to a Unicode path with an apostrophe and updates the reference through the History relocation API used by Organizer. The exact same plan then succeeds on retry. Under the rename collision policy the competing file stays byte-for-byte unchanged and the result uses a numbered filename. Separate cases reject a mismatched width, a different AAC sample rate and simulated low space. The singleton plan and duplicate source are rejected before admission. Parsed `multi_video` presentations are excluded from the managed join entry point.

The process fixtures shut down only their owned Windows child. After each interruption the fixture loads the profile to inspect the interrupted state, reopens it to retry, then opens it again to verify the result. Both cuts yield four History entries, including one joined output, and preserve the original archive record. All source SHA-256 digests match. The recovered output's SHA-256 is `14cd6cc80056c34338a6f912aa4b464b9485be2afd2bffb8334e6fb63cda2ac6` in both fixtures.

| Cut | Total FFmpeg join starts | Media requests after cut | Working data observed at cut |
|---|---:|---:|---:|
| At FFmpeg start, before output verification | 2 | 0 | 20,115 bytes when only the staged inputs and list had been written |
| After the final rename, before the publication checkpoint | 1 | 0 | 37,383 bytes including the verified prepared output |

With yt-dlp 2026.12.06 the complete managed order fixture took 18.849 seconds, including two source transfers, restart, join and sample decoding. It produced 17,268 bytes. The origin observed three GET requests for position 53, zero for 21 and three for 47. The 2026.12.12 fixture produced the same size and request counts. These are HTTP request counts, with two independently queued source transfers. The join itself made no media requests.

The Stage 3I comment fixture uses a real local MP4 and a controlled response with a comment and its reply. The test shuts down a child after the sanitized companion rename and checks the exact public JSON bytes, row count and reply relationship over subsequent opens. The sanitized SHA-256 is `7eb252385a40a80d82def7e1101c7c8e5a08f624bf1c878cd45b653dcd996685`. It observes zero media requests after recovery. This proves journal recovery for a real companion containing comments. Comment retrieval in this fixture is a controlled response. A short, authorized online transfer with comments was not qualified.

## Presentation and regression scope

The ModernFormsNext deterministic host covers the Classic and Modern Dashboard entry point, explicit review and approval, localized controls, ordering, and separate refusal of the metadata-only position 47. The fixture hosts the modal via the framework's test dialog API. Regression selection covers bounded QueueMetadata writes, independent imports and stop scope, one playlist metadata bundle, explicit format checks, comments and MKV artifacts. The existing playlist-bundle rename recovery test also passed with each pinned native yt-dlp. The prior 50,000-row timing benchmark and Windows native UI automation were left unexecuted for this stage. The child-process checks use generated temporary profiles.

The final targeted Release selection passed 77 of 77 cases. The separate playlist-bundle recovery selection passed one case with 2026.12.06. The companion recovery and managed-order selection with 2026.12.12 passed two cases. The implementation overlay and generated option ledger matched under `Update-YtDlpOptionProgress.py --check`.

## Reproduction

Set `MTD_STAGE3J_EVIDENCE` to an isolated temporary directory and `MTD_STAGE3A_YTDLP`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO` to verified tool copies. For the existing MKV fixture set `MTD_STAGE3I_FFMPEG` and `MTD_STAGE3I_FFPROBE` to those verified media tools. The real media and process tests require those inputs. The opt-in tests otherwise return without running their qualification cases.

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --filter '(Fixture=Stage3J|Fixture=Stage3JMedia|Fixture=Stage3JProcess|Fixture=Stage3F5|Fixture=Stage3F4Batch|Fixture=Stage3G|Fixture=Stage3H|Fixture=Stage3I|Fixture=Stage3IMkv)&FullyQualifiedName!~MeasureFiftyThousandRows'
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```

Tool help, the native test matrix and TRX results are held outside the checkout under `%TEMP%\MTD-1.5.0-Stage3J-20261216`.
