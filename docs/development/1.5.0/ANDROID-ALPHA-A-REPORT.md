# ModernTubeDownloader Android Alpha A

The application starts on the existing x86_64 Android emulator (API 34, 4 KiB pages) and renders the real ModernFormsNext 1.12.1 UI. Alpha A has Home and download setup, empty Downloads, searchable History with explicitly synthetic examples, Settings and a platform diagnostics screen. It is the first UI package on the independent Android track. The separate Runtime PoC remains its worker and media reference. [Host](ANDROID-MODERNFORMSNEXT-HOST.md) · [UI architecture](ANDROID-UI-ARCHITECTURE.md)

## Signed local APKs

The package ID is **com.programajster.moderntubedownloader.android.alpha**, version **0.1.0-alpha.1** (code **1**), minimum **Android 10 / API 29**, compile and target **API 37**. Both files passed apksigner verification with the local Alpha v3 certificate SHA-256 **07d1a707c02757c772697917752a20138500dcd8848cbc33a903910e3bc8cd72**. The test key and package files are outside Git.

| ABI | File in the packages directory | Bytes | SHA-256 |
|---|---|---:|---|
| arm64-v8a | ModernTubeDownloader-Android-0.1.0-alpha.1-arm64-v8a.apk | 43,181,421 | c1362064c989c987b3d12341aab506db2994cffa31b145b52774e76cdc7b9e00 |
| x86_64 | ModernTubeDownloader-Android-0.1.0-alpha.1-x86_64.apk | 45,471,052 | 0576dea68476517383157eb08878eed402de6111ff36a57afd4a482bce5ba331 |

The local package directory is **%LOCALAPPDATA%/ModernTubeDownloader-Android-Alpha-A/packages**. The sibling **evidence** directory contains actual emulator PNGs including home, history, diagnostics, landscape, the modal and both themes. It also contains accessibility hierarchies, package SHA-256 receipts, native inspection, build logs and bounded test results. The preserved prior-ui artifacts correspond to the earlier UI run before localizing the History search actions and row counters.

## Qualification and next stage

| Evidence | Status |
|---|---|
| Final x86_64 APK installed and started via ADB on the existing read-only emulator | PASS. The framework host drew an actual Form and returned from Application.Run to Android's event loop. The final package startup reported 2,341 ms. |
| Touch and application states | PASS for invalid URL feedback, empty Downloads, Gboard text commit, localized History search, touch selection, navigating to Settings, async About modal, its Back dismissal, a language popup and its Back dismissal, and eight UI dispatcher progress updates. |
| Clipboard and lifecycle | PASS. A disposable emulator fixture supplied a Unicode URL via the real Android clipboard. Paste and setup worked, and rotation captured native surface disposal and reattachment in the same process. Back returned to Home with the Unicode draft intact. The Diagnostics report was saved through the system document picker. |
| Process restart and font scale | PASS. A hot return used the same process. A controlled stop and cold relaunch restored light theme, Polish and the Settings tab, with no draft carried over. Android font scale 1.30 and a visible software keyboard were observed on the emulator. |
| History virtualization | PASS for realization and reuse. Nine realized rows and twelve created controls after updates at each size up to 10,000 synthetic items. Emulator scroll frame timing remains a performance limitation. [Measured results](ANDROID-ALPHA-PERFORMANCE.md) |
| Portable Core and desktop | 19 Core tests and 12 focused Windows Expert boundary regressions passed. The Windows Release build succeeded with zero warnings and errors. The Windows solution does not include either Android project. |
| Package checks | Both ABIs have their exact embedded managed store and native libraries. APK stored-entry alignment passed. HarfBuzzSharp prevents static 16 KiB ELF qualification on both ABIs. |
| Physical ARM64, actual 16 KiB and manual TalkBack | Pending. Separate signed ARM64 package and Polish test instructions are available. |
| Optional static build probe | x86_64 partial trimming and ReadyToRun built with IL2026 and XA0141. Runtime qualification of that alternative is pending. |

Start Alpha B integration behind the app's local runtime adapter seam. Reuse the proven worker ownership from the Runtime PoC and run fresh evidence against the new app package. Real 16 KiB execution, longer source audio reproduction, and FFmpeg dependency provenance remain under #131. Persistent queue, background work and Remote Mode follow their independent gates. [Compatibility](ANDROID-FRAMEWORK-COMPATIBILITY.md) · [Platform issues](ANDROID-FRAMEWORK-ISSUES.md) · [Manual tests](ANDROID-ALPHA-A-TESTING.pl.md)
