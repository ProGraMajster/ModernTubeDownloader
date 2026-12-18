# Windows typed audio extraction

Audio extraction is an explicit opt-in in the shared Advanced Download Options form. The reviewed policy emits `--extract-audio`, `--audio-format` and optional `--audio-quality`. It supports the pinned parser's single target values. Conditional conversion mappings are future work.

| Target | Expected FFmpeg route |
| --- | --- |
| Best | yt-dlp can keep a common source audio format or copy the existing audio stream. An unknown codec may take the MP3 fallback, so the build must expose that fallback. |
| MP3, AAC, M4A, Vorbis, Opus | The leased FFmpeg reports the relevant encoder and muxer. Verification checks audio-only output, the requested codec and the expected demuxer. The pinned extractor can write raw AAC under its `.m4a` naming rule, so that target accepts both reported AAC and MOV demuxers. |
| FLAC, WAV, ALAC | The respective lossless or PCM output encoder and muxer are required for conversion. Transcoding a lossy input into one of these formats preserves the existing source quality ceiling. |

An explicit quality value is `0` through `10` for reviewed VBR mappings, or `16K` through `1024K` for target bitrate where supported. Opus takes the bitrate route. FLAC, WAV and ALAC exclude this lossy quality setting. Settings apply to a conversion path; a copied stream keeps its original encoding. Stage 3A rejects simultaneous video remux/merge, subtitle embedding and SponsorBlock on this audio path. Subtitle sidecars remain available using the separate Stage 2B policy where the source exposes matching tracks.

[Pinned audio implementation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py) · [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)

The local `mp3` and `aac` presets apply both the ordered audio selector and extraction target. No new named preset is created. The combined MP4 fallback produced raw AAC under a .m4a name, while the preferred separate AAC and Opus fallback produced a MOV-family container. [Measured outputs](STAGE-3N-QUALIFICATION.md)
