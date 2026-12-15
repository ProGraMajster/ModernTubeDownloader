# Stage 3F report

The Windows work started from `8313e35` on `work/1.5.0`, which includes Stage 3E at `b8bbfb5` and the Android Alpha C commits. The v1.4.1 hotfix base remains `adb46a5961c69d270e4ed872e0a6cd383981b493`. The branch uses .NET 11, C# 15, and ModernFormsNext 1.12.1. The review covered roadmap #108 and issues #113 and #115–#119. [Roadmap](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108)

The first Release build on this branch exposed an ambiguous Windows Batch Import failure type after the Android Core additions. Qualifying the existing Services type restored the build and preserved the Batch Import behavior.

## Recovery and transfer

- The Windows controller terminates an integration host at an acknowledged persistence boundary, opens the same isolated profile in a new process, requests retry explicitly, and opens it a second time. Publication resumes against the persisted artifact paths, sizes, and digests before contacting the origin. A matching published artifact is reused. A same-size replacement, a missing required file, or an occupied destination prevents completion.
- An initial process run exposed a History replay defect. A previously saved row retained its identity but acquired a new completion timestamp after retry. Replay now reuses the saved row when the job, destination, partial status, and complete set of journal-verified artifacts match. A fresh row is still written when the published facts differ.
- Managed direct HTTP resumes at the exact persisted offset with a matching strong validator and prefix. A changed ETag at the same length or bytes beyond the checkpoint leads to a fresh piece, with the old piece retained. The HLS and DASH tests cancel an active native download and independently reopen the queue. Both verify an unchanged retained part, a request for the first segment of the replacement, and all 30 decoded frames of the replacement.
- Expert detected the owned Deno on both reviewed Windows executables. The offline provider solved a controlled signature vector with EJS scripts that hash-match the Windows bundles. The authorized online source returned formats without a recorded solve on either runtime, so the end-to-end online gate remains open. [Upstream EJS runtime and packaging guide](https://github.com/yt-dlp/yt-dlp/wiki/EJS)

## Original video during audio extraction

Classic, Modern Dashboard, and named presets use the same Advanced media editor. The reviewed scope is one complete HTTP(S) MP4 with video and audio, native selector `b`, M4A extraction, and a standard transfer. The resolver limits the native selector to progressive HTTP(S) MP4 for either explicit setting. Queue validation rejects playlists, LIVE, cuts, subtitles, additional post-processing, multi-stream modes, and transfer overrides for this choice. Sources without a matching format receive the localized scope error.

The positive choice uses the native `--keep-video` setting and an explicit `before_dl` path marker. The reported original must be a nonempty regular file in the owned attempt workspace, with the expected name relationship to the M4A and with video and audio confirmed by FFprobe. Publication creates a required `AdditionalMedia` artifact named `<stem>.original.mp4`, retaining its probe facts, size, and SHA-256. The pair shares the canonical publication journal and one History row. A collision uses the existing common stem policy, and the destination budget accounts for both files before staging. The negative choice publishes only the current job's M4A.

The two explicit choices use snapshot schema 9. An omitted setting preserves the existing extractor behavior and schema selection for older jobs. Named presets and their portable representation carry the optional intent. The reviewed parser applies the last flag, with `-k` acting as an alias of `--keep-video`; the typed job emits one resolved value. [Per-group implementation evidence](YTDLP-OPTION-PROGRESS.json)

## Inventory

| Classification | Starting HEAD | Stage 3F |
|---|---:|---:|
| Integrations across documented scopes | 154 | 156 |
| Baseline workflow groups | 32 | 32 |
| Pending implementation | 47 | 45 |
| Unavailable | 17 | 17 |
| Public option groups | 250 | 250 |

The inventory counts the positive and negative parser entries individually under one application setting. The short alias shares the positive row. [Capability matrix](YTDLP-CAPABILITY-MATRIX.md)

## Next gate

Qualify the full Windows desktop process with an isolated profile. Find a reproducible authorized online source that exercises the Deno provider through Expert. Then use evidence from the still-pending groups to choose the next narrow Windows integration. [Stage 3F qualification](STAGE-3F-QUALIFICATION.md)
