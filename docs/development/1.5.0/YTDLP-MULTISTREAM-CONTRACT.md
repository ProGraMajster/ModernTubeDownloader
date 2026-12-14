# Multistream topology

The shared model describes ordered stream index, kind, codec, language, title and default/forced disposition. One Matroska file with several streams remains one primary artifact. Each separate output file has its own artifact identity.

Advanced options accept explicit audio/video multistream choices in a schema 6 workflow. An enabled choice uses a bounded native combination of up to eight video-only and audio-only selectors, such as `bv+ba[language=pl]+ba[language=en]`. The initial production route is the reviewed Windows x64 yt-dlp and FFmpeg stream-copy merge into MKV. FFprobe verifies the container and actual stream counts before publication. Range cuts, re-encoding, chapter removal and incompatible container targets are rejected in this scope. The previous single-stream paths retain their existing contract.

The local HLS fixture passed with two video streams in requested height order (96, then 64), two AAC tracks selected by language, and matching compressed audio hashes in the requested order. The publication used one MKV artifact. The native muxer determines the resulting language metadata and default disposition. General multi-codec mappings, container alternatives, subtitle dispositions and merge cancellation need separate fixtures before broader activation.
