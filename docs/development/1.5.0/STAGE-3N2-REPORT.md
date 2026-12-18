# Windows 3N.2 • Direct MP4 with unknown resolution

**Before the change a local user could analyze the direct MP4 but could not add it in either shell.** Both pinned yt-dlp executables returned a single format. The same bytes embedded in a page with explicit dimensions gave the user one selectable quality and a working Add action. The service test in [3N.1](STAGE-3N1-QUALIFICATION.md#main-window-controls) had supplied an already approved typed intent, bypassing this choice. The direct link is a valid reproduction of a product gap.

## Scope and baseline

The existing `work/1.5.0` checkout started at `530863db39d1e2ea69bd2d0ae9978f9411f1c881`. Its 3N.1 history contains `7df4b87`, `9164798`, `eac23ff` and `530863d`. The two existing untracked maintenance and publication documents were preserved. Both `master` and peeled `v1.4.1` remain at `adb46a5961c69d270e4ed872e0a6cd383981b493` for 1.4.2. The work used .NET 11, C# 15 and ModernFormsNext 1.12.1.

Reviewed the [roadmap](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [typed execution](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [editor](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [format and post-processing](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113), [selection and archives](https://github.com/ProGraMajster/ModernTubeDownloader/issues/114) and [qualification](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) issues. This is a local Windows correction. There were no remote writes, releases, Android changes or dependency upgrades.

## Where the choice disappeared

1. Both [December 6 GenericIE](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/generic.py#L857-L885) and [December 12 GenericIE](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/generic.py#L857-L885) mark the direct media branch and derive an ID from the content subtype. They use a null video codec for this video and an explicit `none` for audio. Native final JSON still lacked dimensions for the direct clip.
2. `YtDlpMetadataReader` preserved the format, its ID and URL. The nullable codec fields remained unknown. Both results passed source validation and `MediaAvailabilityPolicy` returned Ready. Neither result was metadata-only.
3. `FormatSelector` could rank no known video stream. Its existing opaque fallback needed positive width and height in addition to the direct transport evidence. The HTML result met that condition. The direct result did not. `DownloadsView` populated zero qualities and disabled Add in Classic and Modern alike. Forcing the button would still have left the handler without a selection.
4. The characterization in `e0c9ee4` ran before production edits. The [qualification tables](STAGE-3N2-QUALIFICATION.md) report both routes, traffic and completed files.

## User workflow and selection contract

In local **Downloads**, analyze the link in Classic or use the **Video** chip in Modern Dashboard. With automatic container selection, the eligible single result shows **Original • resolution unknown**. Keep the original video, apply the reviewed `aac` preset, or select manual M4A in Advanced. Confirm the editor and click Add. Archive recording is optional.

* `QualityPreset.Original` is contextual. The shared selector returns it only on an explicit local request. The normal preset list, Batch, Remote, LIVE, search and playlist availability checks do not request it. A known-height page still follows its original path. No codec, dimension, bitrate or alternate stream is synthesized.
* The gate requires a Ready video with one GenericIE direct MP4 format, its expected ID and video extension, matching HTTP(S) transport and source URLs, no user information in the authority, no DRM indication and absent dimensions and codec facts. The approved URL and the final address must agree. A suffix or MIME label alone cannot authorize a download or establish valid media. Existing [3G](STAGE-3G-REPORT.md) and [3H](STAGE-3H-REPORT.md) no-format rules remain in force. Parsed empty format lists are rejected at preparation even with a native selector.
* A previously selected height limit or audio-only preference requires an explicit selection of Original. A named preset with an incompatible quality is refused. Auto and the existing MKV path allow provisional selection. Explicit MP4 and WebM compatibility still need known codecs. The editor checks a different exact ID, multiple streams and explicit keep-video options, with a localized explanation. The four new strings cover all 16 active languages.
* Editing a URL cancels pending analysis and clears a previous preview. A late response must pass the cancellation and analysis identity checks before it can replace the model. Duplicate confirmation checks the same preview again. No additional History scan, network probe, remote FFprobe or dimension detection process was added.

## Execution and publication

The existing queue stores `original`, the source, media ID, exact format selection and the local probe requirement. No schema migration is necessary. A retry preserves the approved selection. The executor checks the stored analysis or the result of an already required refresh before replacing any metadata. A missing or changed identity requires new approval.

Automatic MTD selection and the exact-ID policy use `b*[format_id=mp4]`. The bare token `mp4` would be a container selector. Reviewed native expressions, including the [3N](STAGE-3N-REPORT.md) AAC preference chain, keep their order. A fixed download-time guard requires direct GenericIE and the approved format. Repeated native match filters form alternatives, so a conflicting active legacy filter is refused. A single structured before-download record must also agree with the source URL. The comparison uses the existing sanitized process callback. The job still uses yt-dlp and the managed VOD workspace.

A misleading response can match the provisional metadata. The publication gate requires local stream evidence. For audio extraction the original is kept privately until its MP4 structure, ordinary video, audio and positive duration can be checked. The public result uses the [3N.1 packaging checks](STAGE-3N1-REPORT.md) for ADTS or MP4 audio. This can temporarily require space for the source, the extracted file and publication staging. The original does not become an extra public artifact. The existing failure retention and successful cleanup policies apply.

The [publication journal](ARTIFACT-PUBLICATION-AND-RECOVERY.md) also covers the ordinary Original case. The verified candidate remains read-locked through planning and publication. Its primary receipt carries the actual container, codecs and duration. History and [archive confirmation](DOWNLOAD-ARCHIVE-RECOVERY.md) follow publication. Completed details use those saved facts. Existing files, historical evidence and previously stored jobs are untouched.

## Limits

The new path targets the observed single GenericIE shape. It provides no guarantee about unknown codecs at analysis time. A source may replace the bytes at the same address while retaining its ID and metadata. The app verifies the delivered file and hashes the publication. It cannot prove the identity of bytes it never acquired during analysis. Structural checks also cannot certify every decoded frame or player. See the [evidence and exclusions](STAGE-3N2-QUALIFICATION.md).

The [option progress ledger](YTDLP-OPTION-PROGRESS.json) stays at **250 groups and 317 spellings**, including 176 integrated groups (42 partial), 32 baseline, 25 pending and 17 unavailable.
