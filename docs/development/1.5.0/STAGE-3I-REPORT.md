# Windows 3I — Public comments and MKV metadata

The stage started at `6264e17216a9e0827f92f70e185c599751953702` on `work/1.5.0`, after the local Stage 3H commits `a24b8e6`, `e0c300d` and `6264e17`. The branch and peeled v1.4.1 tag for the 1.4.2 hotfix both pointed to `adb46a5961c69d270e4ed872e0a6cd383981b493`. Review covered the versioned inventory, typed configuration, shared editor, media, sidecars, Expert and compatibility issues. [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) · [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) · [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) · [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113) · [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116) · [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) · [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119)

## Public JSON and comments

In Classic or Modern, use **Advanced → Comments**. Select **Save comments in the video's JSON file** and explicitly enable the companion JSON. The editor displays its name and limits before approval. A named preset uses the same settings for approved Batch rows. To keep the companion without comments, turn the comment choice off while leaving the companion enabled. Older snapshots default to comments off. The new snapshot freezes the explicit choice. [Output and public schema](YTDLP-OUTPUT-TEMPLATES.md)

The managed queue asks for comments after duplicate and archive admission gates and after verifying the primary artifact. The dedicated command is limited to a verified public YouTube watch ID and uses a pinned, leased executable. One probe runs at a time across ordinary jobs, Batch and explicit retries. It uses no account cookies, user config, plugins, cache or external JavaScript components. Native controls are 100 total, 100 parents at most, 100 replies at most, five replies per thread and depth two. The process has a 30-second deadline, 5-second socket timeout, zero retries and 0.35-second extractor request pacing. This permits at most 86 paced extractor request starts in the deadline, including the first unpaced start. It does not measure transport redirects. The application stops the process at a 2,097,152-character UTF-16 capture budget per stream and caps the public section at 1 MiB. The count cap and request pacing limit extractor work before export. Neither the parser nor the probe guarantees a complete discussion. [Pinned request pacing](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/common.py)

The only exported comment fields are text, optional Unix-seconds timestamp, and an optional one-based link to a retained parent. Status and count distinguish an empty successful result, disabled source, unsupported route, unknown completeness, and limited results. Failed or timed-out probes produce a missing optional sidecar and a queue warning. An explicit sidecar retry verifies and reuses the publication journal. Cancelling the parent job follows canonical job cancellation. Public author-entered text can itself contain personal information.

The application strips embedded comment collections from normal video metadata before persistence. Legacy public JSON now uses the same allowlist as typed output, while compatible private metadata continues to preserve non-comment fields. Searching, opening playlists, checking formats and replaying existing publications use their original non-comment routes. [Artifact publication and recovery](ARTIFACT-PUBLICATION-AND-RECOVERY.md)

## Local Expert MKV metadata

Open **yt-dlp Expert CLI → MKV metadata**, pick an existing MKV and output folder, and optionally select a metadata JSON. Review the destination and attachment choice, then run. With attachment enabled, FFmpeg stream-copies the existing streams and adds one `mtd-metadata.json`. The attachment derives from an allowlist and excludes comments even if the picked file contains them. FFprobe verifies the original stream topology, dispositions, chapters and foreign attachments. FFmpeg extracts the added attachment under an owned name for length and SHA-256 verification before publication.

With attachment disabled, the result is a byte-identical copy. The original, existing attachments and any conflicting destination are preserved. MP4 is rejected before execution. Both tools must be available. The operation has an isolated workspace and does not participate in Downloads, History or Download Archive. [Expert file operations](EXPERT-CLI-FILE-OPERATIONS.md)

## Catalog result

| Group | Before | After |
|---|---|---|
| `--write-comments` / `--get-comments` | Inventoried, pending | Managed, representative online provider and application projection |
| `--no-write-comments` / `--no-get-comments` | Inventoried, pending | Managed, representative native negative and application sidecar exclusion |
| `--embed-info-json` | Inventoried, pending | Managed, representative local Expert MKV attachment |
| `--no-embed-info-json` | Inventoried, pending | Managed, representative unchanged local Expert MKV copy |

Versioned inventory totals remain 250 groups and 317 spellings. Integration moves from 163 to 167 groups, including the same 35 partial groups. Prior workflows remain at 32, pending moves from 38 to 34, and unavailable remains at 17. Aliases retain their original groups. [Generated coverage](YTDLP-OPTION-PROGRESS.json) · [Qualification](STAGE-3I-QUALIFICATION.md)
