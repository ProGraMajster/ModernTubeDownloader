# ModernTubeDownloader Android Alpha C

Alpha C adds a persistent Local download queue for ModernFormsNext 1.12.1. The signed x86_64 candidate downloaded a small HTTPS video using the on-device runtime and completed its SQLite job after FFprobe and SHA-256 verification. Emulator fault injection confirmed that interruption after file publication recovers the original output without another attempt. The verification interruption recovered as Interrupted and supported explicit retry. The shared runtime also produced a verified H.264/AAC/SubRip MKV from the Alpha UI.

## Signed packages

Application ID `com.programajster.moderntubedownloader.android.alpha`. Version `0.1.0-alpha.3`, version code 3, minimum API 29, target API 37. Both packages use the Alpha A/B test certificate. Certificate SHA-256 `07d1a707c02757c772697917752a20138500dcd8848cbc33a903910e3bc8cd72`.

| ABI | Local APK under `%LOCALAPPDATA%/ModernTubeDownloader-Android-Alpha-C/packages/` | Bytes | SHA-256 |
|---|---|---:|---|
| ARM64 | `ModernTubeDownloader-Android-0.1.0-alpha.3-arm64-v8a.apk` | 88,652,580 | `3a5a6fc8e8564d85b1f9c15a579db5d992e0a5f8782f0f92adf631f407d58157` |
| x86_64 | `ModernTubeDownloader-Android-0.1.0-alpha.3-x86_64.apk` | 93,465,299 | `265ffa0c94e768abd0a075bca8998a76b75aee167f6f77e7c4fc804c9ff9caff` |

Both APKs embed .NET 11, ModernFormsNext and WindowKit Android 1.12.1, CPython 3.14.11, yt-dlp 2026.12.06, yt-dlp-ejs 0.9.0, QuickJS-ng 0.18.0, FFmpeg and FFprobe `n8.1.2-21-gce3c09c101`, and certifi 2026.11.20. Build and packaging use the pinned deployment toolchain, shared payload preparation script and the previously qualified native worker. The queue database uses Android's system SQLite.

Package signature, ABI, artifact hashes and ZIP alignment were checked on both APKs. HarfBuzzSharp's 4 KiB ELF alignment remains the static 16 KiB blocker. ARM64 package inspection and actual Android execution are separate gates. [ModernFormsNext #419](https://github.com/ProGraMajster/ModernFormsNext/issues/419) · [Android page sizes](https://developer.android.com/guide/practices/page-sizes)

## Evidence and Alpha D

Exact APK receipts and local emulator diagnostics are under `%LOCALAPPDATA%/ModernTubeDownloader-Android-Alpha-C/evidence/`. The main UI captures are `queue-several-jobs.png`, `queue-active-transfer.png`, `queue-recovered-interrupted.png` and `signed-queue-completed-downloads.png`. The lab package uses a separate database and file tree for state interruption and fault injection on the selected emulator.

Forward work starts with durable public storage and History integration, then platform-appropriate background scheduling and resume qualification. Windows 1.5.0 remains an independent release path. [Qualification](ANDROID-ALPHA-C-QUALIFICATION.md) · [Performance](ANDROID-QUEUE-PERFORMANCE.md) · [Manual tests (Polish)](ANDROID-ALPHA-C-TESTING.pl.md)
