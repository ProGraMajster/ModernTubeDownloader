# Stage 3A media qualification

The focused Windows test starts a loopback-only fixture host inside the integration test. The asset set contains two different frame sizes, frame rates and tones, a deterministic subtitle track and a separate-audio HLS manifest with Polish and English audio. Downloads run through the canonical `AppServices` queue, typed intent snapshot, runtime lease and artifact publication path. The process receives absolute test-tool paths. The test runner's PATH contains Windows and .NET directories and supplies no global `ffmpeg.exe`.

| Fixture | Observed result |
| --- | --- |
| Native HLS selection and ordered sort/reset | Both 96×64 and 160×96 were available after the first selector branch fell back. The pinned extractor and FFprobe produced a 96×64 MP4 at 10 fps with one H.264 stream, one AAC stream and the converted English SRT sidecar. |
| Exact format ID and stream-copy remux | MP4 → MKV produced one 160×96 H.264 stream at 15 fps and one AAC stream. FFmpeg SHA-256 matched each encoded stream against the source. |
| Incompatible remux | H.264/AAC → WebM failed with the mapped postprocessor error. The queue published no artifact and the retained MP4 matched both encoded stream SHA-256 values. The pinned extractor returned a generic conversion error for this fixture. |
| AAC extraction | M4A contained one AAC stream and zero video streams. The encoded AAC SHA-256 matched the source. |
| Separate HLS video and Polish audio | The MKV contained one H.264 stream and one AAC stream. The decoded audio zero-crossing rate was `0.019955` versus `0.019972` for the Polish reference and `0.029958` for the English reference. |
| Stage 2B subtitles | MP4 `mov_text` with retained SRT, MKV `subrip` with no retained sidecar, SRT-only, and disabled output behaved as requested. |

The focused Windows run passed 21/21 and the portable suite passed 12/12. The reusable inputs were the pinned Windows yt-dlp `2026.12.06` asset, the existing Deno and the Stage 2B FFmpeg/FFprobe build. The receipts are `stage3a-v6.trx`, `stage3a-core-final.trx`, `test-build-v6.txt` and the `real-media-v6` and `real-subtitles-v6` directories under `%TEMP%\MTD-1.5.0-Stage3A-20261213`. The `[Trait]` gates `Stage3ARealMedia` and `Stage2BRealMedia` require the corresponding `MTD_STAGE3A_*` and `MTD_STAGE2B_*` evidence and tool variables. A run without the opt-in environment supplies no real-media evidence. [Detailed option status](STAGE-3A-REPORT.md)
