# Windows 3U · Release qualification

## Provenance and isolation

[Scope and interpretation](STAGE-3U-REPORT.md). Windows x64, .NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Entry `5ca12ba`, characterization `7830d7e`, product `ebe8e51`, lab `9cb7307`, corrected observation boundary `d177b8a`. All execution evidence below was gathered for this stage. No earlier pass was counted.

| Windows x64 executable | SHA-256 verified against [3T](STAGE-3T-QUALIFICATION.md) | Source |
|---|---|---|
| yt-dlp 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` | [8e2116f](https://github.com/yt-dlp/yt-dlp/tree/8e2116f51251506f0f041f089695a375b528ed4b) |
| yt-dlp 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` | [86991df](https://github.com/yt-dlp/yt-dlp/tree/86991dfea6bcfd83eb25c29579026f60460aed13) |

The two executable version strings and staged file hashes were checked. FFmpeg and ffprobe were from N-126435-gf93cd72dde-20260906, Deno was 2.9.8. The disposable lab used CPython 3.10.5 x64. The host remained online. New Windows AppContainer profiles isolated yt-dlp and the two non-forwarding fixture endpoints without network capabilities, firewall changes, public DNS requests or loopback exemptions. The fixture verifies TokenIsAppContainer = 1 and TokenCapabilities.GroupCount = 0. A separate outside listener did not receive a connection. Within the same container both loopback servers worked. See [Windows networking isolation](https://learn.microsoft.com/en-us/windows/uwp/networking/networking-basics).

Logical HTTP URLs select the real built-in LeIE. Servers bind ephemeral 127.0.0.1 ports, validate the absolute request and Host, return generated bodies and never forward. No public media, real cookie store, browser, customer profile or private certificate was used. TLS validation remained enabled. The .NET UI, queue, tool validation and local decoding ran on the host. The test process adapter passed the unchanged effective executable argument list through the container launcher, substituted the child environment and working directory, and recorded calls in memory. Initial analysis used M via the process environment. Worker environment proxies pointed to a dead loopback port with `NO_PROXY=*`. The actual typed arguments selected M and optionally G. Neither tested option was injected by the adapter. The local thumbnail URL pointed at an unused loopback port. The other regression fixtures use their own loopback or replay transports.

## Independent observations

The supplied `MTD-3U-Probe.py` was inspected and hashed (`50AEF7018F6ACD5CD6AC6366B2CFE078C6856CFDCBE370412CAE742E11FAB99D`). Its six-case self-test passed without yt-dlp. The first sandbox run on embedded Python 3.12 encountered a private temporary directory access error. The same issue reproduced on the second build. With Python 3.10 the unmodified probe passed all six cases on each EXE. The isolated wrapper set a writable temporary directory and collected stdout. These simulations established source identity `99003175` and format `hls-720p` where successful.

| Simulation per executable | Page | playJson | Node | Manifest | XFF counts in order |
|---|---|---|---|---|---|
| Explicit M, omitted XFF | M | M | M | M | 1 1 1 1 |
| M and never | M | M | M | M | 0 0 0 0 |
| M and G | M | G | M | M | 1 1 1 1 |
| M, G and never | M | G | M | M | 0 0 0 0 |
| Required G returns 403, never | M | G | — | — | 0 0, exit 1 |
| New process, cleared | M | M | M | M | 1 1 1 1 |

The repository CLI fixture ran eleven cases on each EXE. It reproduced the above six and measured five further cases. Explicit `--xff default` matched omission. The neutral direct MP4 made one M request with a 39,754-byte response and zero G requests. A synthetic Set-Cookie on the page reached G on the matching API even with both imported cookie sources disabled. A 302 from G to a different logical host generated one extra G request, then the node and manifest went through M. The real media case added two M segment requests. The internal marker and authorization headers were absent at both servers. CLI and source controls are separate from the application results.

### Source checks

Both pinned source trees passed `Qualify-VerificationSource.py` with connection, resolution and subprocess audit guards. The first harness draft omitted the required exception message. After supplying it the complete controls ran on both trees.

* [Options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L654-L681) share the `geo_bypass` destination. Last occurrence wins across `--xff`, `--geo-bypass`, `--no-geo-bypass`, `--geo-bypass-country` and `--geo-bypass-ip-block`. [Normalization](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L457-L467) separates the Boolean from country and block values. The last `--geo-verification-proxy` wins upstream.
* [Extractor initialization and retry](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/common.py#L656-L806) produced two attempts after a synthetic geographical restriction with defaults and one failed attempt with never. [Request construction](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/common.py#L885-L892) can add XFF. [Format calculation](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L2723-L2728) retained an explicit header ahead of `__x_forwarded_for_ip`, and otherwise reused that field even with never. This motivated fresh job resolution and metadata filtering.
* [LeIE](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/leeco.py#L113-L191) provided a positive XFF control. The extractor sets a [per-request marker](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/common.py#L3969-L3974). [Proxy cleanup](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/utils/networking.py#L169-L176) removed it and replaced the proxy map even with the bypass list set.

## Application measurements

Each cell gives request count / response body bytes, excluding HTTP framing. Shared result for Classic and Modern Dashboard on both EXEs, **per job**. Discovery precedes each row and is counted separately. Unlisted route and step combinations were zero. There was no separate full-file GET during HLS, and subtitles are excluded by policy.

| Phase or worker choice | M page | M API | G API | M node | M manifest | M segments | XFF present / requests |
|---|---|---|---|---|---|---|---|
| Discovery alone | 1 / 46 | 1 / 200 | 0 | 1 / 60 | 1 / 158 | 0 | 4 / 4 |
| Baseline | 1 / 46 | 1 / 200 | 0 | 1 / 60 | 1 / 158 | 2 / 52452 | 6 / 6 |
| Never | 2 / 92 | 2 / 400 | 0 | 2 / 120 | 2 / 316 | 2 / 52452 | 0 / 10 |
| G only | 2 / 92 | 0 | 2 / 400 | 2 / 120 | 2 / 316 | 2 / 52452 | 10 / 10 |
| G and never | 2 / 92 | 0 | 2 / 400 | 2 / 120 | 2 / 316 | 2 / 52452 | 0 / 10 |
| Clear both, retain M | 1 / 46 | 1 / 200 | 0 | 1 / 60 | 1 / 158 | 2 / 52452 | 6 / 6 |

The extra four requests are the deliberate fresh metadata cycle before the separate native transfer. A positive row had exactly one XFF on each indicated request. Across the 20 worker jobs the totals were 152 M requests (1,060,688 bytes) and 16 G requests (3,200 bytes). Discovery added 80 M requests (9,280 bytes). The G-and-never case used a scheduled job and changed the default quality after admission. The cleared case set both fields and then cleared each individually. Every trial used new profile data. Each worker ran after saving and reopening the queue.

The generated two-second H.264/AAC clip used 24,252 and 28,200 byte TS segments. FFmpeg decoded both tracks independently with `-xerror` and hashed each stream against the remuxed reference. All 20 matched. Video SHA-256 was `0a287e050318581ba80515f345f37a01c34d4d4709c3faff73d980634060567f` and audio SHA-256 was `31fbd8518486ff5914c30adbfe8106e4ee2db4c419354e60c9922e68ae9da3d5`. Two further opens retained Completed, the file, one matching History row and one archive entry in each case.

### Failure matrix

Both releases ran the following additional Classic paths with G and never, then checked two further opens. Zero media, publication, History success and archive confirmation before explicit retry. The optional-check behavior of arbitrary extractors remains unqualified.

| Worker fault | Observed requests and response payloads | Terminal result |
|---|---|---|
| Required G rejected | M page 46, G API 403 with 17 bytes | Failed. No API on M or subsequent node. |
| Unavailable G | M page 46, closed loopback destination | Failed |
| Socket timeout | M page 46, G API received with no response | Failed |
| User cancellation | M page 46, G API received with no response | Cancelled |
| Main route rejected | M page 403 with 17 bytes | Failed before G |
| Conflicting legacy setting after approval | Zero worker calls | Failed |
| Configured executable unavailable, no compatible retained tool | Zero worker calls | Failed |

Manual retry of the refused job after restoring G kept the same job ID, used `MGMM MGMM MM` without XFF and matched the reference hashes, History and archive on both releases. A separate persistence test changed the approved G literal and downgraded the schema. Both changes were refused. There is no automatic Direct fallback in MTD. Blank or missing G is never inferred on error.

ModernFormsTestHost exercised EN, PL, DE and JA at 100% and 150% in both shells, including CLI search, Tab, keyboard changes and approval, label bindings, long notice geometry, input width, individual resets, invalid acceptance and cancellation. Formatting and placeholder tests covered all 16 language files. Physical desktop, native UIA, public providers, TLS transport behavior and large or long-running transfers were not executed.

## Release and TRX accounting

Final Release build of the test project and dependencies at `83752b7a213bc57318c761c51fa5033fc0b41c5c` completed in 13.00 s with zero warnings and zero errors. The last two code commits after the lab addition concerned only test observation and additional boundary coverage. Product sources remained at `ebe8e51`. The 21 accepted TRX files contain 106 passes, 89 unique test IDs and names, zero failures and zero skips. They cover the unchanged product through the focused passes below. No previous-stage result was imported.

| Selection | Executions | Unique | Evidence |
|---|---:|---:|---|
| 3U policy and boundary | 18 | 18 | Header injection and alias order, strict endpoints, schema and proof, source reuse, redaction, 16 catalogs, preset boundaries |
| 3U ModernFormsTestHost geometry and input | 16 | 16 | Four languages, two scales and both shells |
| 3U actual queue through both test-host shells | 6 | 3 | Four successful sequences plus two Classic fault sequences on two builds |
| Remaining checks | 35 | 35 | Remote, Batch, auth, presets, migration, schedule, SponsorBlock and resolution guards |
| 3C/3D | 5 | 4 | Runtime failover, real 3C proxy and Direct with cancellation, IPv6 and both SOCKS addressing modes |
| 3S/3T | 8 | 4 | Local Expert analysis followed by an independent queue job in each shell |
| 3Q | 4 | 2 | Native Mark and isolated built-in MarkA with the existing header and SponsorApi separation checks |
| 3R | 4 | 2 | Published JSON refresh, both shells |
| 3R.1 | 4 | 2 | Interrupted HTTP, reopen, retry and cancellation |
| 3R.2 | 6 | 3 | HLS range switch in both views and DASH duplicate handling |

All 35 TRX files including characterization, exploratory runs and superseded attempts contain 204 executions, 95 unique cases, 197 passes, 7 failed executions and no skips. Entry alone passed 14/14 with the old reader rejecting a synthetic future schema 15. One of 21 early checks failed when a text substitution failed to change indented JSON. Mutating the JSON node fixed the harness. All 37 checks in the combined policy/UI rerun passed. Six initial full sequences failed a new discovery assertion because the observer included the preceding worker's arguments. The independent listeners still recorded four discovery requests. Resetting the invocation log per trial and requiring exactly one discovery invocation fixed the observation. All six sequences ran again on fresh profiles. A test-only rebuild retried a locked DLL seven times while a focused regression was finishing. The final build ran separately. No retries, thresholds or skips were relaxed.

The reviewed executable copies remained outside Git. Disposable container profiles and listeners were closed. The local evidence root retains TRX, summaries, generated clips, source controls and hash manifests. Only 79 verified staging copies matching retained originals by SHA-256 were removed (918,595,689 summed bytes). The evidence directory went from 971,409,540 bytes to approximately 54 MB during cleanup. These file sums do not measure free space recovered. The checkout already contained shared build trees. No broad build cleanup, unrelated worktree or prior qualification data was involved.

## Reproduction on a Windows x64 test machine

Use a fresh private root outside the checkout. Supply absolute local tool paths in `MTD_STAGE3D_OLD` (.06), `MTD_STAGE3D_NEW` (.12), `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO`. Use PowerShell, Python.org x64 CPython 3.10, the .NET 11 SDK and a restored test project. The scripts do not install tools. Do not run logical extractor URLs in an unrestricted process. If AppContainer is unavailable or has network exemptions, stop before the EXE tests. Run each preparation once.

```powershell
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
if ($LASTEXITCODE) { throw "Release build failed" }
$root = Join-Path $env:TEMP ("MTD-3U-" + [guid]::NewGuid().ToString("N"))
./scripts/Prepare-VerificationLab.ps1 -Root $root
$runner = (Resolve-Path ./scripts/WindowsOfflineLab.py).Path
$lab = Join-Path $root "local-lab"
$scratch = Join-Path $lab "scratch"
$env:MTD_3U_ROOT = $root
$env:MTD_3U_RUNNER = $runner
$env:MTD_3U_PY = py -3.10 -I -B -c "import sys;print(sys.executable)"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3A_FFMPEG = "$lab/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$lab/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$lab/deno.exe"
```

Run the following block for `06` and `12`, once per lane `classic`, `modern`, `faults` and `cli`. Each server and its clients must use the same lab. Make a separate directory for each run. The example groups the server and client in a PowerShell function. The measured runs used separate redirected processes, with the same commands and a marker to stop each server. Each test opens its own temporary MTD profile. Capture TRX outside the checkout.

```powershell
function Invoke-VerificationTrial([string]$v, [string]$kind) {
    $lane = "$kind$v"
    $dir = New-Item -ItemType Directory -Path "$scratch/$lane"
    Copy-Item "$scratch/media/*" -Destination $dir.FullName
    $server = Start-Job -ArgumentList $runner,$root,$lane -ScriptBlock {
        param($scriptPath,$testRoot,$name)
        py -3.10 -I -B $scriptPath run $testRoot py310/python.exe -I -B Qualify-VerificationRoutes.py serve "scratch/$name" *> "$testRoot/server-$name.log"
        if ($LASTEXITCODE) { throw "Fixture stopped abnormally" }
    }
    try {
        $deadline = (Get-Date).AddSeconds(30)
        while (!(Test-Path "$dir/ready.json")) {
            if ((Get-Date) -gt $deadline -or $server.State -eq "Failed") { throw "No listener" }
            Start-Sleep -Milliseconds 100
        }
        if ($kind -eq "cli") {
            py -3.10 -I -B $runner run $root py310/python.exe -I -B Qualify-VerificationRoutes.py cli "scratch/$lane" "y$v.exe" *> "$root/$lane.log"
        } else {
            $env:MTD_3U_LANE = $lane
            $env:MTD_STAGE3A_YTDLP = "$lab/y$v.exe"
            $env:MTD_STAGE3J_EVIDENCE = "$scratch/${lane}Profiles"
            $modern = $kind -eq "modern"
            $errors = $kind -eq "faults"
            $filter = "Fixture=Stage3UReal&DisplayName~modern%3A $modern&DisplayName~errors%3A $errors"
            dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --no-build --filter $filter --logger "trx;LogFileName=$lane.trx" --results-directory $root
        }
        if ($LASTEXITCODE) { throw "Failed $lane" }
    } finally {
        New-Item -ItemType File -Path "$dir/stop" | Out-Null
        Receive-Job -Job $server -Wait -AutoRemoveJob
    }
}
foreach ($v in "06","12") {
    foreach ($kind in "cli","classic","modern","faults") { Invoke-VerificationTrial $v $kind }
}
```

For the optional user control first inspect the file and verify its SHA-256. Run `py -3.10 -I -B $probe --self-test`. Copy the verified file into the lab as `probe.py`. From the host use `py -3.10 -I -B $runner run $root py310/python.exe -I -B probe.py --offline-lab "$lab/y06.exe"` with redirected output and repeat for .12. The script alone provides no network isolation. Run `py -3.10 -I -B $runner dispose $root` only after every child has exited. This removes the transient profile and leaves the evidence directory. Keep route traces private. For the source controls run `& $python -I -B ./scripts/Qualify-VerificationSource.py $tree` per pinned unpacked source tree with a separate Python 3.12 interpreter.

### Focused regressions

Use a fresh PowerShell session with the original five absolute tool paths, a new evidence directory `$e` and the same project path. Supply `MTD_STAGE3J_REQUIRE=1`. For each run set `MTD_STAGE3A_YTDLP` to the corresponding approved executable and `MTD_STAGE3J_EVIDENCE` to a different fresh profile directory below `$e`. Use `dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $e`.

* Set `MTD_STAGE3C_OLD` and `MTD_STAGE3C_NEW` to the same paths as their 3D counterparts, and `MTD_STAGE3D_TRANSPORT` and `MTD_STAGE3C_NETWORK_EVIDENCE` to fresh evidence directories. Check both transport files and the network receipt because the legacy tests gate on these variables.
* Generate `py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$e/pages"` for Expert and point `MTD_STAGE3O_PAGES` there. For SponsorBlock and JSON refresh use `py -3.10 ./scripts/Qualify-SponsorBlock.py create "$e/source"` and set `MTD_STAGE3Q_SOURCE` to that directory and `MTD_STAGE3O_PAGES` to its `pages` child. This run reused only read-only synthetic input files from the earlier 3R source directory.
* Generate `py -3.10 ./scripts/Qualify-HttpContinuity.py create "$e/http"` and `py -3.10 ./scripts/Qualify-SegmentContinuity.py create "$e/matrix"`. Set `MTD_3R1` and `MTD_3R2` to those directories respectively. For segmented cases serve the latter in a separate console with `py -3.10 ./scripts/Qualify-SegmentContinuity.py serve "$e/matrix"`. Stop with the `stop` file in that directory. Run the two versions sequentially against that fixture.

```powershell
$boundaryFilter = 'FullyQualifiedName~LocalReviewCannotBeSavedImportedOrExportedAsAPreset|FullyQualifiedName~DiscoveryTransportStateIsDroppedAndSourceIsBound'
$checksFilter = 'FullyQualifiedName~Stage3UEntryTests|FullyQualifiedName~WebRemoteIntegrationTests.RemotePresetsAndPriority|FullyQualifiedName~NamedDownloadPresetTests|Fixture=Stage3UUI|FullyQualifiedName~RealChildProcessReceivesOneJar|FullyQualifiedName~AuthenticationFailureHasOneBudget|FullyQualifiedName~BatchCommittedUpdatesAndMetadataSnapshotsRetainUnknownFields|FullyQualifiedName~UnknownRangeAndFormatData|FullyQualifiedName~AuthAndInteractiveLiveNever|Fixture=Stage3Q1|Fixture=Stage3R2Policy|FullyQualifiedName~VodScheduleTests|FullyQualifiedName~Stage3CNetwork_Rejects'
$networkFilter = 'Fixture=Stage3CRuntime|Fixture=Stage3DTransportProfiles'
$cFilter = 'Fixture=Stage3CRealNetwork'
$expertFilter = 'Fixture=Stage3SReplay|Fixture=Stage3TReplay'
$sponsorFilter = 'FullyQualifiedName~DefaultServiceThroughEditor&DisplayName~Mark&DisplayName~4&DisplayName!~14|FullyQualifiedName~ModernDefaultServer&DisplayName~MarkA'
$refreshFilter = 'Fixture=Stage3RControls'
$segmentsFilter = 'FullyQualifiedName~SegmentedEditor&DisplayName~switch|FullyQualifiedName~SegmentedMedia&DisplayName~duplicate'
$httpFilter = 'FullyQualifiedName~ReopenAndRetryRequiresConfirmedBytes&DisplayName~pageModernTyped|FullyQualifiedName~ReopenAndRetryRequiresConfirmedBytes&DisplayName~cancel'
```

Use the checks, boundary and network filters once each. The transport theory itself runs both versions. Use every other filter once per executable. Test results are individual TRX UnitTestResult records. Deduplicate by testId across versions and cross-check by full test name. Do not add internal loops or CLI cases to the test count.
