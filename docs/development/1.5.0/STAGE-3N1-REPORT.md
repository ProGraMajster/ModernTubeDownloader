# Windows 3N.1 verified AAC, M4A and MP4 publication

**Confirmed defect.** On the complete H.264 and AAC clip, both typed AAC paths published ADTS under a public `.m4a` name. The original queue and History both pointed at that file. The corrected publication uses `.aac` for exactly the same bytes. An explicit M4A request and the two AAC cases that produced real MP4 audio retain `.m4a`.

## Baseline and scope

The initial checkout was `work/1.5.0` at `94d41941a7b59365f9356b25abdb036993048fee`. The 3N sequence was `c3d4553`, `dbc067a`, `d679d15`, `94d4194`. The release tag `v1.4.1` and `master` still resolve to `adb46a5961c69d270e4ed872e0a6cd383981b493`. Work used the existing checkout. The two pre-existing untracked maintenance and 1.4.1 publication files remain outside these commits.

Reviewed [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113), [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). No issue, release, Android or framework change was needed. [3N](STAGE-3N-REPORT.md) and [3K](STAGE-3K-REPORT.md) retain their original scope and evidence.

## Why this happened

Both pinned [2026.12.06](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py#L488-L515) and [2026.12.12](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/ffmpeg.py#L488-L515) map the AAC target to the m4a filename extension and ADTS muxer options. Copying AAC out of a complete MP4 retains those muxer options. An existing M4A can stay in its container. The Opus conversion takes the encoder quality branch and the M4A filename selects the MP4 family. Explicit M4A uses the AAC stream-copy route with bitstream adaptation on this clip.

The Windows editor reviews the expansion, applies typed fields and passes the approved values to DownloadPreparation. Queue admission captures the typed snapshot. The restored job passes the media invocation to yt-dlp. The returned marker identifies a private file. Before 3N.1, DownloadJobExecutor.VerifyTypedMediaAsync accepted either demuxer under the m4a suffix and returned that suffix. Default naming used it directly. Typed output also rendered the suffix into the template, then DownloadOutputArtifacts derived the primary format from the private path again. DownloadArtifactPublisher uses that primary suffix when reserving the complete group. Fixing the preview or template alone would have left the second decision intact.

## Publication rules

1. Keep the approved selector, format sort and post-processing intent. The decision uses the typed target, independent of how it was chosen. The existing named preset resolver projects the same media intent. No preset name lookup or schema migration is required.
2. Validate the owned private result with the constrained local probe. Check format, error output, positive duration, stream kind, count and codec. Ignore attached pictures under the existing cover policy. Validate ADTS frame boundaries to EOF or inspect top-level MP4 box sizes, file type and movie and media data. A raw AAC result gets `.aac`. AAC in an MP4 audio file gets `.m4a`.
3. Only an explicit M4A request can invoke the new private stream-copy fallback. It uses a fresh file with overwrite disabled. Check ordered AAC packet hashes, count, duration and timestamps. If safe wrapping is unavailable, preserve the working material and report the M4A requirement. The two 3K working-audio retry choices still use their own verified source and generation receipts.
4. Recheck the prepared file after approved processing. Hold its bytes stable through publication. Resolve the public format before `%(ext)s`, collision handling and the first durable plan. Carry the same suffix and optional probe facts on the primary receipt. Default typed AAC, M4A and MP4/MKV remux or recode jobs also use the existing journal. They inherit its group numbering or refusal and verified staging. This can require a second copy's worth of free space.
5. Replay committed paths before fetching media. Existing `.m4a` journals, published files and old History paths are left intact. The UI displays the anticipated options before download. Completed queue details use the matching published primary and display its path, packaging and actual codecs. Old records without probe facts show the path. History does no bulk probing.

The fallback DASH stream selection produced MP4 with VP9 and Opus. The MP4 sort remains a preference and triggers no implicit recoding. Applying MKV after MP4 retained the earlier sort. Applying MP4 last produced MP4 with the same H.264 and AAC streams. MKV alone chose VP9 and Opus. See the [full matrix, evidence and limits](STAGE-3N1-QUALIFICATION.md).

## Boundaries

The fallback accepts a bounded, single-configuration subset of MPEG-4 AAC-LC ADTS. File structure and packet checks do not certify every decoded sample or playback on every device. The verification applies to new typed Windows VOD publications. Existing Expert, LIVE, playlist join and browser/remote boundaries stay in place.

The [inventory](YTDLP-CAPABILITY-MATRIX.md) and [progress register](YTDLP-OPTION-PROGRESS.json) remain unchanged. The 250 public groups cover 317 spellings, 176 integrations including 42 partial, 32 baseline groups, 25 pending and 17 unavailable. This correction adds zero option groups. No publication or GitHub mutation was performed.
