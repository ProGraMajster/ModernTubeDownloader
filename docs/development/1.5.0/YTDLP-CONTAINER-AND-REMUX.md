# Stage 3A containers and remux

The typed Windows VOD route offers one merge container and one optional remux target from MP4, MKV, WebM and MOV. A merge applies to a selection with separate streams. Remux requests a container while retaining encoded streams. These are separate ordered yt-dlp operations, and neither field implicitly enables video recoding. One final marker identifies the artifact after native postprocessing. Windows verifies containment in the attempt workspace, size, recognizable media and the requested output shape before publication.

The app validates muxer availability with the leased FFmpeg. Explicit codec/container errors produce a stable compatibility message. When yt-dlp supplies only a generic postprocessing error, the message identifies the failed operation and suggests a compatible target or disabling the override. The job preserves its work area on a typed failure so media already downloaded can be examined or recovered. The generated WebM failure fixture verifies that the application publishes no output and retains both original encoded streams. [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)

The VOD runner passes `--ffmpeg-location` and prepends the same leased directory to the child process `PATH`. This covers native fixups and the yt-dlp code paths that directly launch `ffmpeg`, with the same configuration for shared and legacy VOD. Audio extraction also needs the FFprobe path from that lease. The parent shell and global PATH are unchanged.

Stage 3B owns video recode, multi-container fallbacks and mappings, additional deliverables and richer validation of stream/container combinations. Remux qualification compares stream payloads with FFmpeg hashing. A remuxed file normally changes container metadata and timestamps.
