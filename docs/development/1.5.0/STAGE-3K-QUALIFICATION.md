# Stage 3K qualification

## Native yt-dlp on Windows x64

Both executables matched the approved SHA-256 values before invocation. The fixture saved `--help`, reviewed both pinned parsers, and inspected the downloader and `FFmpegExtractAudio` handling. `overwrites` defaults to `None`. `--no-force-overwrites` sets it to `None`, `--force-overwrites` sets it to `True`, and `--no-overwrites` sets it to `False`. The two post flags set the independent boolean `post_overwrites`, which defaults to `True`. The downloader independently resolves continuation. [2026.12.06 parser](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) · [2026.12.12 parser](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) · [2026.12.12 FFmpeg postprocessor](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/ffmpeg.py)

| Runtime | SHA-256 | Executed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: |
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | 38 | 0 | 0 |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | 38 | 0 | 0 |

The loopback origin served a 1.2-second MP4 containing H.264 and AAC, 26,432 bytes, SHA-256 `c6db1b77fdc1add5af357edd817830293d1af06ca41a42eb4fe431ae445bffc1`. The supplied complete alternate MP4 began `bc037bf9`, its alternate valid M4A began `78873a4e`, the corrupt M4A began `ca0aea4e`, and the sentinel JSON began `35cb0008`. The saved 8,810-byte prefix began `773bd616`. The script stored every full digest before and after each invocation and counted emitted FFmpeg command lines and HTTP requests. It placed the alternate M4A on the second GET, after the native downloader had selected the MP4 transfer. Seeding the M4A earlier made native filename discovery skip the transfer and obscured the postprocessor comparison.

| Case and order | Source and partial transfer | Related JSON | FFmpeg / M4A |
| --- | --- | --- | --- |
| Default, explicit `--no-force-overwrites`, or force followed by no-force | Complete alternate MP4 retained. One analysis GET for the complete file case. Partial case adds one transfer GET with `Range: bytes=8810-` and reconstructs the source digest. | Sentinel replaced | 0 |
| `--no-overwrites`, or no-force followed by no-overwrites | Same complete file and ranged-partial outcomes | Sentinel retained | 0 |
| No-overwrites followed by no-force | Same complete file and ranged-partial outcomes | Sentinel replaced | 0 |
| `--force-overwrites`, or no-force followed by force | Replaces the alternate MP4 with the source bytes. Two whole GETs in complete and partial cases. Force also wins when followed by `--continue`. | Sentinel replaced | 0 |
| `--continue` and `--no-continue`, separately and in both orders | Explicit continue matches the default. Explicit no-continue causes the second GET to fetch the whole source in the complete and partial fixtures. The last occurrence wins between those two flags. | Sentinel replaced | 0 |
| Default post, explicit `--post-overwrites`, or negative followed by positive | Two whole GETs. Native completion deletes the MP4 by default and retains it with `--keep-video`. | Sentinel replaced unless `--no-overwrites` is set | 1, replacement digest `7500d57d` |
| `--no-post-overwrites`, or positive followed by negative | Two whole GETs. Postprocessing skip retains the MP4, with or without `--keep-video` in this fixture. | Sentinel replaced unless `--no-overwrites` is set | 0, retains the supplied M4A. The corrupt variant also exits 0. |
| Fresh M4A path, either post policy | Two whole GETs. Both policies permit extraction when there is no existing output. | Sentinel replaced | 1, fresh M4A `7500d57d` |

The fixture sent a strong ETag. The native range continuation in both builds sent no `If-Range`. MTD's separate verified HTTP transfer still requires the recorded prefix, strong validator and exact range, including rejection of changed representations and tampered bytes. Native outcomes matched across the tested versions. Regenerated JSON digests include the case URL and vary across runs.

## Application checks and evidence

The pre-change Release selection executed 30 tests with zero failures and zero skips. It covered the Stage 3J process cases, StorageSafety and Stage 3I offline policy and artifact tests. The final targeted Release selection uses separate fresh workspaces and isolated profiles, with the four approved tool executable paths. The loopback server and FFmpeg generated small local fixtures. The qualifying same-volume join used fixed NTFS, and the cross-volume copy used a separate NTFS volume given to the fixture via `MTD_STAGE3J_SECOND_VOLUME`.

| Interruption boundary | Reuse choice | Rebuild choice |
| --- | --- | --- |
| Verified source saved, before a result | Starts FFmpeg once after restart | Both policies need a result when there is no valid M4A |
| FFmpeg started, unreceipted incomplete M4A present | Two starts total, including the killed process | The unreceipted generation cannot complete the job |
| Before publication journal, verified M4A present | One start total. Refuses a same-length working-file tamper. After restoration, keeps the same-length foreign destination and publishes under a numbered name. | Two starts total, with verification of the new generation before cleanup |
| Publication journal saved | The existing journal takes precedence | One start total. A real destination ACL denial retains the files for retry, then journal replay succeeds. |
| Primary renamed, queue state pending | The existing journal takes precedence | One start total. Replay recognizes final bytes and records completion. |

