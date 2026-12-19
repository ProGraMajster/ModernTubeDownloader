# Windows 3P qualification

## Scope and reproducible inputs

Windows x64, .NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Evidence root for this run was `%TEMP%\MTD-1.5.0-Stage3P-Q1`. Every run used isolated profiles or a fresh synthetic working directory. No public-site, account, installed desktop profile, physical input or native window automation run was performed. The controls ran in ModernFormsTestHost with the production dispatcher, palette and UI components. A test callback selected the save destination.

| Windows executable | SHA-256 | Parser and simulation references |
|---|---|---|
| 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` | [options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L1323-L1328) · [simulation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/YoutubeDL.py#L3371-L3374) |
| 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` | [options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1323-L1328) · [simulation](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L3381-L3384) |

Both binaries reported the versions above. Both captured help files had SHA-256 `22492B07F9A721E09D7A26B2835DC46918DD14ADDECD57F9AD24435EB61EA466`. Help displayed the canonical spelling and `--force-download-archive`. Both retained upstream options.py files had SHA-256 `A50A078D5CE8D59E9814783559A83442DE15D8CC43DFB8DA2CD6648BA1839672`. The parser also accepts `--force-write-download-archive`. All three set the same initially false boolean. The [archive path switches](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L782-L790) resolve in order. The [final decision](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L3151-L3155) requires a positive write indication with no negative indication. [Identity and append](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L3863-L3902) preserve ID case. The [flat path](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L1936-L1949) has its own write decision.

## Direct native matrix

`verifiedOLD/results.json` and `verifiedNEW/results.json` were identical. Each row represents **one fresh process per version**, always simulating. F means the canonical force switch and P means `--download-archive list.txt`. A, B and D use IDs `mtd3o000001`, `mtd3o000002`, `mtd3o000003`. C is unavailable (`mtd3o000004`), E has no formats (`mtd3o000005`). In the file columns A means exactly `youtube mtd3o000001\r\n`, B means `youtube mtd3o000002\r\n` and a means `youtube Mtd3o000001\r\n`. AB and Aa concatenate those bytes in order. A dash means absent. Each line is 21 bytes. Metadata counts are replay lookups for the watch page and player response. No media requests occurred. No traffic left the fixture. The interrupt case made one blocked loopback CONNECT after the deliberately missing watch page.

| Case | Exit | Extractor | Metadata | Media | Before | After | Observation |
|---|---:|---:|---:|---:|---|---|---|
| A, P | 0 | 1 | 2 | 0 | – | – | Simulation alone suppresses append |
| A, F | 0 | 1 | 2 | 0 | – | – | No target |
| A, P F | 0 | 1 | 2 | 0 | – | A | Native append |
| A, P `--force-write-download-archive` | 0 | 1 | 2 | 0 | – | A | Same flag |
| A, P `--force-download-archive` | 0 | 1 | 2 | 0 | – | A | Same flag |
| A, P F F | 0 | 1 | 2 | 0 | – | A | One record |
| A, P F `--no-download-archive` | 0 | 1 | 2 | 0 | – | – | Last switch clears target |
| A, `--no-download-archive` P F | 0 | 1 | 2 | 0 | – | A | Last path wins |
| A, P F, existing | 0 | 0 | 0 | 0 | A | A | One archive hit |
| B, P F | 0 | 1 | 2 | 0 | A | AB | Appended B |
| Case variant, P F | 0 | 1 | 2 | 0 | A | Aa | Distinct ID |
| A and B, P F, fresh process | 0 | 0 | 0 | 0 | AB | AB | Two hits |
| C, P F | 1 | 1 | 2 | 0 | – | – | Video unavailable |
| E, P F | 1 | 1 | 2 | 0 | – | – | No formats |
| A, read-only P F | 1 | 1 | 2 | 0 | empty | empty | Write refused after extraction |
| A then C, P F | 1 | 2 | 4 | 0 | – | A | Earlier append survives later failure |
| Flat playlist row A, P F | 0 | 0 | 0 | 0 | – | A | No player analysis required upstream |
| Stop at first metadata request | 1 | 1 | 1 attempted | 0 | – | – | Owned child tree interrupted |

The synthetic flat info file requires its playlist extractor fields and preservation of entries during loading. Early fixture attempts without those fields failed before traversal. An initial directory collision also failed before extraction. The table uses the corrected playlist and a read-only regular file. Native fixture-only flags for loading pages and info JSON are unavailable to production callers.

## Application evidence

| Reviewed version | Shell | Outcomes A/B/A/C | Metadata reads | Media / comments | Selected output |
|---|---|---|---:|---:|---|
| 2026.12.06 | Classic | add, add, duplicate, unavailable | 8 | 0 / 0 | AB |
| 2026.12.06 | Modern Dashboard | add, add, duplicate, unavailable | 8 | 0 / 0 | AB |
| 2026.12.12 | Classic | add, add, duplicate, unavailable | 8 | 0 / 0 | AB |
| 2026.12.12 | Modern Dashboard | add, add, duplicate, unavailable | 8 | 0 / 0 | AB |

