# ModernTubeDownloader 1.5.0 Stage 2C.1

Qualification started from `81a6278` on `work/1.5.0` on 2026-12-13. This stage covers the Android runtime proof for [#131](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131), the Local architecture evidence for [#124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124), and Android use of the shared contracts for [#130](https://github.com/ProGraMajster/ModernTubeDownloader/issues/130).

## Stage status

| Gate | Result |
| --- | --- |
| Baseline integrity | PASS. Original 80,394,888-byte ARM64 APK matched its SHA-256, signer, package ID, `arm64-v8a`, API 29 minimum and target 37. The Android tools and repository verifier confirmed archive and ELF alignment. |
| USB device qualification | PASS. The physical nubia REDMAGIC 9 Pro (NX769J) is connected by USB via platform-tools 36.0.0. Android 16/API 36, aarch64, 4 KiB pages, SELinux enforcing. |
| Installation and runtime on physical ARM64 | PASS. The original signed APK installed after owner confirmation and reached `RUNTIME_READY` on API 36 with SELinux enforcing. |
| Entire offline fixture | PASS. `FIXTURE_PASS`, matching four probed media artifacts, transfer cancellation, worker cleanup and successful reuse. Android had no active default network. The separate HTTPS negative control failed while offline. |
| Direct internet and verified outputs | PASS. Physical HTTPS peer verification, direct MDN analysis, H.264/AAC MP4 and AAC-only M4A. The desktop MTD host and ADB reverse mappings were absent. |
| Live YouTube / QuickJS-ng / local EJS | PASS on the Stage 2C.1 APK for the owner-authorized source. Both analysis and download solved one challenge with locally packaged EJS core and library. Analysis returned 54 formats. FFprobe verified the downloaded H.264 MP4. |
| Candidate build and upgrade | PASS. Release ARM64 build with zero warnings and errors, existing test certificate, package alignment, upgrade via USB and `RUNTIME_READY`. The focused Core run passed 12/12. |
| Lifecycle | Analysis and transfer cancellation, network loss, background return and force-stop/relaunch passed. Phase-specific postprocessing cancellation, physical rotation timing and external consumers remain partial. |
| Long live audio conversion | FAIL. Two physical candidate attempts returned `WORKER_EXIT_137`. Short audio passed before and after the failures and the app remained responsive. Android confirmed a native signal termination. The sender and cause remain unresolved. |
| x86_64 emulator execution | PASS for the Stage 2C runtime fixture and direct media path on API 34 / 4 KiB. See the regression matrix for excluded scenarios. |
| ARM64 translated execution | FAIL at startup in the Stage 2C emulator. Installation was PASS. |
| Real 16 KiB execution | BLOCKED. Physical device uses 4 KiB pages; no eligible installed test image was found. |
| Public FFmpeg provenance | PARTIAL. The Stage 2C local artifact is pinned. Corresponding sources for its complete static dependency closure remain a public distribution gate. |

## Signed artifacts and evidence

The original APK, test key, component manifests, package verification records and SBOMs remain in the Stage 2C external workspace. Host and handset receipts are in `%TEMP%\MTD-1.5.0-Stage2C-20261212\evidence\stage-2c1`. No additional NDK or system image was downloaded. [Original artifact list](STAGE-2C-REPORT.md#artifacts)

The candidate is `%TEMP%\MTD-1.5.0-Stage2C-20261212\stage-2c1-candidate\artifacts\ModernTubeDownloader-Android-Runtime-PoC-Stage2C1-arm64-v8a.apk` (80,390,593 bytes, SHA-256 `981c26c53000b127372456adaf5b30097ccbdeb16c1c51d1e4bb745cf3df08fd`). Its test certificate matches the baseline. The package ID remains `com.programajster.moderntubedownloader.runtimepoc`, minimum API 29, target API 37. The same directory contains `SHA256SUMS`, the refreshed component manifest, package verifier receipt and SBOM. The packaged native tool inputs were reused byte-for-byte; the restaged Python archive changed only `poc_worker.py`. The APK was rebuilt with the small managed diagnostic change and test version code 2.

The baseline defect was reproduced against its actual packaged logger and pinned upstream forwarding methods. The host regression verified the candidate's allowlist and rejection of raw data, an early solve without both local scripts, and an incomplete solve. The physical regression then confirmed the positive result on the actual source. The APK build, logger tests, USB installation and device runtime receipts are separate evidence.

The following build files are reproducible signing intermediates. Their exact paths below are relative to `%TEMP%\MTD-1.5.0-Stage2C-20261212\stage-2c1-candidate`. They remain outside Git. The verified signed artifact in `artifacts` is the qualification package.

| Temporary file | Bytes |
| --- | ---: |
| `build/bin/ModernTubeDownloader.Android.Runtime.Poc/release_android-arm64/com.programajster.moderntubedownloader.runtimepoc-Signed.apk` | 80,394,888 |
| `build/bin/ModernTubeDownloader.Android.Runtime.Poc/release_android-arm64/com.programajster.moderntubedownloader.runtimepoc.apk` | 80,385,281 |
| `build/stage-2c1-aligned.apk` | 80,385,281 |

## Readiness decision

The physical 4 KiB results support further Local Mode prototyping behind the existing platform boundaries. Stabilizing extended work, qualifying an actual 16 KiB runtime and reviewing public FFmpeg provenance remain gates for production use. Keep #131 open. Windows Stage 3 can proceed from Stage 2B using its own focused implementation and validation gates. The 1.4.2 hotfix base remains released `v1.4.1` at `adb46a5961c69d270e4ed872e0a6cd383981b493`.

[Physical qualification](ANDROID-PHYSICAL-DEVICE-QUALIFICATION.md) · [ARM64 diagnostics](ANDROID-ARM64-DIAGNOSTICS.md) · [Scenario matrix](ANDROID-RUNTIME-REGRESSION-REPORT.md) · [Performance](ANDROID-RUNTIME-PERFORMANCE.md) · [FFmpeg distribution gate](ANDROID-RUNTIME-LICENSING.md#in-house-ffmpeg-build-for-public-distribution)
