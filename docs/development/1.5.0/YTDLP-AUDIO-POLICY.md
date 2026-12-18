# Windows typed audio extraction

For the provisional **Original • resolution unknown** source, extraction keeps the working MP4 inside the private attempt so the app can verify video and audio locally before publication. Only the requested primary result is published. This can temporarily require space for both files. The AAC preset retains its ordered selector and manual M4A retains its container requirement. [Direct MP4 controls and verification](STAGE-3N2-QUALIFICATION.md)

Audio extraction is an explicit opt-in in the shared Advanced Download Options form. The reviewed policy emits `--extract-audio`, `--audio-format` and optional `--audio-quality`. It supports the pinned parser's single target values. Conditional conversion mappings are future work.

| Target | Expected FFmpeg route |
| --- | --- |
| Best | yt-dlp can keep a common source audio format or copy the existing audio stream. An unknown codec may take the MP3 fallback, so the build must expose that fallback. |
| MP3, Vorbis, Opus | The leased FFmpeg reports the relevant encoder and muxer. Verification checks audio-only output, the requested codec and the expected demuxer. |
| AAC | Publish a complete ADTS stream as `.aac`. Publish AAC in an MP4 audio container as `.m4a`. The two reviewed extractors can use a private `.m4a` name for either result. |
| M4A | Require AAC in a verified MP4 audio container. A compatible raw input may be wrapped once by stream copy under the attempt directory. A failed check preserves the working material. |
| FLAC, WAV, ALAC | The respective lossless or PCM output encoder and muxer are required for conversion. Transcoding a lossy input into one of these formats preserves the existing source quality ceiling. |

An explicit quality value is `0` through `10` for reviewed VBR mappings, or `16K` through `1024K` for target bitrate where supported. Opus takes the bitrate route. FLAC, WAV and ALAC exclude this lossy quality setting. Settings apply to a conversion path; a copied stream keeps its original encoding. Stage 3A rejects simultaneous video remux/merge, subtitle embedding and SponsorBlock on this audio path. Subtitle sidecars remain available using the separate Stage 2B policy where the source exposes matching tracks.

[Pinned audio implementation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py) · [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)

The local `mp3` and `aac` presets apply both the ordered audio selector and extraction target. The original combined MP4 fallback produced ADTS with a private .m4a name. The preferred separate AAC and Opus fallback produced a MOV-family container. [Historical native measurements](STAGE-3N-QUALIFICATION.md)

The Windows 3N.1 decision uses the saved audio target for manual, named and built-in choices. FFprobe must report one AAC audio stream, positive duration and no ordinary video. The existing attached-picture exclusion still applies. Top-level MP4 boxes and complete ADTS frame boundaries are checked independently. The final candidate is checked after any approved post-processing. The ADTS-to-M4A fallback accepts a stable MPEG-4 AAC-LC configuration with one raw block per frame, explicit channel configuration and no CRC. It checks up to four million packets and verifies their ordered digest, count, duration and presentation and decode timestamps against the new file. Unsafe wrapping fails with `MediaOptions.M4aRequired`. [Packaging evidence](STAGE-3N1-QUALIFICATION.md)
