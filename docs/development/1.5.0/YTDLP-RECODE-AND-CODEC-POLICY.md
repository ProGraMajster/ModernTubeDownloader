# Stage 3B.1 recode and codec policy

Windows VOD offers separate controls for merge, remux, recode and audio extraction. Merge writes the selected streams into one container. Remux uses yt-dlp's stream-copy postprocessor. Recode opts into yt-dlp's encoder defaults for the target container. Audio extraction can copy an existing codec or convert it. A lossy source stays limited by the original signal even when the target is FLAC.

The upstream sequence merges during download and runs remux before recode. Its single-target converter skips work if the current file already uses the target extension. The editor rejects remux plus recode, extraction plus video conversion, and merge plus recode to the same target. It permits a different merge container before recode. The native same-extension case retains the source encoding. Explicit same-container codec selection and conditional conversion mappings need a separate policy. [Pinned postprocessor setup](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/__init__.py) · [Pinned converter](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py)

| Target | Capability policy and examples |
| --- | --- |
| MP4 and MOV | Check FFmpeg's muxer and demuxer. H.264/AAC is the observed default pair. HEVC, AV1, ALAC, PCM and subtitle support depend on the exact container, codec tags and installed build. |
| MKV | The observed muxer defaults to H.264/Vorbis. Copy compatibility commonly includes HEVC, AV1, AAC, Opus, FLAC and other streams; actual muxing and FFprobe confirm each result. |
| WebM | The observed default pair is VP9/Opus. VP8, AV1 and Vorbis are alternatives where the build and streams permit them. H.264/AAC copy failed in the real fixture. Managed subtitle embedding accepts WebVTT for WebM. |
| AVI | The upstream converter explicitly requests `libxvid` even when the muxer advertises MPEG-4 as its default codec. Check the actual encoder. AVI is excluded from managed subtitle embedding. |
| FLV | Inspect the FLV muxer and demuxer and the build's reported encoding defaults. The tested tool reports FLV1/MP3. Embedded subtitles remain outside this route. |
| Other upstream targets and mappings | The upstream converter also exposes image/audio targets and more conversion expressions. These remain inventoried. Audio-only output uses the separate audio policy. |

The tool lease distinguishes FFmpeg encoder registration, codec encodability, muxer selection and demuxer availability. The input decoder must succeed in the actual FFmpeg process because the extractor can resolve a different source codec at execution. An advertised encoder cannot prove GPU availability, legal stream combinations or working driver support. Results require FFprobe to recognize the expected container and video stream. The source remains in the attempt workspace during explicit recode and after a failed typed conversion.

MP3 VBR `4` uses the pinned libmp3lame quality mapping. Opus `64K` follows the target bitrate path and may report a different average for a short sample. FLAC accepts neither of these quality controls. In the clean-PATH run, one H.264/AAC MP4 became VP9/Opus WebM, AAC converted to MP3, Opus and FLAC, and the original remux and AAC-copy assertions still passed. Ten targeted tests passed. The tool and file observations are in `stage3b1.trx` and `real-media` under `%TEMP%\MTD-1.5.0-Stage3B-20261213`.

Future hardware encoding belongs to an explicit MTD encoding plan. Core can represent requested codec, profile, encoder class and fallback consent. A platform adapter should qualify registered software and device encoders with bounded encode/decode probes and verify the resulting stream. Windows can add NVENC, Quick Sync and AMF through the existing FFmpeg lease; Android needs its own device and MediaCodec capability adapter. Ordinary VOD never accepts raw `--postprocessor-args` or hardware flags.
