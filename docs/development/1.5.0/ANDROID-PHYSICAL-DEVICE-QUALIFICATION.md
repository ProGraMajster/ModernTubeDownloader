# Android physical device qualification

## Candidate and scope

Use the original signed `arm64-v8a` PoC APK from `81a6278`. The target package is `com.programajster.moderntubedownloader.runtimepoc`. The baseline hash, signer, ABI, SDK requirements and alignment passed host verification. Installation and application data handling require owner confirmation for the selected handset. [APK provenance](STAGE-2C-REPORT.md#artifacts)

| Field | Observation |
| --- | --- |
| Device identification | PASS. Physical nubia REDMAGIC 9 Pro (`NX769J`, EEA product). The authorized USB transport matched the Windows USB instance; no emulator property was set. |
| Android release, API, ABI, CPU and runtime page size | PASS. Android 16/API 36, `arm64-v8a`, `aarch64`, Qualcomm `SM8650`, 4,096-byte pages, SELinux enforcing. |
| Total and available RAM, `/data` free space | PASS. `MemTotal` 15,715,576 KiB and `MemAvailable` 10,124,796 KiB at preflight. `/data` had 300,825,504 KiB available. |
| USB debugging transport | PASS with a separate platform-tools 36.0.0 ADB server. The 37.0.1 native trace had failed at Windows WinUSB initialization. [Diagnostic details](ANDROID-ARM64-DIAGNOSTICS.md) |

## Baseline execution

The owner confirmed the selected phone and first install. Streamed ADB installation of the unchanged APK succeeded. Package Manager reported `arm64-v8a` as the primary ABI, version `1.5.0-stage2c`, minimum API 29 and target 37. The app reached `RUNTIME_READY` with CPython 3.14.11, yt-dlp 2026.12.06, FFmpeg and FFprobe `n8.1.2-21-gce3c09c10` as reported by the binaries, QuickJS-ng 0.18.0, EJS 0.9.0, OpenSSL 3.5.10 and SQLite 3.53.4. The bundled EJS synthetic solver and in-memory SQLite Unicode round trip ran during readiness. The certifi `2026.11.20` wheel is pinned in the verified manifest and used when initializing the TLS context. The app is the Stage 2C .NET 11 package and the fixture exercised its shared Core metadata, selection and typed options paths.

The owner disconnected the phone from the network. Before and after the fixture, Android reported no active default network, Wi-Fi disconnected, and no active mobile data connection in the sampled telephony states. The OEM retained enabled setting values. The separate in-app HTTPS operation failed with `WORKER_URLError` while Android still reported no active default. The fixture independently reached `FIXTURE_PASS`.

| Fixture behavior | Physical result |
| --- | --- |
| Unicode title and format enumeration | PASS, `FIXTURE_METADATA_UNICODE`. |
| Exact video-only MP4 | PASS, 2,105 bytes, H.264 video only. |
| Separate streams merged into MP4 | PASS, 20,618 bytes, H.264/AAC. |
| M4A extraction from muxed HLS | PASS, 18,520 bytes, AAC only. |
| WebVTT conversion to SRT and MKV embedding | PASS, 20,073 bytes, H.264/AAC/SubRip with the expected Unicode SRT. |
| Progress, cancel, descendant cleanup and reuse | PASS. Cancellation followed 523,264 observed bytes at 1,228,723 bytes/s. The run did not publish the cancelled output and completed a new analysis. A worker was observed during the fixture; the post-run UID listing contained only the app. |

## Direct network and live YouTube baseline

After the owner restored internet, embedded Python reported `tls-peer-verified`. The desktop host process and ADB reverse mappings were absent. The signed baseline analyzed the MDN sample and FFprobe verified 1,128,375 bytes of H.264/AAC MP4 and 163,545 bytes of AAC-only M4A. The metadata worker took 1,813 ms, the video operation 2,491 ms and the audio operation 2,991 ms. The latter is the whole operation, including postprocessing and FFprobe. [MDN test source](https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4)

The owner-authorized live YouTube source returned 54 formats. The app downloaded format `160`; packaged FFprobe verified 11,904,327 bytes of H.264 video in MP4. A shell process sample within that operation found `libmtdqjs.so` parented by the app's `libmtdworker.so`; both were absent after completion. The baseline discarded the upstream logger path needed to prove the solver's returned result. The app's synthetic readiness event remains a separate receipt. [EJS diagnostic correction](ANDROID-JS-EJS-INTEGRATION.md)

## Signed recovery candidate

The owner approved an update on the same handset. Candidate `1.5.0-stage2c1` (version code 2) used the original test signer. The first streamed replacement failed without a Package Manager diagnosis; the baseline remained installed. The unchanged candidate then passed with `adb install --no-streaming -r`. It reached `RUNTIME_READY` at the same component versions and passed the bundled fixture again.

The candidate analyzed the same authorized source and listed 54 formats. In both analysis and format `160` download, the same operation logged the QuickJS request, local core and library origins, and `ejs-live-solved` with `solvedChallenges: 1`. FFprobe verified the candidate's 11,904,327-byte H.264 MP4. Its operation log had no worker after completion. The candidate kept `remote_components` empty, cache disabled and the bundled QuickJS path pinned. The positive script-origin events confirm the Python package was used; the normal network request for YouTube's player input is independent of installing or downloading runtime tools.

During a live audio attempt, a process sample observed the app worker's `libffmpeg.so` child and the app then logged `CANCELLED` without `ARTIFACT_PROBED`. That process sample alone cannot distinguish the version probe from conversion. A retry gated on the FFmpeg media-input command ended in `WORKER_EXIT_137` before that phase could be tested. Another live audio attempt reached FFmpeg and returned the same exit. No final artifact was published and only the app remained under its UID. [Runtime termination diagnostics](ANDROID-ARM64-DIAGNOSTICS.md#extended-audio-conversion-on-the-physical-candidate)

The owner interrupted a subsequent video transfer. The app reported `WORKER_DownloadError` without a new verified artifact. The post-failure device state had no active default network and showed Wi-Fi disabled. USB remained connected and the restored connection received a different default network ID. A separate package-specific `am force-stop` during the local fixture removed and reaped the app and its worker. Restart reached `RUNTIME_READY` with the signed payload cached; the app then analyzed MDN again and produced the verified 163,545-byte AAC-only M4A. The final process sample held only the app. Open, Share and the diagnostics export reached system choosers; no consumer receipt was collected.

## Qualification sequence

| Step | Evidence to retain |
| --- | --- |
| Confirm physical ARM64 and installation | Read the device properties, storage and page size. Preserve the baseline APK, match the package signer and isolate the app data. Record launcher command and cold start. |
| Verify runtime identity | `RUNTIME_READY` and versions. Match the CPython, yt-dlp, FFmpeg/FFprobe, QuickJS-ng and EJS pins. Read observed OpenSSL and SQLite versions and verify the certifi bundle via the HTTPS test. Core metadata and managed argv are exercised by the fixture. |
| Offline fixture | Have the owner disable Wi-Fi and mobile data on the phone and run **Run on-device test fixture**. Record the owner's network-state confirmation and `FIXTURE_PASS`. Capture every fixture event, FFprobe summaries, progress/cancel and the successful post-cancel analysis. Recover the local log after network reconnection if using wireless ADB. |
| HTTPS and direct download | Keep the desktop ModernTubeDownloader host unavailable. With internet restored on the phone, confirm `tls-peer-verified`, analyze the MDN test source, and download MP4 and M4A. Save the two FFprobe receipts and file lengths independently. ADB serves as the control and evidence transport. [MDN test source](https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4) |
| Authorized live YouTube | Use the owner-approved source. Capture extraction, selected formats, a positive solver result attributable to local QuickJS/EJS, and the final FFprobe. The readiness solver event belongs to a synthetic challenge. |
| App lifecycle and performance | Follow the [regression matrix](ANDROID-RUNTIME-REGRESSION-REPORT.md) and [performance protocol](ANDROID-RUNTIME-PERFORMANCE.md). Keep a cancellable phase in flight while establishing event ordering. |

Use device commands with `adb -s <authorized-serial>`, plus the designated `-P` when the diagnostic server uses a separate port. Log from the run start without clearing global buffers. Log the app tag `MtdRuntimePoc`, scope crash excerpts to its known PID/package, and identify leftover native children by app UID and worker executable. Avoid keeping raw device identity, media URL, local network addresses and user data in Git or issue updates.

[Polish owner instructions](ANDROID-RUNTIME-POC-TESTING.pl.md) · [Android ADB](https://developer.android.com/tools/adb)
