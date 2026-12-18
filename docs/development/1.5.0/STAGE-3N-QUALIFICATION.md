# Windows 3N qualification

## Baseline and comparison

The pre-change Release selection ran 122 tests successfully, including both spellings in direct Expert, picked config and guarded ordinary arguments. The baseline assertions are in commit `c3d4553`. Both spellings were refused in all three routes. Final tests keep ordinary arguments blocked and require a reviewed build for either Expert entry.

| Official Windows x64 | SHA-256 of executable | Parser examined |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [options.py at 8e2116f5](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L153-L159) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [options.py at 86991dfe](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L153-L159) |

The two executable version probes and help sections agreed on all five expansions. Both local pinned parser files had SHA-256 `a50a078d5ce8d59e9814783559a83442de15d8cc43dfb8da2cd6648ba1839672`. The callback inserts the expansion at the front of the remaining argument list. A falsy value returns early upstream. MTD rejects an empty or missing name. The source files were inspected as text. Only the approved binaries executed.

## Native results

Each binary ran 20 base and 3 supplementary scenarios, each with short, long and explicit argument forms. All 69 invocations per binary exited successfully. Within each triple, selected IDs, requested paths, final names, demuxers, codec lists and durations agreed. An HTML5 page referenced a DASH manifest, a complete MP4 and an English VTT file. The mixed DASH manifest exposed 160×90 H.264, 320×180 VP9, MP3, AAC (mp4a.40.2) and Opus. A second manifest offered only VP9 and Opus. A third restricted split streams to H.264 and AAC. A supplementary manifest also advertised the same AAC track as `aac` at a lower rate, so the first branch could be distinguished from the second. The server bound only to loopback.

| Native scenario | Selected ID | FFprobe result |
|---|---|---|
| mp3 on mixed input | mpeg | MP3, one MP3 stream, 1.000 s |
| aac on mixed input | aac | .m4a, MOV family, one AAC stream, 1.000 s |
| aac with both AAC spellings | preferred | .m4a, MOV family, one AAC stream, 1.000 s |
| mp3 or aac with only Opus audio | fopus | One MP3 or one AAC in MOV-family .m4a, 1.000 s |
| mp3 from complete MP4 | mp4 | One MP3, 1.000 s |
| aac from complete MP4 | mp4 | .m4a with raw AAC demuxer, one AAC stream, 1.024148 s |
| mp4 on mixed input | avc+aac | MP4, H.264 and AAC, 1.000 s |
| mp4 without preferred codecs | vp9+fopus | MP4, VP9 and Opus, 1.001 s |
| mkv on mixed input | vp9+fopus | Matroska, VP9 and Opus, 1.008 s |
| mkv on restricted split / complete input | avc+aac / mp4 | Matroska, H.264 and AAC, 1.023 s |
| mp4 then mkv | avc+aac | Matroska, H.264 and AAC, 1.023 s |
| mkv then mp4 or repeated mp4 | avc+aac | MP4, H.264 and AAC, 1.000 s |
| aac then mp3 / mp3 then aac | mpeg / aac | MP3 / AAC in MOV-family .m4a, one stream, 1.000 s |
| `-S res` before / after mp4 | avc+aac / vp9+aac | MP4 with H.264 / VP9 and AAC, 1.000 s |
| `--remux-video mkv` before / after mp4 | avc+aac | MP4 / Matroska, 1.000 / 1.023 s. Merge stays MP4 |
| mp4 plus sleep in simulation | avc+aac | Page and manifest requests only |
| sleep with `-f b --write-subs` | 1 | VTT and MP4 with H.264 and AAC, 1.000 s |

FFmpeg stream-copy SHA-256 on the original MP4 and the MKV results from complete input, restricted split input and the forward pair agreed for both streams in every native spelling on both builds. Video had 13,854 bytes and digest `14a707318ac6180760dd429f9b641286ae0d37d5703895956eecfda1a52320c4`. Audio had 5,379 bytes and digest `6770fc8a05ae1b58a9eeae974d791c3c4ef2b1cfb8e85d823c7f552d86b7de4a`. The changed presentation duration reflects packaging. These hashes cover ordered stream payloads, excluding container overhead.

| Original | SHA-256 in the base native series |
|---|---|
| clip.mp4 | `8eafef70ffa3c238513e6af45b5d4709260ac1506157b3f88edb23c02f8da65b` |
| avc.mp4 | `3bf9011f442df58d34f69a70ffb6a65212522a3003b0c0f06bcf233d1966eaac` |
| aac.m4a | `a908f2f6a4dbe6a6ccdf280a5cdcb388d3e7a7ce51ae65c5e72e5d9c610b765a` |
| mpeg.mp3 | `4b610b92532cfbebc47f370fda11a68f01c8e0c06c82318e5d4fe7f3c2dedfcc` |
| vp9.webm | `a92ec77e110d7c3eed6b4853f942e486b3c5542d823e15531c15c9bc9cc5a19e` |
| opus.webm | `9bee785cd255f46d7cf832e1efdc0dbf70b5cc02a943d24f8c6000732926f5ca` |