Each sequence ran four actual processes with exit codes 0, 0, 0, 1 and private lengths 21, 21, 21, 0. The test-only runner supplies local dumps and a loopback proxy, enables request diagnostics, counts the extra trace lines and removes only those diagnostics from the captured projection. The production version lease, arguments, working directory, process owner, private append, verification and file publication execute normally. The controlled title was visible. Excluding A produced B alone. Deselecting both disabled export. Input changes, repeated clicks while running and exports launched no additional probes. The successful cases left no session entries. Queue, History and both tested named stores stayed empty after reopening. A discussion preset existed during Expert runs. The separate archive-hit run explicitly resolved that preset.

All four `Moja lista – zażółć.txt` exports were identical, 42 bytes, UTF-8 without BOM, two CRLF-terminated entries. SHA-256 was `6ded0b8c41da83f168363390614cf983be24c11c041f7145b4598ee76e00bb7c`. Both readers accepted the same bytes. In six fresh native processes per build the controls used the same A, B and D. The with-list cases used byte-identical copies. All twelve exited 0 with zero media requests. The skip signal was `has already been recorded in the archive` including the matching ID.

| ID | Without list, extractor / metadata / hits | With AB, extractor / metadata / hits | File after |
|---|---|---|---|
| A | 1 / 2 / 0 | 0 / 0 / 1 | AB |
| B | 1 / 2 / 0 | 0 / 0 / 1 | AB |
| D | 1 / 2 / 0 | 1 / 2 / 0 | AB |

With an independent MTD profile per build, the existing importer returned 2 added and 0 ignored. Reopening showed two imported rows with no job IDs. The regular playlist preview for B/D/A admitted D only, restored all positions for stop handling and restored all three for a deliberate variant. The 3G ordered two-input tests separately exercised per-input and whole-group barriers after reopen. A queued archive hit with the discussion preset stopped before media or comments. Controlled failure and cancellation at the transfer boundary preserved both imported entries and empty History. A normal queued variant used real local media and one comment operation. After publication the file existed, History and A shared the completed job ID, and B remained imported. Reimport returned 0 added and 2 ignored. A second reopen preserved both origins.

## Safety and evidence limits

- Deterministic injected process responses cover malformed bytes, line count, provider and case mismatch, missing ID, no formats, wrong selection, live and flat responses, truncation, error after write, LF and CRLF, 20 unique records and a rejected 21st. The private file is reserved before launch. The missing-write case is an empty reservation and the held file denies removal or replacement. The reader also requires a successful open.
- Real controls cover source edits, cancellation and a delayed successful response. Real executables blocked on a loopback CONNECT were cancelled or hit the 45-second bound using a deterministic clock at 44 and 45 seconds. The socket closed and private work disappeared. No public-site reliability claim follows from these fixtures.
- A competing destination, concurrent commit, cancellation, same-size modification, replaced stage and second hard link all prevented publication. Untrusted files remained available for assertions. In separate child-process tests the parent stopped the test executable at private preparation and just before publication. These tests use injected process output to isolate filesystem recovery. The remaining files measured 0 bytes for the reserved report and 21 bytes for the flushed stage. Abrupt termination bypassed cleanup. Reopening neither published nor imported nor resumed them. The isolated test owner removed its temporary fixture after verification.
- Earlier replay development exposed a test reader sharing conflict and bounded capture returning one text block. The test reader now shares the reservation and the service parses two logical lines. Four early test sessions retained 23 test-supplied dump files each (26,077 bytes per session) because cleanup only owns the private report. A preliminary direct executor call omitted the admission snapshot and completed a default transfer. Qualification was repeated on fresh profiles through actual queue admission for the hit and verified variant, with explicit snapshot capture for the two injected transfer interruptions. Preliminary attempts are excluded from final counts.

## Runs

| Evidence | Result | Scope |
|---|---:|---|
| baseline.trx at the characterization commit | 8/8 | Legacy token acceptance, blocked Expert/config, ordinary real simulation, import and publication |
| finalBoundary.trx | 41/41 | Current raw policy, ordinary simulation, localization, safety, controls and child cuts |
| final06.trx and final12.trx | 5/5 each | Both shells, real cancellation and deadline, independent import and publication per executable |
| reg1.trx | 273/273 | Expert config/security, 3L, 3M, 3N, Download Archive, 3G, 3H, 3O and QueueMetadata 3F.5 |
| reg2.trx | 29/29 | Native Expert reports and commands, 3E durability, native 3M cache |
| reg3.trx | 8/8 | Native 3N Expert and 3O controls and replay |

