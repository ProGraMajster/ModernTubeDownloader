# Windows 3V · Qualification

[User flow and limits](STAGE-3V-REPORT.md) · [Expert architecture](EXPERT-CLI-ARCHITECTURE.md)

Windows x64, SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Entry `b751a82`, characterization `af8388f`, parser and publication `bf3297c`, Windows UI `bb5226f`, test and lab changes `4ad390f`. Version output and SHA-256 were checked on the inputs and identities verified again in the lab.

| Input | SHA-256 |
|---|---|
| yt-dlp 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| yt-dlp 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| Optional supplied Python probe | `5C18A98278477D4104AF38948DCEA09EAFAE71F0B863D5F10B458AEB87526D02` |
| A · 1,089 bytes | `bf960d89849d5e037eb76d54d39d37b613c11f3ecbe8902817c8a973f1093102` |
| B · 743 bytes | `b3cefe9c96734716f7e645b0068da52397349e564a9a2bb4a145340fcb6db2dd` |

## Source and harness controls

* The inspected attachment passed its own synthetic server self-test. It exercised neither the executable nor MTD. It was then copied to the private lab only. The repository has an independent [fixture](../../../scripts/Qualify-ExpertPages.py). Test discovery has no dependency on Downloads.
* Both pinned trees passed the repository source check. The [.06 reader](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/common.py#L1032-L1062) and [.12 reader](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/common.py#L1039-L1069) rejoin the prefix before encoding and writing bytes, then decode text. The file path uses [URL data](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/utils/_utils.py#L5636-L5651). The writer opens in `wb` mode. The [quiet default](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L755-L761) and [screen gate](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L1012-L1021) affect visibility independently of a write.
* The [GenericIE path](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/generic.py#L891-L919) reads a 512-byte prefix. A includes the exact DPG Media Privacy Gate title. The second GET at the identical URL returns shorter UTF-8 HTML with CRLF, non-ASCII text and a video element. A single simulation gets both pages. No historical measurements or public-site transfers enter this comparison.

## Native controls

Each row ran on **both** EXEs through the supplied probe and independently through the repository fixture. All eight outcomes matched on both builds in both harnesses. Each invocation had `--simulate --no-overwrites` and a fresh workspace. All exit codes were 0. No media requests. Output byte counts below are from the supplied probe and matched across EXEs. Query columns denote a synthetic marker. A and B identify exact bytes matching the lengths and digests above.

| Switches | GETs | Base64 records | Save messages | Final files | Query in console / filename | stdout / stderr bytes |
|---|---:|---|---:|---|---|---:|
| Neither | 1 | 0 | 0 | 0 | yes / — | 195 / 65 |
| dump | 1 | 1 B | 0 | 0 | yes / — | 1266 / 65 |
| dump + print id | 1 | 0 | 0 | 0 | no / — | 8 / 65 |
| dump + print id + no-quiet | 1 | 1 B | 0 | 0 | yes / — | 1274 / 65 |
| write + quiet | 1 | 0 | 0 | 1 B | no / yes | 0 / 65 |
| dump + write | 1 | 1 B | 1 | 1 B | yes / yes | 1353 / 65 |
| write, repeat | 2 | 0 | 2 | 1 B | yes / yes | 406 / 65 |
| dump + write, repeat | 2 | 2 A → B | 2 | 1 B | yes / yes | 3008 / 65 |

Here `1 B` denotes one instance of response B (743 bytes). Both print variants printed the ID once. The repeated combined control decoded A as record one and B as record two, and compared the single remaining file with B. No trailing A bytes survived. Screen silence cannot establish that the writer did nothing. Neither `--no-overwrites` nor the count of distinct names protects or counts these responses.

## Application probes

Real controls in ModernFormsNext TestHost opened the palette through Ctrl+K, invoked the Expert form and selected the runtime. Only presentation of modal windows and local destination pickers was supplied by the harness. A test invocation adapter checked the selected EXE and URL and retained the argument vector through the [AppContainer launcher](../../../scripts/WindowsOfflineLab.py). Working directories under the isolated scratch tree are preserved. The Python server rejects other routes, verbs and credential headers. The fixed source command contains `--no-quiet` and `--dump-pages` with no editor print, raw writer, custom proxy, XFF or client argument. The private request has no output callbacks. Data is compared with the generating server's byte files.

| Final case | Page GETs by phase | Separate export results | Subsequent queue |
|---|---|---|---|
| Classic .06 | 1, 1, 2, 1, 1, 1 | B only, A + B, collision + B | 1 transfer and 1 History row |
| Modern .06 | 1, 1, 2, 1, 1, 1 | B only, A + B, collision + B | 1 transfer and 1 History row |
| Classic .12 | 1, 1, 2, 1, 1, 1 | B only, A + B, collision + B | 1 transfer and 1 History row |
| Modern .12 | 1, 1, 2, 1, 1, 1 | B only, A + B, collision + B | 1 transfer and 1 History row |

Order per case was ordinary print, single B, repeat A → B, controlled HTTP 403 (exit 1), cancellation while awaiting a response, ordinary print. Six calls, seven GETs per case. The four repeat simulations made eight page GETs total and zero media requests. Reveal, navigation, resize, selection, folder review and three exports added zero GETs. `page-0002.dump` alone was 743 bytes. Both records together were 1,832 bytes in two files. After review a competing `page-0001.dump` kept its original contents and the UI reported failure for that name and success for `page-0002.dump`. The next ordinary simulation retained its own ID output. A separate local media server and ordinary Windows runner exercised the independent queue after the private dialog. The profile had empty Queue, History and Archive and unchanged settings before that job.

**Privacy.** Each disposed real profile contained eight files including settings, experience, queue, History, LIVE state, tool state, operation lock and events. The ordinary Expert export was checked separately. Names and contents of 36 files across the four final cases passed the scan. Separate query, page, controlled HTTP error and unexpected filename markers were checked as raw UTF-8, UTF-16LE and Base64, including complete A and B encodings. An additional private verification included URL/JSON escaping and aligned Base64 substrings (72 distinct byte patterns). It also checked 32 files from four isolated fault and delay profiles. The deliberately injected foreign file was left intact by MTD, verified then removed by its test owner. Explicit dump exports were checked byte-for-byte outside the profiles. No raw streams were forwarded to normal console export. No clipboard or crash dump collection. This is a profile scan and code-path review, without a claim about OS memory, tools outside MTD or physical clipboard inspection.

**Boundaries.** Tests cover split reads, CRLF, an embedded marker, noncanonical padding, broken or unrelated records, duplicate markers, stderr separation, empty success, failure after valid output, exact count/size limits and the first excess unit. A real Python child wrote unterminated streams at 524,288 characters and one over on each side. Injected deadline checks used the actual lease and a controlled clock at 44 and 45 seconds. Other checks substitute the reviewed directory, remove a pre-existing collision, return a valid result after an edit and invalidate an already revealed version. The real host also switches the selected version between review and start, clears and tries Undo, then reopens empty. The private session never enables raw options in ordinary input.

All 16 language files contain the 16 keys. EN, PL, DE and JA at 100% and 150% in both shells exercised accessible names, nonoverlap and measured label/button fit, focus, Space and Tab, a 3,000-character query segment and two viewport sizes. Resize after reveal was exercised in the real-EXE host flows. **Native interactive Windows desktop, OS file picker, physical UI Automation, real sites, package and stress tests were not executed.**

## Reproduction on a Windows x64 test machine

Start from a restored checkout and use the [3U prerequisites](STAGE-3U-QUALIFICATION.md#reproduction-on-a-windows-x64-test-machine). Set `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO` to verified local paths. Supply `$tree06` and `$tree12` as roots of the two matching source archives. Use a disposable PowerShell session with Python 3.10 x64. No global proxy or trust changes. Use a new directory per run. A local fixture script alone does not isolate a binary.

```powershell
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP ('MTD-3V-' + [guid]::NewGuid().ToString('N'))
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
$runner = (Resolve-Path ./scripts/WindowsOfflineLab.py).Path
$lab = Join-Path $root 'local-lab'
$scratch = Join-Path $lab 'scratch'
./scripts/Prepare-VerificationLab.ps1 -Root $root
foreach ($tree in $tree06,$tree12) {
    py -3.10 -I -B ./scripts/Qualify-ExpertPages.py source $tree
    if ($LASTEXITCODE) { throw 'Source check failed' }
}
foreach ($v in '06','12') {
    py -3.10 -I -B $runner run $root py310/python.exe -I -B Qualify-ExpertPages.py cli "scratch/own$v" "y$v.exe" *> "$root/own$v.log"
    if ($LASTEXITCODE) { throw 'CLI comparison failed' }
}
```

Optional control after inspecting the attachment and setting `$probe` to its path. This ran before the product change. Keep results separate from the independent controls.

```powershell
if ((Get-FileHash -LiteralPath $probe).Hash -ne '5C18A98278477D4104AF38948DCEA09EAFAE71F0B863D5F10B458AEB87526D02') { throw 'Unexpected probe' }
py -3.10 -I -B $probe --self-test > "$root/probe-self.json"
if ($LASTEXITCODE) { throw 'Self-test failed' }
Copy-Item -LiteralPath $probe -Destination "$lab/probe3v.py"
foreach ($v in '06','12') {
    py -3.10 -I -B $runner run $root py310/python.exe -I -B probe3v.py --offline-lab "$lab/y$v.exe" > "$root/probe$v.json"
    if ($LASTEXITCODE) { throw 'Attached control failed' }
}
```

The following sequential version uses a fresh listener per real host scenario. The evidence run used independent concurrent lanes. The ordinary queue uses the same local tools and its own loopback server. Use the filters exactly and check that each TRX contains the expected number of tests.

```powershell
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
if ($LASTEXITCODE) { throw 'Release failed' }
$env:MTD_3U_ROOT = $root
$env:MTD_3U_RUNNER = $runner
$env:MTD_3U_PY = py -3.10 -I -B -c "import sys;print(sys.executable)"
$env:MTD_STAGE3J_REQUIRE = '1'
$env:MTD_STAGE3A_FFMPEG = "$lab/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$lab/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$lab/deno.exe"
function Invoke-PageQualification([string]$name, [string]$filter, [string]$profileBase) {
    $env:MTD_STAGE3J_EVIDENCE = Join-Path $profileBase ($name + 'Profiles')
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
    if ($LASTEXITCODE) { throw "Failed $name" }
}
$env:MTD_STAGE3A_YTDLP = "$lab/y06.exe"
$env:MTD_3U_LANE = 'fa06'
Invoke-PageQualification finalrules 'Fixture=Stage3V|Fixture=Stage3VIntegrity' $scratch
foreach ($lane in 'fa06','fb06','fa12','fb12') {
    $v = $lane.Substring(2)
    $modern = $lane.StartsWith('fb')
    $env:MTD_3U_LANE = $lane
    $env:MTD_STAGE3A_YTDLP = "$lab/y$v.exe"
    $server = Start-Job -ArgumentList $runner,$root,$lane -ScriptBlock {
        param($scriptPath,$testRoot,$name)
        py -3.10 -I -B $scriptPath run $testRoot py310/python.exe -I -B Qualify-ExpertPages.py serve "scratch/$name" *> "$testRoot/server-$name.log"
        if ($LASTEXITCODE) { throw 'Server failed' }
    }
    try {
        $deadline = (Get-Date).AddSeconds(30)
        while (!(Test-Path "$scratch/$lane/ready")) {
            if ((Get-Date) -gt $deadline -or $server.State -eq 'Failed') { throw 'No listener' }
            Start-Sleep -Milliseconds 100
        }
        Invoke-PageQualification ($lane + 'final') "Fixture=Stage3VReal&DisplayName~modern%3A $modern" $scratch
    } finally {
        if (Test-Path "$scratch/$lane") { $null = New-Item -ItemType File -Path "$scratch/$lane/stop" }
        $null = Wait-Job $server -Timeout 30
        if ($server.State -ne 'Completed') { throw 'Check listener state before disposal' }
        Receive-Job $server
    }
}
py -3.10 -I -B $runner dispose $root
if ($LASTEXITCODE) { throw 'Check lab ownership' }
```

For the targeted regressions restore the original FFmpeg, FFprobe and Deno environment variables. Start `py -3.10 ./scripts/Qualify-YtDlpPresets.py "$root/origin" --serve` in a separate terminal with the same root and tool variables. Wait for `origin.txt`. These tests use their own local fixtures. The common process runner did not change. The 3U.1 network and 3R.1/2 results are separate.

```powershell
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
if ($LASTEXITCODE) { throw 'Fixture failure' }
$env:MTD_STAGE3O_PAGES = "$root/pages"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_STAGE3D_EXPERT = "$root/print"
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
Invoke-PageQualification regsimple 'Fixture=Stage3EExpert|FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~WebRemoteIntegrationTests.RemotePresetsAndPriority|Fixture=Stage3L|Fixture=Stage3LUI|Fixture=Stage3M|Fixture=Stage3SPolicy|Fixture=Stage3TPolicy|Fixture=Stage3P' $root
Invoke-PageQualification regutils 'FullyQualifiedName~Stage3DExpert' $root
foreach ($v in '06','12') {
    $env:MTD_STAGE3A_YTDLP = if ($v -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    Invoke-PageQualification "regexpert$v" 'Fixture=Stage3SReplay|Fixture=Stage3TReplay' $root
    Invoke-PageQualification "regst$v" 'Fixture=Stage3SStop|Fixture=Stage3TGuards' $root
    Invoke-PageQualification "regp$v" 'Fixture=Stage3PReplay' $root
    $env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$root/regp${v}Profiles/classic*/Moja*.txt").FullName
    if (!$env:MTD_STAGE3P_EXPORT) { throw 'Missing Classic export' }
    Invoke-PageQualification "regimported$v" 'Fixture=Stage3PImport' $root
}
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
Invoke-PageQualification reglast 'FullyQualifiedName~WebRemoteIntegrationTests.RemotePresetsAndPriority|FullyQualifiedName~ExpertArgumentSecurityTests|Fixture=Stage3EExpert|Fixture=Stage3TPolicy|Fixture=Stage3P|FullyQualifiedName~Stage3DExpertRejects|FullyQualifiedName~Stage3DExpertResolves' $root
$null = New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check b751a82 HEAD
```

## Build and TRX reconciliation

Only fresh Stage 3V TRX files count. The first entry build had two test namespace errors, corrected before characterization. No TRX resulted from that compile failure. The first full matrix build (16.41 s) and final Release build (20.50 s) had zero errors and warnings. The last UI changes tied selection to the live capture, refreshed destination review and kept per-file status during export cancellation. All four application cases, the expanded private tests and a focused regression subset ran on that final build. The wider regressions used the preceding build with identical process, file, editor and queue code.

| Accepted selection | TRX | Passed |
|---|---:|---:|
| Final private policy, host layout and integrity | 1 | 39 |
| Final Classic and Modern, two EXEs | 4 | 4 |
| File operations, configuration, aliases, redaction, 3P/S/T policy and Remote | 1 | 247 |
| Ordinary Expert utilities, real reports and cancellation | 1 | 14 |
| 3S/T real workflow, stop and late-result guards | 4 | 16 |
| 3P real controls and import of their Classic exports | 4 | 10 |
| Focused policy, Remote and 3P repeat on final build | 1 | 175 |
| Total | 16 | 505 |

The accepted set has **315 unique test IDs**, 310 distinct rendered names, zero failures and zero skips. Six malformed-input rows share one shortened xUnit display name. The 175 checks are repeated executions. The final build accounts for 218 executions. All 27 new TRX files together contain 596 executions, 592 passed, four earlier failures and zero skips with the same 315 unique IDs. Earlier and superseded runs account for 91 executions. No CLI experiments, loops within a test or historical stage totals are added.

1. The ordinary control already emitted a GenericIE warning. The original empty-stderr assumption failed. The test now compares the entire prior stderr and also checks the actual exported file.
2. Assigning an invalid index did not switch versions in the selector. The new control selects the other approved item and checks both its index and revoked approval.
3. An adjacent second marker was classified as incomplete by the length check. The parser now identifies it as ambiguous first. Both versions rejected the batch.
4. The first profile scan reached a logger that was still open after shutdown. The scan now runs after application disposal. All files were checked.

The final profile and listeners were closed. The lab occupied 458,190,879 logical bytes before removal of 23 staged binaries matched by SHA-256 against their sources. The remaining evidence occupied 10,130,909 bytes. Checkout file totals went from 3,447,878,089 to 3,449,363,836 bytes at cleanup. Shared application and test bin directories changed from 1,232,654,587 and 991,262,395 bytes to 1,232,708,955 and 991,367,723. Free space sampled at entry, before removal and after removal was 599.305, 533.484 and 533.780 GiB. Logical file sizes do not measure free-space recovery on a shared volume. Earlier evidence and untracked files were preserved.