The supplementary and application series regenerated the files. Each run's `originals.json` retains its actual hashes, including varying WebM container bytes. All eighteen originals were rechecked against their own receipts.

## Pacing

These are differences in seconds between consecutive **server arrivals** measured with a monotonic clock. The three columns concern different phases. Processing between requests contributes to the measured intervals. Native media sleep is randomized within 10–20 seconds.

| Build and spelling | HTML to MPD, request pacing 0.75 | MPD to VTT, subtitle pacing 5 | VTT to MP4, media pacing 10–20 |
|---|---:|---:|---:|
| .06 short | 0.922 | 5.313 | 11.687 |
| .06 long | 0.891 | 5.328 | 11.562 |
| .06 explicit | 0.828 | 5.328 | 12.765 |
| .12 short | 0.906 | 5.312 | 10.766 |
| .12 long | 0.890 | 5.313 | 17.203 |
| .12 explicit | 0.922 | 5.281 | 16.125 |

The model checks each emitted phase and exercises the four numeric values with a controlled timer. A separate controlled clock advances the real Expert service deadline to 44 and then 45 seconds during a live local wait. The UI cancellation trial clicks Cancel after the initial HTML request. Both paths check that the manifest request never arrives. These checks are independent of native timing measurements.

## Application evidence

The Windows Release build succeeded with zero warnings and zero errors. The test selections below overlap. Each row reports its own outcome.

| Selection | Passed / executed | Scope |
|---|---:|---|
| before.trx | 122/122 | Pre-implementation admission and security |
| model.trx | 163/163 | 3N models and translations, guarded options, 3E.3 config, 3M cache and host |
| review.trx | 30/30 | 28 model and language checks plus two host reviews with real tool identity |
| app06.trx | 9/9 | .06, two Expert host flows and seven VOD publications |
| app12.trx | 9/9 | .12, same selection |
| confirm06.trx and confirm12.trx | 4/4 | Expert runs with explicit confirmation of HTML delivery before cancellation and deadline |
| regress.trx | 86/86 | Config, named presets, cache, 3L, 3K including real process recovery, 3F.5 |
| expert-regression.trx | 13/13 | Standalone admission plus two armed native Expert utility suites |
| offline.trx | 1/1 | Isolated 3L process and network monitor, cache preference on |

No skips in these selections. An earlier exploratory run (`first.trx`) had 34 passes and two failed assertions. Expert had left the output directory absent and the test attempted to enumerate it. The fixture now creates the empty directory before launching Expert and verifies that it stays empty. The reruns also check deadline expiry, collisions with named presets and cancellation during a real media wait.

The first application server reported a connection reset while sending a response. A request arrival alone cannot prove that the extraction wait has started. The final Expert reruns used a new server and logged the completed HTML write in `confirm/sent.jsonl`. After that signal the host continued processing UI work for 200 ms before Cancel, or waited 200 ms before advancing the deadline clock. All four cancelled and four expired runs had one completed page and zero subsequent manifest requests. The four uninterrupted controls had measured page-to-manifest gaps of 0.843–0.890 s. The independent final VOD check also verified exactly one file and a matching digest in each of the 14 output folders.

**Model and security.** The policy tests cover both spellings, empty, missing, unknown or case-changed names, the end-of-options boundary, prohibited options on either side, oversized and repeated programs, ordered explicit overrides, an unknown build, missing FFmpeg at composition, config file replacement, Unicode and spaces, nested fixed aliases, redaction and explicit cache opt-out. Recomposition of a saved MKV request succeeds on each compatible identity and fails for an unreviewed runtime. Translation checks cover all nine new keys in all 16 active catalogs.

**ModernFormsNext test host.** Tests attach the shared dialogs to Classic and Modern Dashboard owners. They exercise catalog insertion, review without a URL, both command orders, explicit Run and Cancel, the Advanced search and picker, changes to the draft between Review and Apply, audio conflict, double confirmation, Cancel and a second editor after queue admission. A changed draft refused the prior approval and kept both container fields empty. A conflicting MP3 choice was blocked. Cancellation left the original intent intact. These are form-host tests. They construct the dialogs and call the existing admission service with the accepted output. They do not automate the native shell menu or click through the main window's Analyze and Add buttons.

