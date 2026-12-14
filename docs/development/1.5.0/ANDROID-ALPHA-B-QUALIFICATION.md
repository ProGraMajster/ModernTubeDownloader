# Android Alpha B qualification

The test surface was the disposable Stage 2C x86_64 emulator on Android API 34 with 4 KiB pages. The Alpha UI used the production ModernFormsNext 1.12.1 host, signed release packaging and the normal download commands. A separate disposable fixture only supplied clipboard input and received Android content URI grants. The worker ran on Android. The sole public media source for the download check was the [MDN CC0 flower example](https://interactive-examples.mdn.mozilla.net/pages/tabbed/video.html).

| Check | Evidence |
|---|---|
| Android independent packaging | Both Alpha APKs verified under the Alpha A test certificate (v3 signature), single ABI, version code 2, native and payload hash checks and ZIP alignment. The runtime payload and its ELF segments passed the static 16 KiB check. Alpha's framework HarfBuzzSharp library on both ABIs failed the static ELF check. |
| Signed A-to-B emulator upgrade and IME | A direct upgrade from signed Alpha A to the final signed Alpha B kept the light theme and Settings tab. In the final package, Android reported `mInputShown=true` when the media field was focused. Clipboard paste and setup analysis worked afterward. |
| Readiness and TLS | The Alpha launched the packaged embedded Python and matched FFmpeg, FFprobe, yt-dlp, QuickJS-ng and EJS versions. The local EJS challenge check succeeded. The public media path verified TLS and executed from the Alpha. |
| Metadata and formats | Real media metadata returned one selectable direct MP4 format. The format picker was exercised. The source did not supply author, thumbnail or duration in its metadata. |
| HTTPS video | FFprobe verified 1,128,375 bytes, H.264 and AAC in MP4, 5.055 seconds. Exact format selection, failure and retry were exercised. |
| HTTPS audio | FFprobe verified 163,545 bytes, AAC-only M4A, 5.056 seconds. The worker recorded conversion and verification as separate phases. |
| Open and Share | A distinct Android process read 1,128,375 bytes via each chooser grant. Both reads returned SHA-256 `0cd83d944a6ca7822b4a8306cecc60a36e859b041f6702c6a1ad9ead78924451`. |
| Navigation, orientation and cancel | UI moved to History, reattached in landscape, and recovered the original in-flight operation on Downloads. Owner PID and worker group identity were unchanged. The explicit cancellation reaped the worker with managed stop `cancel` and exit 137 after the group signal. The UI showed Cancelled, with no Open or Share action, and a fresh retry verified MP4. |
| PoC shared adapter | The final PoC finished the diagnostic fixture while Android reported no default network at both ends of the run. It verified Unicode metadata, exact video-only MP4, H.264/AAC merge, AAC extraction, SRT conversion to SubRip in MKV, transfer cancellation and reuse. The transfer produced a 523,264-byte sample at 1,225,883 B/s with a reported ETA. The worker lifetime suite checked delayed analysis, long FFmpeg, cancellation during transfer and FFmpeg, timeout, and immediate reuse. No matching worker or FFmpeg subprocess remained after the operation checks. |
| Managed regression | Core project passed 19 tests. The desktop feature matrix is outside this qualification. |

The Alpha rotation, cancel and scrolling suites ran with the immediately preceding integration APK. The only difference in the final build is the PoC fixture guard, which requires both bytes and a positive speed sample before it cancels. The final Alpha repeated upgrade, initialization, input, analysis, exact video, audio, View and Share. The local archive retains the preceding Alpha package inspections alongside receipts for the final APKs.

## Pending checks

| Gate | State |
|---|---|
| Physical ARM64, device IME and TalkBack | Package inspected. Installation and interaction await a permitted physical session. |
| Actual 16 KiB execution | Pending. Framework HarfBuzzSharp still fails static ELF alignment. [ModernFormsNext #419](https://github.com/ProGraMajster/ModernFormsNext/issues/419) |
| Alpha fixture UI parity | Merge and subtitle evidence is from the shared diagnostic adapter. Additional extractor, thumbnail and media-player coverage remains pending in the Alpha UI. |
| Runtime repair and durable recovery | Retry is available after a preparation error. An injected damaged APK/payload case was outside the emulator run. Process-death replay and resumable publication are Alpha C or D work. |
| Native redistribution | FFmpeg provenance, notices and corresponding source obligations remain part of the production review in [#131](https://github.com/ProGraMajster/ModernTubeDownloader/issues/131). |
