# ModernTubeDownloader 1.5.0 Stage 2C

Build and emulator validation 2026-12-13. Branch `work/1.5.0`, starting from Stage 2B `f1a703c`. This is the Android Local runtime experiment for #131, #124 and #130. GitHub read-back found #108, #110, #124, #130 and #131 open. Native blockers were #109 and #110 for #124/#130, and #110 for #131. Development used the already reviewed inventory and kept the issue states and dependencies. [Roadmap](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [Runtime issue](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131)

## Delivered

- Isolated .NET 11 Android project with Core, Android-specific option policy, embedded Python and a packaged native worker. The minimal Activity covers component readiness, analysis, format selection, managed video/audio downloads, progress, cancellation, sharing and export.
- Pinned Android builds of CPython 3.14.11, yt-dlp 2026.12.06, FFmpeg/FFprobe n8.1.2-21-gce3c09c101, EJS 0.9.0 and QuickJS-ng 0.18.0.
- Reproducible inputs and scripts, component manifest, CycloneDX inventory and APK native-file verification.

## Environment

The host used .NET SDK 11.0.100 and Android workload 37.2.29 with SDK platform 37, build-tools 37.0.0, installed JDK 21.0.8, ADB and an existing API 34 x86_64 emulator image. The isolated emulator used a stage-owned AVD. NDK r30 30.0.16248370 was fetched into temporary stage storage because the installed SDKs had no NDK compiler. The native wrapper and QuickJS build use direct Clang invocations. CMake was unnecessary. No Android installation ran on a private phone.

## Validation

The portable Core passed 12 tests. The emulator test uses generated audio, video and captions served inside the app's native worker. The standalone direct-Internet and physical cases are independent. The Android runtime profile depends on the actual device and package.