**Expert with real tools.** Both orders returned `avc+aac` in both shells on both binaries. There was one manifest request per run and none during preview. Standalone MKV returned `vp9+fopus`. MP3, AAC, fallback AAC and MP4 followed by `-S res` returned `mpeg`, `aac`, `fopus` and `vp9+aac`. The config-based MP4 plus sleep simulation with explicit `--no-cache-dir` made only the page and manifest requests. The four measured gaps in the application series were 0.906–0.922 s. Selecting the other runtime for the captured config failed before a request. Queue, History, the fixture archive and the pre-created output folder stayed empty.

**VOD with real tools.** Every trial admitted the accepted values, changed the second editor's selector to `123`, shut down, reopened the profile and compared the saved intent before starting work. A separately stored same-name MTD preset retained quality 480 and no media override. A second reopening checked completion, exactly one History row and exactly one archive receipt. Outputs were verified with FFprobe. The ID evidence for VOD comes from unique requested representation paths mapped to the fixture manifest, while Expert and the native comparison printed IDs directly.

| Each binary | Host | Requested representation | Observed result |
|---|---|---|---|
| mkv | Classic and Modern | mp4 | One MKV, H.264 and AAC, 1.023 s. Both stream hashes equal the original |
| mp3 | Classic and Modern | mpeg | One MP3, one MP3 stream, 1.000 s |
| mp4 | Modern | avc+aac | One MP4, H.264 and AAC, 1.000 s |
| aac | Classic | fopus | One .m4a, MOV family, one AAC stream, 1.000 s |
| sleep | Classic | mp4, existing `b` selection | One MP4, H.264 and AAC, 1.000 s |

For sleep, cancellation followed the metadata refresh and the transfer process's MP4 probe. Both profiles had exactly two requests after a further 21 seconds, no History row and no archive receipt. A manual retry retained all four pacing fields. The final probe-to-transfer gaps were 14.937 s on .06 and 17.750 s on .12. The complete file digest matched the original MP4 in both profiles. Subtitle timing is established by the native fixture. The app tests separately check the typed subtitle command.

**Regression boundaries.** The 3K trials exercised schema 11, both working-file choices, process death and publication replay including a cut after primary rename. The 3F.5 trials covered large payload references, corruption, write refusal, restart cuts and presentation. No prior copies were reused. The monitored 3L flow recorded three processes before and after the operation, zero additional source or application HTTP requests and two shortcut files. Stage 3M regressions exercised explicit opt-out, filesystem ownership, interrupted cleanup and host behavior. The older TLS cache population experiment was outside this selection.

## Reproduction

Use an isolated Windows profile and new directories for each series. The evidence root for this run is `%TEMP%\MTD-1.5.0-Stage3N-Q1`. No generated files are required in Git.

1. Supply absolute verified paths in `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO`. Run `py -3.10 scripts/Qualify-YtDlpPresets.py <fresh-root>`. The final harness combines the original 60 comparisons and nine supplementary comparisons per version. The original run retained separate `native1` and `supplement` directories. See per-build `matrix.json`, `originals.json` and `server.jsonl`.
2. Run the same script with a second fresh directory and `--serve`. Wait for `origin.txt`. Set `MTD_STAGE3N_SERVER` to that directory, `MTD_STAGE3J_EVIDENCE` to a new absolute profile root, and `MTD_STAGE3A_YTDLP` to the build under test. Stop by creating an empty `stop` file in the server directory. The server also expires after 30 minutes.
3. Build `ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj` in Release with `-m:1 /p:UseSharedCompilation=false`. Run `dotnet test` on that project with `-c Release --no-build`, TRX logging and filter `Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3NExpert|Fixture=Stage3NVod`. Repeat native fixtures with the other binary and a fresh profile root. Each saved `proof.json` contains the typed intent, observed IDs, FFprobe response, request times and file digest.
4. For targeted regressions use `Stage3EExpert`, `Stage3M`, `Stage3MProcess`, `Stage3MUI`, `Stage3L`, `Stage3LUI`, `Stage3K`, `Stage3KProcess`, `Stage3KMedia` and `Stage3F5` as Fixture values. Include named preset tests. Set `MTD_STAGE3J_REQUIRE=1` for tool-dependent 3K coverage. Arm the 3D Expert runs with `MTD_STAGE3D_EXPERT` pointing to fresh evidence. Run `Fixture=Stage3LOffline` alone with `MTD_STAGE3L_OFFLINE=1` and `MTD_STAGE3L_OFFLINE_EVIDENCE` set to a new JSON path.

Native Windows desktop, high-DPI/accessibility interaction, external providers, authenticated sources, custom builds, physical disk exhaustion, full release packaging and long load tests were not run. The scope was targeted local qualification. No Android, framework or release operations were involved.
