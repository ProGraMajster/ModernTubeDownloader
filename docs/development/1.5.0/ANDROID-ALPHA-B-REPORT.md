# ModernTubeDownloader Android Alpha B

Alpha B connects the ModernFormsNext 1.12.1 UI to a self-contained Android runtime. The signed x86_64 app analyzed an HTTPS media source, selected a real format, downloaded and verified MP4, extracted AAC into M4A, and granted a separate Android app access to the verified MP4 via both View and Share. The signed ARM64 package is ready for physical qualification. The Android branch of work remains independent of Windows 1.5.0 and of the v1.4.1 hotfix base.

## APKs

Application ID `com.programajster.moderntubedownloader.android.alpha`. Version `0.1.0-alpha.2`, code 2. Android minimum API 29 and target API 37. The single-ABI APKs embed .NET 11 and assemblies built with C# 15. Both use the same test signing certificate as Alpha A. Certificate SHA-256 `07d1a707c02757c772697917752a20138500dcd8848cbc33a903910e3bc8cd72`. APK signature verification and ZIP alignment passed for each ABI. The known HarfBuzzSharp 4 KiB ELF load segments remain on both ABIs. [ModernFormsNext #419](https://github.com/ProGraMajster/ModernFormsNext/issues/419) · [Android page sizes](https://developer.android.com/guide/practices/page-sizes)

| ABI | Local APK under `%LOCALAPPDATA%/ModernTubeDownloader-Android-Alpha-B/packages/` | Bytes | SHA-256 |
|---|---|---:|---|
| ARM64 | `ModernTubeDownloader-Android-0.1.0-alpha.2-arm64-v8a.apk` | 88,619,812 | `a0215cf2097a1f7e26ab4aeceb98467eab2fcfb38e003255a5ec92deafe819e5` |
| x86_64 | `ModernTubeDownloader-Android-0.1.0-alpha.2-x86_64.apk` | 93,428,435 | `e55d5459837ad5053ad036ba37f7ad3839190133f696101898cd60cff6035f81` |

| Packaged component | Version |
|---|---|
| ModernFormsNext and WindowKit Android | 1.12.1 |
| CPython Android | 3.14.11 |
| yt-dlp and yt-dlp-ejs | 2026.12.06 and 0.9.0 |
| FFmpeg and FFprobe | `n8.1.2-21-gce3c09c101` pinned build |
| QuickJS-ng and certifi | 0.18.0 and 2026.11.20 |
| Native worker, Android option subset and fixture | Built from the shared adapter and pinned inputs |

## Evidence and Alpha C handoff

Signed-package receipts, runtime logs, timings and screenshots are local under `%LOCALAPPDATA%/ModernTubeDownloader-Android-Alpha-B/evidence/`. The four main captures are `alpha-b-analysis.png`, `alpha-b-format-selection.png`, `alpha-b-landscape-download.png` and `alpha-b-completed-download.png`. The landscape capture shows the active operation after switching tabs and recreating the Activity. The runtime shares its implementation with the independent PoC. The PoC exercised merging, subtitles, cancellation, timeout, reuse and FFmpeg child ownership. The independent Core test project passed 19 tests. [Qualification](ANDROID-ALPHA-B-QUALIFICATION.md) · [Performance](ANDROID-ALPHA-B-PERFORMANCE.md)

Alpha C can start with one durable Local job record and an immutable options/runtime snapshot. Add transactional claim, interruption recovery and idempotent output publication using the shared adapter, then validate the scheduler and process-death behavior. Before Android distribution, qualify physical ARM64, actual 16 KiB, relevant lifecycle and storage cases, and FFmpeg provenance and redistribution. Continue the Windows Stage 3E ledger on its existing path. [Alpha roadmap](ANDROID-MODERNFORMSNEXT-ALPHA-ROADMAP.md) · [Runtime architecture](ANDROID-SHARED-RUNTIME-ARCHITECTURE.md) · [Manual tests (Polish)](ANDROID-ALPHA-B-TESTING.pl.md)
