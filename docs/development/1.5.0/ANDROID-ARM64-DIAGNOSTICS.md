# Android ARM64 diagnostics

## Signed baseline and evidence boundaries

Stage 2C.1 starts with the exact `81a6278` ARM64 APK. SHA-256 `cd1bf955be9689d8658758c5ad4dbe0dd8569cdb31596ee57ae25b2653037789`, package `com.programajster.moderntubedownloader.runtimepoc`, `arm64-v8a`, minimum API 29, target API 37. The local certificate verified with APK Signature Scheme v3. This run repeated `zipalign` and verified all 92 APK and Python payload ELF files against the 16 KiB alignment requirement. [Baseline and package provenance](STAGE-2C-REPORT.md#artifacts)

| Environment | Gate | Status and evidence |
| --- | --- | --- |
| x86_64 emulator, API 34, 4 KiB | Actual x86_64 worker path | PASS in Stage 2C. Native worker, Python, FFmpeg/FFprobe and bundled QuickJS/EJS returned positioned diagnostic events. |
| ARM64 APK on x86_64 native translation | Initial process startup | FAIL in Stage 2C. The package manager accepted `arm64-v8a`. The process reported `SIGABRT` before the first worker event. The crash header reported `ABI: 'x86_64'`. This evidence locates the failure in the translated launch environment. It does not identify a frame or root cause. |
| Physical ARM64 Android | Launcher, linker, worker and page size | PASS on the original APK, Android 16/API 36, aarch64 and 4 KiB pages. The app reached `RUNTIME_READY` and `FIXTURE_PASS` with SELinux enforcing. [Physical execution receipts](ANDROID-PHYSICAL-DEVICE-QUALIFICATION.md#baseline-execution) |
| Actual 16 KiB environment | Full runtime | BLOCKED. The physical phone returned 4,096 bytes. The installed images were ordinary `google_apis` and `google_apis_playstore` x86_64 images for API 34/36. A separate verified `getconf PAGE_SIZE` of `16384` is required. |

On Windows, the USB bus reported a REDMAGIC 9 Pro. Device Manager showed the enabled `ZTE Single ADB Interface` attached to the signed `androidusb` driver (1.0.10.1). Platform-tools 37.0.1 initially returned an empty list with both USB backends. A scoped native-backend trace reached the device interface and failed in `WinUsb_Initialize` with Windows error 1. The existing platform-tools 36.0.0 connected to the authorized handset using its native backend on a separate localhost port. The working transport kept the bound driver and the shared ADB server intact. This isolates the observed failure to the host transport and the tested backend/driver combination before APK execution.

The translated startup abort did not reproduce on the physical candidate. This supports a translation-specific failure on the tested pair. The available translated backtrace does not establish a more specific cause. No application or native runtime change was needed to reach readiness on this ARM64 handset.

## Extended audio conversion on the physical candidate

One live audio conversion reached the local EJS solve and FFmpeg, then the native worker returned `WORKER_EXIT_137` about 47 seconds after its start. Android recorded signal 9 for its FFmpeg child and the worker's death. A repeat with a phase-specific cancellation probe returned 137 about 20 seconds after Python initialization, before the probe found the media-input FFmpeg invocation. The Activity process remained alive, no final artifact was verified for either attempt and later process samples contained only the app. The scoped platform logs did not identify who sent the signal. The SELinux search/read denials captured in the same window do not establish the termination cause. A short MDN extraction completed after a controlled stop and restart. [Android process exit information](https://developer.android.com/reference/android/app/ApplicationExitInfo)

The worker's `PR_SET_PDEATHSIG` mechanism references the spawning thread under Linux. `ProcessBuilder` currently runs from an asynchronous .NET worker. Correlate that thread's lifetime, the process-group signal source and the Android process policy in a dedicated bounded reproduction before changing termination ownership. Retain the successful short audio cases and the long conversion failure as independent results. [Linux parent-death signal semantics](https://man7.org/linux/man-pages/man2/pr_set_pdeathsig.2const.html)

## Scoped evidence acquisition

1. Select the single authorized device by transport serial. Confirm `ro.kernel.qemu`, ABI list, API, `uname -m`, `getconf PAGE_SIZE` and SELinux mode. Verify the app ID, installed version and `primaryCpuAbi` after install. Keep the serial out of shared reports.
2. Record `am start -W` for the package's named activity and collect `MtdRuntimePoc` frames from the recorded start time. `PACKAGE_VERIFIED`, `PYTHON_INITIALIZED`, the synthetic `ejs-challenge-verified` and `RUNTIME_READY` locate increasing execution depth. Package Manager install success only establishes installation.
3. If startup aborts, capture crash-buffer entries tied to that PID/package and the same launch window. Use the exception type, signal, abort reason, ABI and top attributable frames. Check Android runtime initialization and the packaged ELF dependency closure and runpaths against the APK verifier before assigning a cause. Capture relevant linker/SELinux diagnostics only where they identify the app, its UID or its worker. Preserve enforcement and standard Android privileges.
4. If `PACKAGE_VERIFIED` is last, inspect native worker exec, namespace resolution and process group ownership. If `PYTHON_INITIALIZED` appears, inspect readiness and tool events. For cancellation, compare process snapshots for the app UID and worker descendants before, during and after a confirmed operation. Check the original artifact before selecting a rebuild or changing packaging.

[Android device connection](https://developer.android.com/studio/run/device) · [Android 16 KB testing](https://developer.android.com/guide/practices/page-sizes#test)
