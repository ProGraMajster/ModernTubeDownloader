# Stage 2C Android runtime proof of concept

Stage 2C is the Local Mode runtime evidence track for #131 and the corresponding Local decision in #124. It starts from the reviewed #110 inventory and the Stage 2A execution seam. Work can proceed while #124 is open for its Remote review. The experiment is a disposable native host with a minimal test entry point, built independently of ModernFormsNext, #120/#121, PWA and production Android UI. Start the experiment when implementation is authorized. [Runtime issue #131](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131) · [Android ADR #124](https://github.com/ProGraMajster/ModernTubeDownloader/issues/124)

The implementation and available test results are recorded in the [Stage 2C report](STAGE-2C-REPORT.md). Physical ARM64 and actual 16 KB execution remain separate qualification gates.

## Experiments and acceptance

| Experiment | Deliverable and pass condition |
| --- | --- |
| Toolchain and device matrix | Use the installed .NET 11 Android workload as an initial host candidate. Record Android SDK, NDK, JDK, ABI, target SDK/API, physical arm64 handset, page size and OS build. Test an arm64 4 KB case and a physical or emulator 16 KB environment where available; label the hardware evidence independently. Inspect ELF segments and APK alignment of all native libraries and actually boot the build in both configurations. |
| Embedded Python and metadata | Package CPython, stdlib, the exact reviewed yt-dlp revision and approved extensions. With PC unavailable, use a small authorized network/media fixture. Prove metadata and format listing, structured output, Unicode inputs, timing, startup and return codes from the actual embedded interpreter. |
| Native tools and EJS | Build/pin Android-compatible FFmpeg and FFprobe, plus one evidence-backed QuickJS or QuickJS-ng candidate and the yt-dlp-compatible bundled EJS. Prove invocation under real loader/process restrictions and record native tool IDs. Use one real JS-dependent supported source/path to establish EJS execution with the packaged engine. |
| End-to-end transfer | Capture actual progress, download video and audio, merge/remux or extract, save approved subtitles, probe the real output with FFprobe and record stream types and duration. Verify output in an app-owned workspace, with byte preservation on error. Keep source/fixture authorization and any platform capability gaps in the report. |
| Cancellation and interruption | Compare cooperative cancel and controlled app-owned worker isolation as appropriate. Inject cancel at analysis/transfer and postprocessing, timeout, lost connection and worker termination. Verify bounded output, no orphaned execution/leases and correct failure evidence. Vary warm/cold start and record bounded repeated runs with exact APK size, component bytes, peak PSS/RSS and elapsed times. |
| Packaging and compliance | Pin all source revisions, tool output digests and native build flags. Record CPython, yt-dlp/EJS, JS engine, FFmpeg codecs and third-party notices/SBOM. Check executable restrictions, 16 KB requirement and applicable distribution policy for the selected method. Keep the candidate self-contained and use a signed app update as the initial tool delivery option. |

[Python Android embedding](https://docs.python.org/3/using/android.html) · [Android executable restrictions](https://developer.android.com/about/versions/10/behavior-changes-10#execute-permission) · [16 KB guidance](https://developer.android.com/guide/practices/page-sizes) · [EJS](https://github.com/yt-dlp/yt-dlp/wiki/EJS) · [FFmpeg licensing](https://www.ffmpeg.org/legal.html) · [Distribution policy](https://support.google.com/googleplay/android-developer/answer/16559646)

## Decision points

Compare a minimal in-process analyzer with an app-owned isolated-lifetime worker if native process behavior or cancellation requires it. Upstream yt-dlp's FFmpeg and JS integrations normally invoke executable tools. A library-only link needs a reviewed bridge preserving the functional contracts. Compare a supported packaged tool path against narrow native adapters if subprocesses fail within platform policy. APK-writable directories and mutable downloaded executables are excluded from the initial design.

A validated proof hands #132/#133 the exact runtime tuple, capability/profile notes, supported API/ABI range and adapter restrictions. Failure produces a specific component, execution or distribution blocker and proposed experiment. It does not redefine Local Mode as Remote or delay desktop/PWA qualification. Tool packaging experiments and Android product UI remain separate deliverables.
