# ModernFormsNext Android Alpha roadmap

The first experimental Android app targets ModernFormsNext 1.12.1 and its native Android backend on .NET 11 and C# 15. Local Mode owns its packaged yt-dlp, Python, FFmpeg/FFprobe, JavaScript and EJS. It runs without a PC, server, Termux, root or manually installed Python. Remote Mode is an optional paired client of a Windows host. It cannot change a local job's execution target. The Runtime PoC remains a separate diagnostic package. Alpha has its own APK identity, version sequence, manifest, signing and qualification. Android does not gate Windows 1.5.0. No mobile release date is committed.

| Alpha | Work and existing issue | Acceptance |
|---|---|---|
| A | Minimal native MFN 1.12.1 host, lifecycle and smoke instrumentation. #124, #133 | Build an independently versioned APK. Launch a real MFN screen and recover state after Activity recreation. Exercise input, Back, IME visibility, insets, font scale and navigation. Use an emulator first and label physical evidence separately. |
| B | Integrate the Runtime PoC boundaries into the Alpha's native adapter. #131 | Confirm package identity, licenses, hashes, active ABI/API, isolated child ownership, local offline fixtures and verified small HTTPS outputs. Link qualified PoC results and record Alpha-specific differences. |
| C | First Local UI and persistent queue. #130, #132, #133 | Share models, catalog, option rules, validation, format selection and metadata through ModernTubeDownloader.Core. Prove add/analyze/download/progress/cancel/open with one on-device queue and an explicit Local target. |
| D | History, presets, background execution and public storage. #132 | Reuse portable projections and preset validation. Integrate OS scheduling, notifications, SAF or MediaStore publication, persisted grants, resumed process state, low disk, and duplicate-proof output and History. |
| E | Optional Remote Mode. #125, #120, #121 | Pair to trusted TLS, show the PC target and capabilities, reconnect idempotently and honor revocation. Test with PC sleep/offline while Local continues independently. |
| F | Independent packaging, distribution and accessibility qualification. #134 | Qualify exact APK/AAB, 4 KiB and real 16 KiB hosts, upgrades, storage providers, physical TalkBack and recovery. Evaluate future MFN 2.0 migration for mobile and Windows independently after that version is ready. |

Alpha A can start after the host and shared contract decisions. It can proceed alongside residual Windows Stage 3E issues. Alpha B can integrate after the host seam exists and the package/dependency limits have been agreed. Alpha C joins B with the shared queue contract. D depends on C. E depends on A and the trusted Remote API. F depends on the independently qualified Local and Remote tracks included in the mobile candidate.

## Host and framework boundary

The Alpha host owns the Activity, navigation, input and rendering. The runtime adapter owns subprocess and native worker lifetime, package identity and device diagnostics. The Android storage and scheduler adapters own content URIs, foreground work, durable claims, Keystore and notifications. Share canonical job/preset data, queue transitions, formats, metadata projection, validation and structured diagnostic events with Windows. Apply Android-specific capabilities before local admission. Remote uses the paired host's advertised capabilities and own authorization.

Qualify or report missing MFN Android 1.12.1 behaviors for Activity recreation and resume, lifecycle-safe dispatch and surface recovery, Back and IME behavior, keyboard focus, touch gestures and large-list scrolling, insets and system font scale, accessibility tree and TalkBack actions, and file picker/share handoffs. A behavior remains a hypothesis until reproduced in the Alpha host. If reproduction points to the framework, isolate it with the exact package/API/device and check existing framework issues before filing. The framework remains unchanged during Stage 3E. A demonstrated blocker may defer an Alpha capability or require a host adapter. It does not choose another default UI framework.

[Roadmap #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [Android architecture #124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124) · [Runtime PoC stabilization](STAGE-2C2-REPORT.md)
