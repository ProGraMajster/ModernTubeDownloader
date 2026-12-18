# Windows 3O qualification — 2026-12-18

## Environment and baseline

The existing Windows checkout started at `4ff7aba016acb2875ffb403b09db9cc7806e6dec`. SDK 11.0.101, C# 15, net11.0-windows10.0.26100.0, ModernFormsNext 1.12.1. Release build of the test project and its project references completed in 29.15 s with zero warnings and errors.

Before changing production code, `dc778c4` pinned the exact 3I argv and old JSON and preset choices. The first characterization attempted a positive comment choice with working audio. The existing policy rejects that combination. The corrected test asserts rejection and checks successful schema 11 reads for absent and disabled comments. Baseline 13/13, including the 3I controls. Schema 10 and ordinary schema 4 still round-trip. New overrides require schema 12, an admitted ID and the original source identity.

## Executables and source

| Windows x64 | SHA-256 | Comment code |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [8e2116f, lines 2491–2724](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/youtube/_video.py#L2491-L2724) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [86991df, lines 2543–2776](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/youtube/_video.py#L2543-L2776) |

Checked both versions and digests. Both captured help files have SHA-256 `22492b07f9a721e09d7a26b2835dc46918dd14addecd57f9ad24435eb61ea466`. Help describes one string and repetition for different extractors. Both retained upstream `options.py` files have SHA-256 `a50a078d5ce8d59e9814783559a83442de15d8cc43dfb8da2cd6648ba1839672`. The two cited comment spans compare equal. The [parser registration](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1927-L1939) builds a dictionary from semicolon-separated keys, with comma-separated values. The last duplicate key wins. The [callback](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L268-L297) replaces the entire previous value for the same extractor.

## Native extractor replay

[Qualify-YtDlpComments.py](../../../scripts/Qualify-YtDlpComments.py) writes synthetic page dumps into a fresh external directory. The reviewed executables use their real YouTube extractor with test-only `--load-pages` and a loopback proxy. An unresolved page fails the check. No plug-in, certificate change, account or public discussion is required. The source includes a pinned root repeated as an ordinary row, inline children, another thread with a continuation and a tail page. The two sort menu endpoints lead to distinct hashed requests and distinct leading rows. Each check requires both the extractor sorting message and the matching request, with no request for the opposite order.

Each row below passed on **both** builds. Counts describe extractor output ahead of MTD filtering. Reply pages count additional reply continuations only. Header, selected order and root pagination are separate. The tail page was read except in the single-entry and one-parent cases.

| Probe | Selected | Roots | Replies | Reply pages |
|---|---|---:|---:|---:|
| No mapping, finite fixture | New | 112 | 8 | 1 |
| 3I default, 100,100,100,5,2 | New | 93 | 7 | 1 |
| Top with 25,25,25,2,2 | Top | 21 | 4 | 1 |
| New with 25,25,0,0,1 | New | 25 | 0 | 0 |
| 1,1,1,2,2 | New | 1 | 0 | 0 |
| 25,1,25,2,2 | New | 1 | 2 | 0 |
| 25,25,3,5,2 | New | 22 | 3 | 1 |
| Same mapping, Top then New plus limit | New | 21 | 4 | 1 |
| Same mapping, New then Top plus limit | Top | 21 | 4 | 1 |
| Separate mappings, Top then limit | New | 21 | 4 | 1 |
| Separate mappings, limit then Top | Top | 112 | 8 | 1 |
| Overflow fixture, Top with 25,25,25,2,2 | Top | 17 | 8 | 2 |
| Overflow, 25,25,0,0,2 | New | 21 | 4 | 0 |
| Overflow, 25,25,25,2,1 | New | 25 | 0 | 0 |

The five positions are the overall slice, parent limit, aggregate reply allowance, per-thread continuation allowance and depth. Root depth is one. Inline replies are traversed before the continuation slice. The overflow fixture returns four inline children plus two more for the first root and two for the second. With zero reply allowances but depth two, all four inline children still appear. MTD emits depth one when replies are disabled. The result filter enforces both caps, even on an oversized response. It never silently lifts the total to obtain more roots.

## Application and publication evidence

- The normal combined mapping was `youtube:comment_sort=top;max_comments=25,25,25,2,2`. Expected and observed on each executable were 21 roots, two embedded replies and two from one additional reply page. All 25 entries were published. The complete one-based child → root mapping was **2 → 1, 3 → 1, 5 → 4, 6 → 4**. All other links were absent. Newest used `youtube:comment_sort=new;max_comments=25,25,0,0,1` and published 25 roots with zero links. The original default has no explicit order. The service can change its order in production.
- In a separate synthetic parser case the duplicate pin, excess and repeated replies, grandchild and missing parent yielded 20 identified roots, four linked replies and one unlinked orphan at total 25. All timestamps were absent. Two seven-reply threads yielded 2, 6 and 12 exported rows at reply limits 0, 2 and 5. Tests cover totals 1, 25 and 100, bounds, disabled and unknown states, confirmed empty results, oversized Unicode, byte and capture caps, cancellation while waiting or active, timeout, malformed presets, edited snapshots, wrong IDs, nonpublic and live sources, Expert configuration and raw arguments.
- The test assembly implements the internal process transport. It adds replay pages and loopback routing after normal runtime acquisition. The real binaries analyze YouTube fixture videos, download generated local MP4 bytes and read the controlled discussion. MTD verifies and publishes the files. Search and playlist discovery use synthetic flat responses. No public-site run or sign-in was performed. No public comment text was collected.
- Both shells use real control events in ModernFormsTestHost. The tests open Downloads, analyze each source, search Advanced for the extractor option, enable JSON, reject 101, edit order and limits, approve and queue. Named preset edits use the preset library. Fresh AppServices instances read the earlier Top and later New choices and a third plain JSON job. Preview, editing, search, playlist analysis, disabled comments, duplicate admission, archive hit and 3L inspection trigger zero comment reads. The separate 3L process observation counted three processes before and after and zero source or application HTTP requests during the flow.
- Two Batch selections per executable approved rows 1–2 and 2–3 of three through a named preset. Automatic handoff and a missing selection were rejected. Only the two approved jobs reached media and comments. A later preset edit left both jobs on Top. Each final binary run produced eight Top files, two New files and two ordinary JSON files across the six scenarios. Top JSON sizes were 1,466 or 1,495 bytes, New 1,405 bytes. Three synthetic comment markers were absent from the 93 private profile files checked per executable.
- The child test uses the 3F process host and a pipe acknowledgment at `MetadataSidecarRenamed`, before journal confirmation. The parent terminates only that child. Explicit recovery and a second independent process reopen retain identical JSON bytes, the same primary, two final files, one History row and one verified archive receipt. Per run there was one media invocation and one comment invocation across the cut and both opens. No extra media request occurred.
- A separate scenario obstructs the private JSON write after the transfer. The verified video completes with a missing optional companion. After removing the temporary obstruction and reopening, a foreign final JSON blocks retry and remains byte-for-byte unchanged. Moving the fixture-owned foreign file aside permits export. The first successful retry uses the frozen Top choice. The next retry reuses it. Total calls were one media transfer and two comment probes including the original attempt, with a single History row and archive receipt.
- Early development runs exposed missing TV-client replay pages with Deno enabled, a test obstruction left in place during retry, and a flat source-preview request incorrectly classified as a playlist by the test adapter. The fixture now supplies the required request bodies, releases its own obstruction and distinguishes known video URLs. Final tests retained the runtime and publication checks.

## Test record

| TRX | Passed | Elapsed including host |
|---|---:|---:|
| baseline, before product changes | 13 | 7.5 s |
| regression, selected 3O, 3I including MKV, 3L including native JSON and UI, 3F.5 QueueMetadata, 3N, 3N.1, 3N.2, named preset, Remote and argument guards | 215 | 45.4 s |
| offline, isolated 3L process observation | 1 | 5.6 s |
| final06, 3O controls and recovery | 6 | 170.8 s |
| final12, 3O controls and recovery | 6 | 170.8 s |
| shellRegression12, two 3N MKV, two 3N.1 combined and six 3N.2 direct control jobs | 10 | 128.7 s |

**238 final test executions passed, zero failed, zero skipped.** Baseline and 28 standalone extractor probes are separate. Native desktop UI Automation, manual visual and layout checks, a live YouTube request, the full suite and load benchmarks were not executed. No raw tools, page dumps, TRX files, logs or media are committed. The external evidence folder is `%TEMP%\MTD-1.5.0-Stage3O-Q1`. All 81 synthetic queue marker hashes matched the retained 3F.5 manifest. No large profiles were created or modified.

The generated ledger check exited 0. Comparing all 250 entries against the starting commit showed a single changed entry, `--extractor-args`. The catalog still has 317 spellings.

Logical checkout bytes including Git went from 3,446,151,491 to 3,447,532,560 at the post-test measurement. Application bin went from 1,231,949,119 to 1,231,972,499 bytes and test bin from 989,891,515 to 989,986,051 bytes. The external qualification folder measured 6,135,806 bytes. Free space on the shared volume was 620.708 GiB before and 613.474 GiB afterward. These volume readings include unrelated activity. No shared output tree was removed.

## Reproduction

Use a fresh external directory for `$root`, existing verified paths for `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO`. The runner requires the reviewed Windows digests above. Run the following in PowerShell from the checkout after restore.

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
$env:MTD_STAGE3J_REQUIRE = '1'
foreach ($v in '06','12') {
    $env:MTD_STAGE3A_YTDLP = if ($v -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    py -3.10 ./scripts/Qualify-YtDlpComments.py $env:MTD_STAGE3A_YTDLP "$root/replay$v"
    if ($LASTEXITCODE) { throw 'Replay qualification failed' }
    $env:MTD_STAGE3O_PAGES = "$root/replay$v/normal"
    $env:MTD_STAGE3J_EVIDENCE = "$root/final${v}Profiles"
    dotnet test $project -c Release --no-build --filter 'Fixture=Stage3OControls|Fixture=Stage3OReplay' --logger "trx;LogFileName=final$v.trx" --results-directory $root
    if ($LASTEXITCODE) { throw 'Application qualification failed' }
}
```

For the regression lanes, start `py -3.10 scripts/Qualify-YtDlpPresets.py "$root/origin" --serve` in a separate terminal with the tools above. Set `MTD_STAGE3L_NATIVE` to the retained read-only 3L native input root with one subfolder per executable. Use the same test project and a fresh evidence path per lane.

```powershell
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_STAGE3J_EVIDENCE = "$root/priorProfiles"
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
$env:MTD_STAGE3I_FFMPEG = $env:MTD_STAGE3A_FFMPEG
$env:MTD_STAGE3I_FFPROBE = $env:MTD_STAGE3A_FFPROBE
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3I|Fixture=Stage3IMkv|Fixture=Stage3L|Fixture=Stage3LNative|Fixture=Stage3LUI|Fixture=Stage3F5|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3N1Verification|Fixture=Stage3N2Policy|FullyQualifiedName~RemotePresetsAndPriorityUseGuardedCanonicalStateAndLivePaging|FullyQualifiedName~NamedDownloadPresetTests|FullyQualifiedName~ExpertArgumentSecurityTests|Fixture=Stage3O' --logger 'trx;LogFileName=regression.trx' --results-directory $root
$env:MTD_STAGE3L_OFFLINE = '1'
$env:MTD_STAGE3L_OFFLINE_EVIDENCE = "$root/offline-counts.json"
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3LOffline' --logger 'trx;LogFileName=offline.trx' --results-directory $root
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_NEW
$env:MTD_STAGE3J_EVIDENCE = "$root/shellProfiles12"
dotnet test $project -c Release --no-build --filter '(Fixture=Stage3N1Controls&DisplayName~combined)|(Fixture=Stage3NVod&DisplayName~mkv&DisplayName~clip.mp4)|(Fixture=Stage3N2Controls&DisplayName~original)' --logger 'trx;LogFileName=shellRegression12.trx' --results-directory $root
New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```
