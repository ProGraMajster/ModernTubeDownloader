# Android FFmpeg and FFprobe

The selected Android input is `n8.1.2-21-gce3c09c101` from the pinned FFmpegBuild Android LGPL 2.1 shared release. The archive has ABI-specific FFmpeg and FFprobe PIE programs and their matching `libav*` dependencies. The release's compiler path and flags identify Android NDK r26d and API 21 for this input. The PoC wrapper and QuickJS-ng are built with NDK r30 and API 29. [Exact Android archive release](https://github.com/tqk2811/FFmpegBuild/releases/tag/Release-Android-2026-08-06) · [FFmpeg source revision](https://github.com/FFmpeg/FFmpeg/commit/ce3c09c101)

The APK installs the programs as `libffmpeg.so` and `libffprobe.so` in the packaged native library directory. They are executable PIEs. The worker passes the exact path to yt-dlp via `--ffmpeg-location`. Upstream resolves the sibling probe by replacing the `ffmpeg` basename in that path. The app uses argv and separately probes the final artifact with packaged FFprobe. No patch to yt-dlp's execution or postprocessors is required. [Pinned FFmpeg postprocessor](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py)

The generated on-device fixture supplies separate H.264 and AAC DASH streams and an English WebVTT track. The fixture checks selected video-only format, audio extraction to M4A, MP4 merge, MKV muxing, WebVTT-to-SRT conversion and a `subrip` stream in final MKV. FFprobe verifies the final containers and stream types. See the [stage report](STAGE-2C-REPORT.md#validation) for observed results by ABI.

A direct libav binding would need native adapters for yt-dlp's FFmpeg and FFprobe argument, status, stdout, progress and cancellation contracts. The packaged CLI route is smaller in code surface if the device allows it. A narrow, app-owned libav adapter is the fallback to investigate if a target rejects native packaged process execution. The PoC does not relax Android W^X or write executable files into its workspace.

[Licensing and source obligations](ANDROID-RUNTIME-LICENSING.md) · [Android page sizes](https://developer.android.com/guide/practices/page-sizes)
