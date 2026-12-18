# Windows 3N.2 • Qualification

## Scope and evidence

Release on Windows x64, SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The source baseline was `530863db39d1e2ea69bd2d0ae9978f9411f1c881`. Characterization `e0c9ee4` precedes production changes in `8582d77`. The final test and fixture changes are in `f8dd0e6`. See the [implementation report](STAGE-3N2-REPORT.md).

Raw TRX files, native JSON, local HTTP receipts and isolated profiles are under `%TEMP%\MTD-1.5.0-Stage3N2-Q1`. Baseline profiles use `baseline06` and `baseline12` with the `media` server. Final profiles use `finalProfiles06` and `finalProfiles12` with the `origin` server. The clip SHA-256 matched across servers and with 3N.1. The two servers ran at different times. Each case used a fresh URL key and profile. The tests used synthetic media and isolated app data. They needed no public media, browser cookies, Android device or desktop interaction.

The executables matched the [3N.1 manifest](STAGE-3N1-QUALIFICATION.md#runtime-and-evidence-isolation), including FFmpeg, FFprobe and Deno. Both version commands and the final JSON version fields agreed with the respective yt-dlp build.

| yt-dlp | Windows executable SHA-256 | Pinned direct-media code |
| --- | --- | --- |
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [GenericIE 8e2116f](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/generic.py#L857-L885) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [GenericIE 86991df](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/generic.py#L857-L885) |

Both pinned `generic.py` files had digest `c84d422b5da0033acba88bc66bd58456cfd3bae4e0425bc7c93d1cd33489c339`. Source was inspected as text. Native `-J` captures and the actual local analysis responses were examined separately.

## Native result, parser and availability

| Input | Final process result on both builds | Parsed evidence in Downloads |
| --- | --- | --- |
| Direct HTTP video/mp4 | Generic, direct true, one format `mp4`, ext mp4, protocol http, video_ext mp4, audio_ext none. Missing width and height, null resolution and vcodec, absent acodec | ID mp4, nullable width, height and both codecs all null. Ready, metadata-only false |
| HTML5 source pointing to the same clip | HTML5MediaEmbed, one format `0`, ext mp4, HTTP source, 160 × 90, null vcodec, absent acodec | ID 0, width 160, height 90, both codecs null. Ready, metadata-only false |
| Direct audio/mp4 | Generic, one format `fmp4`, ext m4a, vcodec explicitly `none`, video_ext none | Explicit codec exclusion survives parsing. No Original video |
| Empty format array | Controlled info-JSON input on each binary. Strict flag returned exit 1 and zero results. Permissive flag returned exit 0, ID empty and zero formats | Strict empty response is unusable. A complete permissive response is metadata-only. Neither permits Original or native queue preparation |

The derived `audio_ext=none` on the combined MP4 describes the format extension. The absent `acodec` does not exclude audio. The tests separately reject explicit `acodec=none` and `vcodec=none`. For the empty case, the native test used `--load-info-json` with a synthetic empty list, as in 3G. The [3G control regression](STAGE-3G-QUALIFICATION.md) uses a controlled process to show Details and retry. The native MP4 control cases only used loopback URLs.

## ModernFormsNext host • Before and after

The tests use production MainForm and DownloadsView. They set the address, trigger Analyze in Classic or the Video chip in Modern, observe the completed parser result read-only and enumerate the quality control. The handler itself admits each eligible row. The original characterization checks the disabled button and empty queue on the direct route. Advanced uses the existing modal presenter. No injected UI metadata or forced button state was used.

| Binary | Shell | Route and parsed ID | Selector and Add before | Selector and Add after | Analysis before → after |
| --- | --- | --- | --- | --- | --- |
| 12.06 | Classic | MP4 · mp4 | Empty, disabled | Original, added | 1 GET / 21,412 B → 1 GET / 21,412 B |
| 12.06 | Modern | MP4 · mp4 | Empty, disabled | Original, added | 1 GET / 21,412 B → 1 GET / 21,412 B |
| 12.12 | Classic | MP4 · mp4 | Empty, disabled | Original, added | 1 GET / 21,412 B → 1 GET / 21,412 B |
| 12.12 | Modern | MP4 · mp4 | Empty, disabled | Original, added | 1 GET / 21,412 B → 1 GET / 21,412 B |
| 12.06 | Classic | HTML · 0 | Best, added | Best, added | 1 GET / 111 B → 1 GET / 111 B |
| 12.06 | Modern | HTML · 0 | Best, added | Best, added | 1 GET / 111 B → 1 GET / 111 B |
| 12.12 | Classic | HTML · 0 | Best, added | Best, added | 1 GET / 111 B → 1 GET / 111 B |
| 12.12 | Modern | HTML · 0 | Best, added | Best, added | 1 GET / 111 B → 1 GET / 111 B |

Each `analysis.json` contains the parser response, facts, availability, selector IDs, displayed labels, Add state and the request records collected before Add. `bytes.jsonl` counts HTTP response bodies written by the fixture, excluding headers and transport overhead. The server could send the entire tiny 21,412-byte clip in the original GenericIE GET, even during analysis. This does not measure how much the client consumed or predict traffic for larger files. The change added zero requests and zero response body bytes. The HTML analysis never requested the media. Execution traffic is separate.

## ModernFormsNext host • Queue reopen and publication

Each direct control case used an isolated profile. Classic used English and strict analysis. Modern used Polish with metadata-only analysis allowed. The archive was enabled through the Advanced controls in all cases. The video case left format and processing defaults alone. The AAC case reviewed and applied the built-in preset. The M4A case used the manual audio picker. The job was saved with work deferred. The fixture shut the service graph down, reopened it at the same path, compared the URL, job ID, `original` quality, selected format `mp4`, probe flag and frozen typed intent, then started the queue. A second reopen verified the persisted result. This exercises the application's normal persistence and startup paths in one test process.

| Runtime | Shell | Original | Preset aac | Manual M4A |
| --- | --- | --- | --- | --- |
| 2026.12.06 | Classic | V | A | M |
| 2026.12.06 | Modern | V | A | M |
| 2026.12.12 | Classic | V | A | M |
| 2026.12.12 | Modern | V | A | M |

| Result | Public file | Independent FFprobe | Bytes | SHA-256 |
| --- | --- | --- | ---: | --- |
| V | `clip [clip].mp4` | MP4, 160 × 90 H.264 + AAC, 1.000000 s | 21,412 | `8eafef70ffa3c238513e6af45b5d4709260ac1506157b3f88edb23c02f8da65b` |
| A | `clip [clip].aac` | ADTS, demuxer aac, AAC only, 1.024148 s | 5,715 | `ced67840063892fbd5a98237f4abf48a78b0aaf0e6a7a6c0d7c9841194b45ff5` |
| M | `clip [clip].m4a` | MP4 family, AAC only, 1.000000 s | 6,369 | `4930c601f02a028706508cf202691aec8befd3c8d6fd9be03d729b84b2a40c7b` |

V matched the source byte for byte. Audio checks compared the normalized ADTS digest, all 48 packets and presentation and decode timestamp deltas to the source. MP4 edit-list trimming explains the small duration difference. The preset saved `ba[acodec^=aac]/ba[acodec^=mp4a.40.]/ba/b`. Manual M4A used MTD selection. Each case made one request during analysis, zero on queue reopen before work and two in the transfer process. Each case had one public primary, one matching History row and one verified archive entry for the same job and `generic/clip`. The completed details formatter showed the final path, packaging and actual codecs. No History scan or playback was required.

## Service and negative controls

The following service tests used real processes and the same loopback server on both builds. They are separate from the 12 main-window jobs.

| Input or operation | Observed result |
| --- | --- |
| First 2,048 bytes of the MP4 | Private candidate failed verification |
| HTML error body advertised as video/mp4 with HTTP 200 | Private candidate failed verification |
| Audio-only MP4 payload advertised as video/mp4 | Ordinary video failed verification. The AAC case also failed the retained source check |
| Direct URL changes to the HTML page on the next request, profiled network | Metadata refresh detected the identity change. The original source and selected ID remained intact |
| Same change with preset AAC, no separate refresh | The invocation filter rejected the page and the required identity record was absent. Both change cases made two requests to the original path and zero to its alternate clip |
| Cancel while the delayed source is active, then retry | Cancellation left no final file or History. The normal queue retry retained ID mp4, published the source bytes once and produced one History entry. Archive disabled. Both strict and permissive modes passed |

The six refused jobs per build each ended Failed with an empty public directory, no History and no archive confirmation. A successful process exit by itself was insufficient. A MIME spoof can receive a provisional choice because the extractor reports the same facts as the real video. Verification remains necessary before publication.

In the form host, each shell on each build replaced a pending delayed analysis, then opened a valid MP4 with a saved 720p preference. Add remained disabled until Original was explicitly selected. Replacing the result with a real audio-only response cleared the old selection. A local 302 to the clip and a 404 supplied no usable Original action. The checks ended with empty queues and History. The server recorded each redirect and 404 separately in `status.jsonl`.

Policy tests also cover unavailable, private, LIVE, playlist, mismatched and multiple results, explicit exclusions, unsupported containers, invalid protocols, changed IDs, unsafe URLs, DRM, empty format lists, match-filter aliases and locale completeness. The regression selection includes the independent 3G/3H metadata-only and selected playlist checks.

## Test record

| Receipt | Passed | Coverage |
| --- | ---: | --- |
| `before06.trx`, `before12.trx` | 8/8 | Historical characterization, including four disabled direct Add actions |
| `final06.trx`, `final12.trx` | 40/40 | Per binary, four comparison cases, six full control jobs, six rejected jobs, two input changes and two cancellation/retry cases |
| `regression.trx` | 153/153 | Selector, source policy, 3G, 3H, 3N, preset review, 3N.1 verification, 3N.2 policy and focused UI and Batch cases |
| `prior06.trx`, `prior12.trx` | 24/24 | Per binary, all four 3N.1 window cases, three 3N.1 direct service cases and five 3N VOD regressions |

The final selection totals **217 passed, zero failed, zero skipped**. The baseline is counted separately. The final build completed with zero warnings and zero errors. The progress check exited 0 with the existing 250 groups and 317 spellings. Read-only checks matched all 81 recorded 3F.5 synthetic marker digests. No large benchmark or process termination suite ran.

Development runs are retained outside Git. The first server startup incorrectly included in-memory negative fixtures in the disk probe list. Those fixtures are now attached after the original media manifest is built. The first execution guard used a plain diagnostic line whose URL was redacted, causing false rejections. A structured callback fixed the comparison while preserving redaction. An intermediate change case refused publication but contacted the alternate representation. The fixed filter now prevents that request. Early refresh rejection could precede creation of the output directory, so the negative fixture creates its empty directory before execution. Concurrent observations now share read/write access to the server's append-only test log. The final runs checked the original assertions with the additional rejection and request-count checks.

**Native Windows desktop, UI Automation, visual language layout and manual playback were not executed.** The form-host evidence covers controls and their events. Queue reopen uses new AppServices instances. There was no OS-level desktop process restart or abrupt process cut in these trials. No public-site, authenticated, large-media or full-suite result is claimed.

## Reproduction

Use an empty external evidence root, a new fixture directory and the retained verified tool paths from [3N.1](STAGE-3N1-QUALIFICATION.md). Start the server once in its own PowerShell session with `py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve`. The server writes `origin.txt` when ready. Each test series needs its own fresh `MTD_STAGE3J_EVIDENCE` directory. Run the following in a second shell with matching environment variables. Set `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO` to the verified executables, and `MTD_STAGE3D_OLD` and `MTD_STAGE3D_NEW` to the respective yt-dlp executables.

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
$root = Split-Path -Parent $env:MTD_STAGE3N_SERVER
$env:MTD_STAGE3J_REQUIRE = '1'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
$direct = 'Fixture=Stage3N2Input|Fixture=Stage3N2Analysis|Fixture=Stage3N2Controls|Fixture=Stage3N2Rejection|Fixture=Stage3N2Service'
$prior = 'Fixture=Stage3N1Controls|(Fixture=Stage3N1Service&DisplayName~clip.mp4)|(Fixture=Stage3NVod&DisplayName~aac)'
$focused = 'Fixture=Stage3N2Policy|Fixture=Stage3G|Fixture=Stage3H|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3N1Verification|FullyQualifiedName~FormatSelectionStabilizationTests|FullyQualifiedName~ModernTubeDownloader.Tests.CoreTests|FullyQualifiedName~ExternalMediaPolicyTests|FullyQualifiedName~BatchImportTests.MetadataOnly|FullyQualifiedName~InlineOptionsShareDraftValidateAndPersistWithoutEditingStartedItems'
foreach ($version in '06','12') {
    $env:MTD_STAGE3A_YTDLP = if ($version -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    $env:MTD_STAGE3J_EVIDENCE = Join-Path $root "finalProfiles$version"
    dotnet test $project -c Release --no-build --filter $direct --logger "trx;LogFileName=final$version.trx" --results-directory $root
    $env:MTD_STAGE3J_EVIDENCE = Join-Path $root "prior${version}Profiles"
    dotnet test $project -c Release --no-build --filter $prior --logger "trx;LogFileName=prior$version.trx" --results-directory $root
}
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
$env:MTD_STAGE3J_EVIDENCE = Join-Path $root 'regressionProfiles'
dotnet test $project -c Release --no-build --filter $focused --logger 'trx;LogFileName=regression.trx' --results-directory $root
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
New-Item -ItemType File -Path (Join-Path $env:MTD_STAGE3N_SERVER 'stop')
```

For baseline comparison, the historical test at `e0c9ee4` used only `Fixture=Stage3N2Analysis`. Native JSON was captured with `--ignore-config --no-cache-dir --no-plugin-dirs --no-js-runtimes --no-remote-components -J` on separate request keys for `clip.mp4`, `combined.html` and `aac.m4a`. The empty control used `--load-info-json` with `{"id":"empty","title":"Empty","extractor":"generic","extractor_key":"Generic","webpage_url":"https://example.invalid/empty","formats":[]}` and each explicit no-formats flag.