| Gate | Evidence |
| --- | --- |
| Build and signature | Release ARM64 and x86_64 APKs. APK Signature Scheme v3 verification, 92 native ELF entries aligned to at least 16 KiB per ABI and `zipalign -c -P 16 4`. |
| x86_64 emulator, API 34, 4 KiB | Actual ready status for all bundled components. The app ran the real EJS provider with a synthetic challenge, Unicode metadata and format listing, four real media output cases, progress and cancellation, and a new successful analysis after cancellation. A rotation was requested during the sequential run. |
| Output controls | The Android system chooser opened for the verified MKV and the JSON diagnostics export using read-only content URIs. The chooser was closed locally. |
| TLS | Embedded Python verified the peer and read an external HTTPS response from Python.org. This is separate from the loopback fixture. |
| Direct internet media on x86_64 | The final build analyzed the MDN sample and downloaded 1,128,375 bytes of H.264/AAC MP4 directly over HTTPS. Audio extraction from the same source produced 163,545 bytes of AAC-only M4A. Both outputs were verified by packaged FFprobe. [MDN test source](https://interactive-examples.mdn.mozilla.net/pages/tabbed/video.html) |
| ARM64 APK on x86_64 translation | Package Manager installed an ARM64 build and reported `primaryCpuAbi=arm64-v8a`. The app process aborted at startup under translation before yielding a worker event. Use the x86_64 APK on this emulator. |
| Physical ARM64 device | Pending. ADB initially listed no physical phone. |
| Actual 16 KB runtime | Pending. The tested emulator reports 4 KB. ELF and archive alignment are static evidence. |

| Generated fixture output | On-device FFprobe result |
| --- | --- |
| Selected video-only MP4 | 2,105 bytes, H.264, no audio |
| Merged MP4 | 20,618 bytes, H.264 and AAC |
| Extracted M4A from muxed HLS | 18,520 bytes, AAC, no video |
| MKV with converted subtitles | 20,073 bytes, H.264, AAC and `subrip`, plus `media.en.srt` with expected Unicode |

The throttled test read 523,264 bytes at a reported 1,217,431 bytes/s before cancellation. The worker was reaped and the cancelled file was not published. The final emulator run reported `FIXTURE_PASS` on API 34 with SELinux enforcing and returned to analysis after cancellation. Media and TLS tests used no PC downloader service or relay. Third-party live JS challenges remain pending. The real EJS integration test used a deterministic preprocessed player.

The Stage 2C reports cover [architecture](ANDROID-RUNTIME-ARCHITECTURE.md), [Python](ANDROID-PYTHON-INTEGRATION.md), [FFmpeg](ANDROID-FFMPEG-INTEGRATION.md), [EJS](ANDROID-JS-EJS-INTEGRATION.md), [capabilities](ANDROID-RUNTIME-CAPABILITY-MATRIX.md), [licensing](ANDROID-RUNTIME-LICENSING.md), [performance](ANDROID-RUNTIME-PERFORMANCE.md), and [manual testing in Polish](ANDROID-RUNTIME-POC-TESTING.pl.md).

## Artifacts

The signed ARM64 package is at `%TEMP%\MTD-1.5.0-Stage2C-20261212\artifacts\ModernTubeDownloader-Android-Runtime-PoC-arm64-v8a.apk`. Its size is **80,394,888 bytes** and SHA-256 is `cd1bf955be9689d8658758c5ad4dbe0dd8569cdb31596ee57ae25b2653037789`. Minimum Android 10/API 29, target 37, ABI `arm64-v8a`, package `com.programajster.moderntubedownloader.runtimepoc`. The test signing certificate SHA-256 is `8775f56d80aa49ad9e2c5db8ce36e31cab7199d9e52de5059747ccf38a5818a2`.

The x86_64 emulator variant in the same directory is **85,064,253 bytes** with SHA-256 `ac9ee163298fb4bb750278d2e6943c215b517aadf317d6c9ad2b93104c2b710a`. Per-ABI `*-components.json`, `*-sbom.cdx.json` and `*-package-verification.json` accompany the APKs. Test receipts are in the sibling `evidence` folder. [Manual installation and tests (Polish)](ANDROID-RUNTIME-POC-TESTING.pl.md)

The final receipts include `emulator-qualified-fixture.log`, `emulator-qualified-all.log`, `emulator-qualified-public-mdn.log`, `emulator-performance-summary.json`, `emulator-arm64-qualified-install.txt`, `emulator-arm64-qualified-crash.txt` and `stage2c-core.trx`. Source inputs and the test AVD remain for reproduction. At measurement, APKs and exported component/verification artifacts totaled 165,543,376 bytes, the pinned tool inputs 2,862,631,597 bytes, the prepared runtime 318,562,171 bytes and the AVD 2,244,568,647 bytes. These are summed file lengths.

The physical ARM64 and 16 KiB tests, plus a permitted live JS-dependent source case, are the next evidence gates. The production Android queue, storage and UI depend on the confirmed runtime behavior. #131 stays open. `master` and the released `v1.4.1` resolve to `adb46a5961c69d270e4ed872e0a6cd383981b493` for the separate 1.4.2 hotfix.

## Reproduce the APK

Use the existing SDK and JDK, the isolated NDK r30 archive and a host FFmpeg executable with libx264/AAC for the tiny generated fixture. Google documents the NDK SHA-1 `9bf167a1985fa7d4a036186b78f702eab9179408`. The downloaded Windows x64 archive SHA-256 is `b830098aaf18b67a42eb831c404e15e5f2990a474f054ac145b0bc957ac6d729`. The test key belongs outside Git. [Android NDK downloads](https://developer.android.com/ndk/downloads)

```powershell
py -3.10 scripts/Prepare-AndroidRuntimePoc.py --abi arm64-v8a --input $inputs --output $prepared --ndk $ndk --fixture-ffmpeg $hostFfmpeg
dotnet build ModernTubeDownloader.Android.Runtime.Poc -c Release -r android-arm64 -m:1 `
  "/p:AndroidSdkDirectory=$sdk" "/p:JavaSdkDirectory=$jdk" "/p:PocPreparedRuntime=$prepared" `
  /p:AndroidKeyStore=true "/p:AndroidSigningKeyStore=$keystore" "/p:AndroidSigningKeyAlias=$alias" `
  "/p:AndroidSigningStorePass=$storePass" "/p:AndroidSigningKeyPass=$keyPass"
py -3.10 scripts/Test-AndroidRuntimePocPackage.py $apk --abi arm64-v8a --receipt $receipt
```

Use `x86_64` and `android-x64` for the separate emulator build. Sign the package with the same test key to verify an update. This procedure reproduces the pinned dependencies and package structure. Installer timestamps and signing metadata can change complete APK bytes across builds.
