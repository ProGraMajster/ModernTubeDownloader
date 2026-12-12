# ModernTubeDownloader 1.5.0 Stage 2B

Date 2026-12-12 · Branch `work/1.5.0` · Stage 2A parent `0a6bb0006c041a5de8ad9f94d51f7813919a9d9f`. Scope is the first production slice of #111, coordinated with #109, #110 and #130. [Roadmap #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [Typed execution #111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111)

## Delivered

- The Windows queue freezes accepted subtitle configuration and provenance for new Desktop, Batch and approved Remote jobs. A saved job retains its intent through retry and recovery. Jobs from older profiles use the existing behavior. [Snapshot and migration](YTDLP-JOB-SNAPSHOT-MIGRATION.md)
- The actual executable acquired for a typed subtitle invocation determines the profile. Exact reviewed bytes enable the audited subtitle semantics. Version or variant changes re-enter compatibility review through the same lease and composer. Legacy operations continue through their existing guard. [Runtime compatibility](YTDLP-RUNTIME-COMPATIBILITY.md)
- The shared invocation boundary preserves output modes, auth, progress and process ownership. The typed policy covers nine public subtitle groups. FFmpeg embeds the subtitles and the VOD executor publishes the result. [Option engine](YTDLP-OPTION-ENGINE.md) · [Subtitle mapping](YTDLP-FIRST-TYPED-SLICE.md)
- Settings reports the safe legacy mapping candidates, remaining values, conflicts and blocked reasons. The raw input remains a local settings value. Only managed subtitle preferences use typed execution in this increment.

## Validation

Validation uses the existing isolated Stage 2A candidate. The real-media fixture uses official Windows x64 yt-dlp `2026.12.06`, Deno `2.9.9` and FFmpeg/FFprobe `N-129923-ga50110f517-20261212`, with generated H.264/AAC HLS and WebVTT served on loopback. The source selects a manual English track. The fixture checks containers, codecs, streams and final sidecar state from queue output. Automatic-source selection is covered with FakeTool and portable policy tests. [yt-dlp release](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) · [Deno release](https://github.com/denoland/deno/releases/tag/v2.9.9) · [FFmpeg build channel](https://github.com/yt-dlp/FFmpeg-Builds)

| Gate | Evidence |
| --- | --- |
| Portable resolver and model | 12 passed in `core-stage2b.trx`. Layer precedence, explicit empty and reset, negation, aliases, conflict/dependency, required tool and target/runtime rejection. |
| Windows workflow regressions | 471 passed in `windows-stage2b.trx`. Registry resources, Settings and v1.4.1 profiles, immutable intent after restart/retry, executable replacement and in-place changes, Batch and preset changes, History, LIVE, Organizer, guarded arguments and Remote admission. |
| Before/after argv and credentials | The FakeTool workflow compares the historical subtitle builder against the typed fallback admission and verifies managed VOD separation, cookie ownership and redaction. |
| Runtime facts regeneration | `reproduced-subtitle-catalog.json` matches the shipped nine parser groups. The existing inventory regression passes against the captured help and parser. |
| Real artifacts | 1 passed in `real-stage2b.trx` with four queue runs. See `media/real-subtitle-results.txt`, FFprobe JSON, `fixture-tool-identities.json` and `artifact-sha256.json`. [Reproduction](TEST-STRATEGY.md#stage-2b-focused-gates) |

| Queue fixture | Verified media | Subtitle stream | English SRT sidecar |
| --- | --- | --- | --- |
| Embed and keep | MP4 | `mov_text` | Present, converted from WebVTT |
| Embed only | MKV | `subrip` | Absent |
| Sidecar only | MP4 | None | Present, converted from WebVTT |
| Subtitles disabled | MP4 | None | Absent |

Real site-specific automatic captions, live third-party providers, native UI automation, the desktop release matrix and Android device execution were outside this qualification. The new messages have English and Polish wording. Other installed locales currently carry English text for the new entries.

## Environment and handoff

Test output and tool evidence remain in `%TEMP%\MTD-1.5.0-Stage2A-20261211\stage2b-evidence`. Reusing the candidate avoided a second complete source copy. Earlier automatic scratch cleanup was blocked and the directories were preserved. Scratch sizes below are summed file lengths. At the final check the three removal candidates belonged to the local user and contained no Git administration or reparse points. No running process had a matching executable path or command line. Preserve the sibling archives and evidence.

| Exact directory | Measured bytes | Disposition |
| --- | ---: | --- |
| `%TEMP%\MTD-1.5.0-Stage1-20261211\baseline-src` | 1,013,388,608 | Reproducible Stage 1 source and build copy. Eligible for manual removal after rechecking active use. |
| `%TEMP%\MTD-1.5.0-Stage2A-20261211\baseline` | 1,013,679,389 | Reproducible Stage 2A baseline. Eligible for manual removal after rechecking active use. |
| `%TEMP%\MTD-1.5.0-Stage2A-20261211\candidate` | 2,468,491,482 | Reused test checkout copy. Eligible once no longer needed for Stage 2C and the commit and receipts remain available. |
| `%TEMP%\MTD-1.5.0-Stage2A-20261211\sdk-probe` | 343,323 | Keep the prior Android SDK smoke inputs and output. |
| `%TEMP%\MTD-1.5.0-Stage2A-20261211\desktop-publish` | 260,307,172 | Keep the prior desktop packaging evidence. |

The released `v1.4.1` commit `adb46a5961c69d270e4ed872e0a6cd383981b493` remains the `master` base for an independent 1.4.2 hotfix. Existing untracked repository files were excluded.

Start #131 as an isolated runtime proof on physical arm64. Use the same portable contracts with an Android-specific build identity. Prove independent runtime startup, local media output with the PC unavailable, cancellation and OS lifecycle before starting the production Android queue or UI. In Windows, the next option family should be format selection and one audio/remux operation with exact-runtime and output evidence. Keep #111 open while its remaining acceptance work is outstanding. [Android runtime proof plan](ANDROID-RUNTIME-POC-PLAN.md) · [Implementation sequence](IMPLEMENTATION-ROADMAP.md)