Each process fixture checks resumed completion after two openings, verifies the original MP4 digest and the final M4A's AAC packet identity, and records one History write and one archive receipt. Three HTTP requests complete the first analysis and transfer in each fixture. Retry and reopen add zero requests. The MP4 SHA-256 is `3e2ea3545ddb76f829ec6cb25ed34eb5715e8e87678d6ed27b34d2e71856a222`. The M4A SHA-256 is `454214a2be753cb230531091b8e97ff81898cd7fe16848e430e28c45d25c3471`. The low-space fixture uses a controlled capacity probe. The cancellation fixture stops the working FFmpeg process. The zero-exit fixtures use a purpose-built fake FFmpeg that leaves a missing or invalid M4A and the real FFprobe validator.

Stage 3F replayed a version-1 copy journal whose entries omit the optional identity field. Its HTTP fixtures checked `Range: bytes=16781144-` and `If-Range: "generation-a"` on a matching prefix and on a same-length representation change. The latter returned complete new bytes and left the old prefix intact. A same-length prefix edit or uncheckpointed bytes beyond the verified prefix used a new whole transfer and retained the old partial. HLS and DASH retried from their first segment. Sidecar and original-MP4 fixtures checked a competing published name and comment JSON recovery independently. Stage 3J.1 recovered the adopted file when its old workspace name was gone and completed the separate-volume copy with no second FFmpeg run.

Release commands use `ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj`, `-m:1 /p:UseSharedCompilation=false` for compilation and TRX logging. Supply the four `MTD_STAGE3A_*` paths, a fresh `MTD_STAGE3J_EVIDENCE`, `MTD_STAGE3J_REQUIRE=1`, the distinct destination volume fixture and a fresh `MTD_STAGE3F_EVIDENCE` for legacy process recovery. The opt-in local Expert MKV fixture uses `MTD_STAGE3I_FFMPEG` and `MTD_STAGE3I_FFPROBE`. It checks actual media and verifies that the isolated profile has no queue items, History or archive entries.

| Release selection | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Before code changes, Stage 3J process, Stage 3I offline, and StorageSafety | 30 | 30 | 0 | 0 |
| Stage 3K real process and media fixtures with yt-dlp 2026.12.06 | 8 | 8 | 0 | 0 |
| Stage 3K real process and media fixtures with yt-dlp 2026.12.12 | 8 | 8 | 0 | 0 |
| Stage 3K simulated zero exit, with real FFprobe | 2 | 2 | 0 | 0 |
| Stage 3J and 3J.1, including real processes, a separate NTFS volume, model and test-host checks | 28 | 28 | 0 | 0 |
| Final targeted regression with yt-dlp 2026.12.06 and the opt-in Expert MKV fixture enabled | 53 | 53 | 0 | 0 |

Use `Fixture=Stage3KProcess|Fixture=Stage3KMedia` for the two real-media series, `Fixture=Stage3KFake` for the zero-exit series, and `Fixture=Stage3J|Fixture=Stage3J1|Fixture=Stage3JMedia|Fixture=Stage3JProcess` for the join regression. The final targeted series contains one Stage 3K admission test, two editor tests using the ModernForms test host, one resource coverage test, two repeated zero-exit cases and 47 legacy, storage, queue and Expert checks. The final TRX is `stage3k-targeted-regression.trx`. Earlier mixed runs exposed a fake-tool capability listing gap and a broad fixture dispatch branch that intercepted the corrupt M4A case. The corrected test binary runs both cases through the queue and verifies the intended missing or corrupt result.

Native artifacts, individual request observations, fixture journals and TRX remain in `%TEMP%\MTD-1.5.0-Stage3K` outside Git. `compare-native-complete.py` reproduces the matrix in fresh evidence directories. The two `*-native-complete.json` files carry full before and after digests, exit codes, skip messages, FFmpeg counts and request sequences. The real-media process records are in `working-audio-verified-06.trx`, `working-audio-verified-12.trx` and their associated profile folders.

## Qualification limits

UI evidence uses the ModernForms test host for the shared Classic and Modern editor, its English and Polish controls and catalog search. The language resource check covers all 16 active catalogs. Interactive desktop UI automation, physical power loss, removable-drive interruption, public media service runs and multi-gigabyte qualification were outside the selected runs. Storage exhaustion uses a capacity probe to avoid filling a physical volume. The Stage 3K scope excludes automatic reuse of damaged, unknown or mismatched workspace files.