The Release build completed with zero warnings and errors. The final feature lanes total 51 passes and the targeted regression lanes total 310 passes with no reported skips. The regression lanes ran during implementation. They were separate from the final feature rerun following the explicit format-probe restriction and selected-ID check. All 81 synthetic 3F.5 marker hashes matched the prior manifest. No large queue benchmark was repeated.

The final build took 23.75 seconds. The boundary and two final version lanes took about 9, 72 and 72 seconds respectively. The three regression lanes reported 47, 125 and 239 seconds. Some ran concurrently. Before the run the checkout summed to 3,447,630,225 bytes including Git. At the post-test check before commits it summed to 3,448,086,892 bytes, including 1,232,018,079 bytes in the application bin and 990,107,239 bytes in the tests bin (previously 1,231,972,499 and 989,986,051). External 3P evidence totaled 7,223,318 bytes. C: free space changed from 613.317 to 610.914 GiB across the session. These are separate observations. The volume change cannot be attributed to this checkout. Pre-existing shared build trees were retained.

## Reproduce

Use the repository checkout, restored .NET 11 dependencies, a fresh external `$root`, and absolute verified paths in `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO`. Keep both retained parser trees available for source comparison. The following PowerShell sequence is a fresh equivalent of the qualification lanes. It runs the consumer and import checks only after the control export is present.

```powershell
$root = Join-Path $env:TEMP ("MTD-3P-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3O_PAGES = "$root/pages"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore

function Invoke-SkipQualification([string]$name, [string]$filter) {
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    dotnet test $project -c Release --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
    if ($LASTEXITCODE) { throw $name }
}
foreach ($v in '06','12') {
    $exe = if ($v -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    $env:MTD_STAGE3A_YTDLP = $exe
    Get-FileHash -LiteralPath $exe
    & $exe --ignore-config --no-plugin-dirs --version
    & $exe --ignore-config --no-plugin-dirs --help > "$root/help$v.txt"
    py -3.10 ./scripts/Qualify-YtDlpSkipList.py $exe "$root/verified$v"
    Invoke-SkipQualification "controls$v" 'Fixture=Stage3PReplay'
    $env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$root/controls${v}Profiles/classic*/Moja*.txt").FullName
    Get-FileHash -LiteralPath $env:MTD_STAGE3P_EXPORT
    py -3.10 ./scripts/Qualify-YtDlpSkipList.py $exe "$root/consumer$v" $env:MTD_STAGE3P_EXPORT
    Invoke-SkipQualification "import$v" 'Fixture=Stage3PImport'
}
```

For the ordinary Expert simulation and the preset regressions, start `py -3.10 ./scripts/Qualify-YtDlpPresets.py "$root/origin" --serve` in a separate terminal with the same root and tool variables. Wait for `origin.txt`. The 3L native lane uses the retained read-only input directory. For the 3M adapter, use the retained 3M loopback fixture script with the new root and the verified tool directory as its two arguments. This run used a copy with the server lifetime shortened to 100 seconds. No machine certificate was installed. Start the server immediately before reg2.

```powershell
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
$env:MTD_STAGE3L_NATIVE = "$env:TEMP/MTD-1.5.0-Stage3L-20261217"
Invoke-SkipQualification 'finalBoundary' 'Fixture=Stage3P'
Invoke-SkipQualification 'reg1' 'Fixture=Stage3EExpert|FullyQualifiedName~ExpertArgumentSecurityTests|Fixture=Stage3L|Fixture=Stage3LNative|Fixture=Stage3LUI|Fixture=Stage3M|Fixture=Stage3MUI|Fixture=Stage3MProcess|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3N1Verification|Fixture=Stage3N2Policy|FullyQualifiedName~DownloadArchiveTests|Fixture=Stage3G|Fixture=Stage3H|Fixture=Stage3O|Fixture=Stage3F5'
$env:MTD_STAGE3D_EXPERT = "$root/print"
$env:MTD_STAGE3M_FIXTURE = "$root/native-app-qualification/ready.json"
# Separate terminal, after setting $root and $tools to the same absolute directories
# py -3.10 "$env:TEMP/MTD-1.5.0-Stage3M-20261217/serve-qualification.py" $root $tools
Invoke-SkipQualification 'reg2' 'Fixture=Stage3MNative|FullyQualifiedName~Stage3DExpert|Fixture=Stage3EDurability'
Invoke-SkipQualification 'reg3' 'Fixture=Stage3OReplay|Fixture=Stage3OControls|Fixture=Stage3NExpert'
New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
```

The pre-change run used the same server and `Fixture=Stage3P|FullyQualifiedName~DownloadArchiveTests` at `187e955`. The final combined lanes used `Fixture=Stage3PReplay|Fixture=Stage3PImport` and actual prior host exports of the same digest. The final consumer check used the Classic .06 export on both builds. The earlier baseline, diagnostic retries, native Python matrix and repeats are separate from the 361 passing test executions.
