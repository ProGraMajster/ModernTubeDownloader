# Stage 3A containers and remux

## Windows 3N.1 verified containers

The MP4 preset sorts toward H.264 and AAC. A VP9 and Opus pair can still win when preferred streams are unavailable. The reviewed merged selection requires a video and an audio track. MP4 verification checks the probe, stream types and codecs, positive duration, a compatible file type and bounded movie and media boxes. The two reviewed Windows builds produced MP4 with VP9 and Opus by stream copy. Completed job details show the actual container and codecs. The independent playlist join retains its stricter codec rules.

Applying MKV after MP4 keeps the earlier sort and changes the merge and remux targets. Applying MP4 last sets both targets to MP4 and includes the sort. MKV alone leaves selection to the normal order. [Results after queue reopen](STAGE-3N1-QUALIFICATION.md)

## Existing operations

The local Expert **MKV metadata** route accepts an existing MKV and writes a new MKV. It preserves tracks, chapters, dispositions and the existing attachments through stream copy. It can add exactly one sanitized `mtd-metadata.json` attachment, or copy the input unchanged. The reviewed route requires both FFmpeg and FFprobe. MP4 and other input containers stay outside this operation. [Expert file operations](EXPERT-CLI-FILE-OPERATIONS.md)

The typed Windows VOD route offers one merge container and one optional remux target from MP4, MKV, WebM and MOV. A merge applies to a selection with separate streams. Remux requests a container while retaining encoded streams. These are separate ordered yt-dlp operations, and neither field implicitly enables video recoding. One final marker identifies the artifact after native postprocessing. Windows verifies containment in the attempt workspace, size, recognizable media and the requested output shape before publication.

The app validates muxer availability with the leased FFmpeg. Explicit codec/container errors produce a stable compatibility message. When yt-dlp supplies only a generic postprocessing error, the message identifies the failed operation and suggests a compatible target or disabling the override. The job preserves its work area on a typed failure so media already downloaded can be examined or recovered. The generated WebM failure fixture verifies that the application publishes no output and retains both original encoded streams. [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)

The VOD runner passes `--ffmpeg-location` and prepends the same leased directory to the child process `PATH`. This covers native fixups and the yt-dlp code paths that directly launch `ffmpeg`, with the same configuration for shared and legacy VOD. Audio extraction also needs the FFprobe path from that lease. The parent shell and global PATH are unchanged.

Stage 3B owns video recode, multi-container fallbacks and mappings, additional deliverables and richer validation of stream/container combinations. Remux qualification compares stream payloads with FFmpeg hashing. A remuxed file normally changes container metadata and timestamps.

The Windows playlist join makes an additional MP4. It accepts a single H.264 SDR yuv420p video stream followed by a single AAC audio stream, with matching codec configuration, dimensions and rates, time bases, and audio properties. The initial workflow rejects chapters, extra streams, unsupported dispositions and stream side data, and disables source tag and chapter copying. FFmpeg uses stream copy for both streams. FFprobe verifies the output's stream description, timestamps and duration. Per-stream ordered packet hashes and counts check content and order. The media fixture decodes video and audio on both sides of each join. [Stage 3J qualification](STAGE-3J-QUALIFICATION.md)

The join permits 2–53 parts with up to 64 GiB of input and four hours of verified source duration. The preview estimates space per volume, and the publication journal can adopt the verified prepared MP4 on one fixed NTFS volume. If a copy is needed, the publisher checks the measured byte length with fresh free-space data. [Stage 3J.1 qualification](STAGE-3J1-QUALIFICATION.md)

The reviewed `mp4` and `mkv` presets set both merge and remux. MP4 also appends a codec-first sort. MKV preserves existing sort instructions. Neither adds a video encoder. [Stage 3N](STAGE-3N-QUALIFICATION.md) compares split input, complete input, both preset orders and a VP9/Opus fallback.
