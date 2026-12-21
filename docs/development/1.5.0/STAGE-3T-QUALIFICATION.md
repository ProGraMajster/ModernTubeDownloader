# Windows 3T · Release qualification

## Scope and provenance

The [user workflow](STAGE-3T-REPORT.md) was exercised in the existing `work/1.5.0` checkout. Entry `490999ef2eee67fc664b5eda2aba61148b11c53d`, characterization `d0f1bacf988b8040bf154d6858b10fffd90d3bc6`, final product and tests `298efae3b918e51745ffd4174445022b4264d2d5`. Windows x64, SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The Release build of the test project and dependencies took 33.17 s with zero warnings and errors. Only focused Release selections were run.

| Windows x64 yt-dlp | SHA-256 checked against [3S](STAGE-3S-QUALIFICATION.md) | Pinned upstream | Available / unavailable / rejected | Providers |
|---|---|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [8e2116f](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L625-L637) | 47 / 0 / 0 | 1, curl_cffi |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [86991df](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L625-L637) | 47 / 0 / 0 | 1, curl_cffi |

Both explicit uncolored list captures had exit 0, empty stderr and the same saved stdout SHA-256 `ac359096a6e0ccf15eaedf3becf32b8d705737730b86c430da97ce3e4995cc48`. This file hash depends on serialization. The canonical SHA-256 is `8e98aad6cbf39e0412a95638c3e6ff0005320b1fe497cb27794461e6cf587302` over ordered lowercase `client-version:os-version` rows, UTF-8, LF separators without final LF. The table has no end marker. After validating headers, provider, shape and uniqueness, the digest catches loss of an entire final row as well as substitution. Neither row count nor selectable rows are built into the application.

Before production changes, entry06 passed two tests including the authenticated Remote denial, entry12 passed one. Each used the existing native list and an independent default simulation with one page request. The legacy parser and composer accepted the pair, Expert search, editor, file and alias did not enable it. `d0f1bac` preserves those expectations. The current entry test checks the new search result and requires a successful list before manual selection.

## Independent CLI HTTP controls

The supplied `MTD-3T-Probe.py` SHA-256 was `d84e7511b482d2742256b96bf2226e6272d411c5afbffeabc878834c1ec03083`. Its parser/server self-test and both executable runs passed from Downloads. The self-test launched no application or yt-dlp. Each executable gave four successful page reads in the order below and rejected `mtdunknown-999:windows-10` with exit 1 and zero HTTP requests. All four selections stayed identical. No credentials were received.

The repository script [Qualify-ExpertHttpProfiles.py](../../../scripts/Qualify-ExpertHttpProfiles.py) independently checked the binary hash before and after each run, one version call, one list call and seven attempted simulations per executable. Each had six successes, six GETs, no media calls and one expected native error before HTTP. The extra rows were `chrome-152:macos-26` (Chrome family, hint present) and `safari-26.0.1:macos-26` (Safari family, hint absent). A separate smoke of the `serve` example ran the emitted command once per approved EXE with the Expert prefix. Both returned `probe-1` and `0`, one GET each with the Chrome hint. These are independent CLI observations, excluded from application counts.

## Independent upstream selection

Both [December 6](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/networking/_curlcffi.py#L116-L192) and [December 12](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/networking/_curlcffi.py#L116-L192) provider maps contain 47 combinations. The [Windows build](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/.github/workflows/build.yml#L458-L473) includes curl_cffi. The [list generator](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L997-L1032) can also display unavailable entries. The [display order](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L4248-L4262) differs from [first compatible matching](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/networking/impersonate.py#L103-L124). [Partial fields](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/networking/impersonate.py#L34-L58) can therefore change meaning as providers change.

Isolated Python 3.12.10 used each pinned parser and real `YoutubeDL` [availability check](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/YoutubeDL.py#L777-L782), `InfoExtractor._request_webpage`, [request director](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/networking/common.py#L94-L130) and `CurlCFFIRH` resolution through the [session call](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/networking/_curlcffi.py#L318-L333). An in-memory stand-in for the pinned curl_cffi 0.17.0 recorded the library argument and supplied a response. The test compared it with the resolved response extension. Socket connections, DNS and process launch were disallowed. No provider was installed. Both trees passed all eight controls independently.

| Requested | Extractor override | Resolved | Session argument |
|---|---|---|---|
| chrome-152:windows-10 | none | chrome-152:windows-10 | chrome152 |
| firefox-155:windows-10 | none | firefox-155:windows-10 | firefox155 |
| chrome-152:macos-26 | none | chrome-152:macos-26 | chrome152_macos |
| safari-26.0.1:macos-26 | none | safari-26.0.1:macos-26 | safari2601 |
| chrome | none | chrome-152:windows-10 | chrome152 |
| empty string | none | chrome-152:windows-10 | chrome152 |
| chrome-152:windows-10 | firefox-155:windows-10 | firefox-155:windows-10 | firefox155 |
| firefox-155:windows-10 | chrome-152:windows-10 | chrome-152:windows-10 | chrome152 |

The first displayed row was `chrome-133:macos-15` on both. An empty value is different from omitting the option. Expert rejects broad and repeated selectors even though upstream accepts them. The real executable observations below agree with the explicit family choices. The Python check measures selection before native transport. Server observations alone cannot establish the OS, negotiated TLS parameters, exact backend call or behavior of later extractor requests.

## Desktop application and real HTTP

`Stage3TClientTests.cs` opened Ctrl+K and the actual Expert dialog from each MainForm under ModernFormsTestHost. Each fresh profile pointed at one reviewed executable. An observing runner passed the request unchanged to `AsyncProcessRunner`. The origin served one constant HTML page titled “MTD local fixture” with a 160 × 96 video element referencing `/media.mp4`. The server counted every path and method. The results store only coarse family and presence flags for request headers. No `--load-pages`, User-Agent override, traffic trace, proxy, browser data or public site participated in the profile measurements.

| Release | Shell | Native list seconds | Read click through re-enabled editor, seconds | Version probes / lists / source launches | Page GETs / media requests | Ordinary job GETs |
|---|---|---:|---:|---|---|---:|
| .06 | Classic | 2.276 | 4.239 | 8 / 1 / 7 | 7 / 0 | 2 |
| .06 | Modern | 1.976 | 4.214 | 8 / 1 / 7 | 7 / 0 | 2 |
| .12 | Classic | 2.184 | 4.107 | 8 / 1 / 7 | 7 / 0 | 2 |
| .12 | Modern | 1.958 | 4.149 | 8 / 1 / 7 | 7 / 0 | 2 |

These are single observations under concurrent local test load. The wall time includes the separate runtime check. The totals cover the four main dialogs after tool initialization. Search, insertion, review and listing generated zero source requests. No process ran on opening the dialog again. The lists had independent exit codes. All 32 utility invocations exited 0 without truncation. The 32 version probes are additional. Outside this matrix the two entry tests each launched one list and one default simulation and the two guard tests obtained one native list each. The 16 keyboard cases each obtained one native list without analysis. This gives 24 real list calls and 30 real analyses in the final 3T-specific tests. Controlled runner substitutions in the guard tests are excluded.

The exact common argv prefix below substitutes `<session>` for a new empty directory. `<url>` below stands for one unchanged `http://127.0.0.1:<port>/probe.html` per dialog. Each whitespace-separated word is a distinct argument, including the final separator. The first suffix is an explicit capability read. The next seven suffixes are independent actions in order. The second `--simulate` is the explicit editor token following the utility default.

```text
--ffmpeg-location <session> --ignore-config --no-plugin-dirs --no-remote-components --no-js-runtimes --no-cookies --no-cookies-from-browser --no-cache-dir --no-playlist --simulate --socket-timeout 10 --retries 0 --extractor-retries 0 --encoding utf-8
```

```text
--color never --list-impersonate-targets
--no-exec --no-mark-watched --simulate --print id --print format_id -- <url>
--impersonate chrome-152:windows-10 --no-exec --no-mark-watched --simulate --print id --print format_id -- <url>
--impersonate firefox-155:windows-10 --no-exec --no-mark-watched --simulate --print id --print format_id -- <url>
--no-exec --no-mark-watched --simulate --print id --print format_id -- <url>
--impersonate chrome-152:macos-26 --no-exec --no-mark-watched --simulate --print id --print format_id -- <url>
--impersonate firefox-155:windows-10 --no-exec --no-mark-watched --list-formats -- <url>
--no-exec --no-mark-watched --impersonate chrome-152:windows-10 --simulate --print id --print format_id -- <url>
```

| Run in each dialog | Family observed | Sec-CH-UA | Native result |
|---|---|---|---|
| Ordinary | Chrome | absent | probe-1 / 0 |
| Chrome Windows | Chrome | present | probe-1 / 0 |
| Firefox Windows | Firefox | absent | probe-1 / 0 |
| Cleared | Chrome | absent | probe-1 / 0 |
| Chrome macOS | Chrome | present | probe-1 / 0 |
| Manually entered Firefox with `-F` | Firefox | absent | probe-1, format 0, MP4 over HTTP |
| Chrome with 3S from file | Chrome | present | probe-1 / 0 |

All 28 page requests included Accept-Language. None had Authorization, Proxy-Authorization or Cookie. The identical Chrome family on two systems is expected. Exact argv and separate resolution controls distinguish those identities. The URL was hidden in the reviewed plan, while native stdout can include it. No media probe, transfer or stream occurred during the seven operations. Each ordinary job then used a separate local `p021.mp4` origin, two GETs and one transfer invocation. Each produced one final file and one History entry. The observer checked that no profile or 3S switch went to that job. After Expert alone, the queue, History and default archive were empty. Settings bytes, legacy arguments and ordinary preset remained unchanged. A new dialog had no rows or console result and rejected an unverified manual selection.

## Negative, cancellation and presentation checks

- Both native tables were tested with CRLF, tabs and variable spaces. Every complete target round-tripped through the policy. Empty, shortened, unknown, repeated and case-mismatched values were rejected. A changed provider, annotation, column, duplicate, malformed component, terminal escape, valid-looking substitution, missing row, wrong hash and withdrawal all failed closed.
- The controlled runner returned the native table on stderr only, altered it, set truncation or changed the exit code. The form retained raw output and a reason without enabling selection. A delayed result after A → B → A or Cancel did not activate any row. An identical table from an analysis did not grant a catalog. A simulated native source error produced one attempt and no fallback. These are deliberate test substitutions, separate from the unknown-client EXE result.
- Both shells refused stale configuration after changing a fixed alias in a Unicode child file. Editing and restoring the URL still required fresh review of the file. The editor accepted a validated exact pair alongside the two reviewed file restrictions. Raw file and alias profiles were refused. Verification rejected changed final arguments, cache or managed JS additions, multiple sources, preset, report, account, command, forced-check and utility combinations.
- The initial keyboard trial found that moving focus on key-down sent the same Enter release to the read button. Focus now moves on key-up. Another development test exposed rigid whitespace in the optional information heading. It now uses the same whitespace splitting as the columns. Final tests retained both checks.
- All 13 new resource keys were checked in each of 16 languages. The 16 keyboard cases used .06 in both shells, English, Polish, German and Japanese at 100% and 150% app text scale, 980 × 820 dialog viewport. They exercised Enter, Space, Down, accessible names, localized review, pending selection, redaction, placement and text measurement of all 47 rows, including `safari-26.0.1:macos-26`. Native Windows desktop, screen-reader speech and physical DPI were **not executed**.
- The 3S rerun included all 32 independent Python controls, 36 successful nine-step shell analyses across the four combinations, explicit restrictions, real cancellation and deadline, 524,288-character truncation and ordinary queue return. The short 3R.2 checks covered the two range-switch editors, duplicate DASH index and one Mark control per executable. The shared process launcher and private JSON channel did not change. No new private JSON qualification is claimed.

## Final test accounting

**385 passed, 0 failed, 0 skipped** in 16 new Release TRX files, 363 distinct IDs and names. The three pre-change executions, development runs, Python controls, standalone CLI and historical 353 and 539 executions are excluded. The durations below are rounded console reports. Independent selections overlapped.

| TRX stem | Passed | Duration |
|---|---:|---|
| finalt06 / finalt12 | 4 / 4 | 156 / 159 s |
| finalui06 | 16 | 122 s |
| finalpolicy06 including Remote, tokenizer, runtime and retention | 174 | 22 s |
| finaldesk06 | 122 | 25 s |
| finalnative06 including both EXEs | 29 | 153 s |
| finals06 / finals12 | 7 / 7 | 156 / 159 s |
| finaln06 / finaln12 | 2 / 2 | 120 / 84 s |
| finalp06 / finalp12 | 4 / 4 | 65 / 64 s |
| finalimport06 / finalimport12 | 1 / 1 | 28 / 26 s |
| finalr06 / finalr12 | 4 / 4 | 84 / 80 s |

The registry difference from `490999e` is one qualified scoped Expert group. The resulting 183 integrations include 45 partial groups. The other categories are 32 baseline, 18 pending and 17 unavailable. All 250 groups and 317 distinct spellings remain represented. The implementation overlay retained every earlier rule, and only the generated `--impersonate` group changed. The generator check passed. All 366 evidence references (62 distinct) resolved to files. The new reports' local links and the syntax of the three PowerShell blocks below were checked separately.

## Reproduction

Run in PowerShell from the checkout with restored dependencies and the reviewed executables. Adjust read-only input roots if necessary. The current run used `%TEMP%\MTD-1.5.0-Stage3T-Q1` for new evidence. No Downloads file is needed by these repository tests. The optional supplied comparison ran separately from its own directory.

```powershell
$root = Join-Path $env:TEMP ("MTD-3T-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root
$tools = Join-Path $env:TEMP 'MTD-1.5.0-Stage3F-20261215/tools'
$cacheInputs = Join-Path $env:TEMP 'MTD-1.5.0-Stage3M-20261217'
$previous = Join-Path $env:TEMP 'MTD-1.5.0-Stage3R-Q1'
$env:MTD_STAGE3D_OLD = "$tools/2026.12.06/yt-dlp.exe"
$env:MTD_STAGE3D_NEW = "$tools/2026.12.12/yt-dlp.exe"
$env:MTD_STAGE3A_FFMPEG = "$tools/ffmpeg/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$tools/ffmpeg/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$tools/deno/deno.exe"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3O_PAGES = "$root/pages"
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
if ($LASTEXITCODE) { throw "Build failed" }
function Invoke-ExpertQualification($name, $filter) {
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    $env:MTD_STAGE3A_YTDLP = if ($name.EndsWith("12")) { $env:MTD_STAGE3D_NEW } else { $env:MTD_STAGE3D_OLD }
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-build --no-restore --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
    if ($LASTEXITCODE) { throw $name }
}
foreach ($v in "06","12") {
    $exe = if ($v -eq "06") { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    Get-FileHash -LiteralPath $exe
    py -3.10 -I -B ./scripts/Qualify-ExpertHttpProfiles.py cli "2026.12.$v" $exe
    if ($LASTEXITCODE) { throw "CLI comparison failed" }
    Invoke-ExpertQualification "finalt$v" 'Fixture=Stage3TEntry|Fixture=Stage3TGuards|Fixture=Stage3TReplay'
}
Invoke-ExpertQualification finalui06 'Fixture=Stage3TUI'
Invoke-ExpertQualification finalpolicy06 'Fixture=Stage3SPolicy|Fixture=Stage3EExpert|FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~Stage3DOptionsResolveLabels|FullyQualifiedName~Stage3EFeaturesHaveExplicitResources|FullyQualifiedName~WebRemoteSecurityTests|FullyQualifiedName~WebRemoteIntegrationTests.RemotePresetsAndPriority|FullyQualifiedName~WebRemoteIntegrationTests.OptInAuthQueueActionsValidationAndShutdown|FullyQualifiedName~SignedRuntimeProfileTests|FullyQualifiedName~ProcessOutputRetentionTests|Fixture=Stage3TPolicy|FullyQualifiedName~CommandPaletteShortcutAndKeyboard'
```

For the optional original control use `Push-Location` to the directory containing the verified probe, run `py -3.10 ./MTD-3T-Probe.py --self-test`, `py -3.10 ./MTD-3T-Probe.py "$env:MTD_STAGE3D_OLD"` and `py -3.10 ./MTD-3T-Probe.py "$env:MTD_STAGE3D_NEW"`, then `Pop-Location`. For the independent source controls use the corresponding unmodified extracted trees named below.

```powershell
$python = "$tools/../ejs-offline/python312/python.exe"
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
foreach ($revision in "8e2116f51251506f0f041f089695a375b528ed4b","86991dfea6bcfd83eb25c29579026f60460aed13") {
    $version = if ($revision.StartsWith("8e21")) { "2026.12.06" } else { "2026.12.12" }
    $tree = "$cacheInputs/yt-dlp-$revision"
    & $python -I -B ./scripts/Qualify-ExpertHttpProfiles.py source $version $tree
    if ($LASTEXITCODE) { throw "3T source check failed" }
    & $python -I -B ./scripts/Qualify-ExpertRestrictions.py $tree "$root/pages"
    if ($LASTEXITCODE) { throw "3S source check failed" }
}
```

For the additional regressions use the existing [3S fixture instructions](STAGE-3S-QUALIFICATION.md#reproduction), with this new root. Only the unrelated 3M cache regression uses its non-forwarding loopback proxy and local test certificate. Its external qualification copy also stops on a sentinel within its existing 900-second bound. No system trust changes.

```powershell
$env:MTD_STAGE3L_NATIVE = "$env:TEMP/MTD-1.5.0-Stage3L-20261217"
$env:MTD_STAGE3D_EXPERT = "$root/print"
$env:MTD_STAGE3M_FIXTURE = "$root/native-app-qualification/ready.json"
$env:MTD_STAGE3N_SERVER = "$root/origin"
py -3.10 ./scripts/Qualify-SegmentContinuity.py create "$root/matrix"
# Separate terminals, same paths and FFmpeg variables
# py -3.10 ./scripts/Qualify-SegmentContinuity.py serve "$root/matrix"
# py -3.10 ./scripts/Qualify-YtDlpPresets.py "$root/origin" --serve
# py -3.10 "$cacheInputs/serve-qualification.py" $root $tools
# Wait for matrix/address, origin/origin.txt and native-app-qualification/ready.json.
Invoke-ExpertQualification finaldesk06 'Fixture=Stage3L|Fixture=Stage3LNative|Fixture=Stage3LUI|Fixture=Stage3M|Fixture=Stage3MUI|Fixture=Stage3MProcess|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3P'
Invoke-ExpertQualification finalnative06 'Fixture=Stage3MNative|FullyQualifiedName~Stage3DExpert|Fixture=Stage3EDurability'
foreach ($v in "06","12") {
    $env:MTD_STAGE3O_PAGES = "$root/pages"
    Invoke-ExpertQualification "finals$v" 'Fixture=Stage3SReplay|Fixture=Stage3SStop|Fixture=Stage3S'
    Invoke-ExpertQualification "finaln$v" 'Fixture=Stage3NExpert'
    Invoke-ExpertQualification "finalp$v" 'Fixture=Stage3PReplay'
    $env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$root/finalp${v}Profiles/classic*/Moja*.txt").FullName
    Invoke-ExpertQualification "finalimport$v" 'Fixture=Stage3PImport'
    $env:MTD_3R2 = "$root/matrix"
    $env:MTD_STAGE3Q_SOURCE = "$previous/source"
    $env:MTD_STAGE3O_PAGES = "$previous/source/pages"
    Invoke-ExpertQualification "finalr$v" 'FullyQualifiedName~SegmentedEditor&DisplayName~switch|FullyQualifiedName~SegmentedMedia&DisplayName~duplicate|FullyQualifiedName~DefaultServiceThroughEditor&DisplayName~Mark&DisplayName~4&DisplayName!~14'
}
New-Item -ItemType File -Path "$root/origin/stop","$root/matrix/stop","$root/native-app-qualification/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --output ./docs/development/1.5.0/YTDLP-OPTION-PROGRESS.json
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check 490999e
```

All test servers exited. The summed checkout including Git started at 3,460,036,282 bytes, with application bin 1,232,552,123 and test bin 991,017,631. The post-test snapshot before documentation completion was 3,461,488,154, 1,232,591,015 and 991,125,299 respectively. External evidence occupied 11,572,253 bytes before the cleanup manifest. Eight reproducible oversized 3S fixture copies totaling 4,325,766 bytes matched reconstructed content, paths and SHA-256 and passed exclusive access checks. Only those copies were removed. The evidence and manifest retained 7,249,232 bytes outside Git. Free space on C: was 449.541 GiB at entry, 449.057 GiB after testing and 449.038 GiB after cleanup. Other activity affects volume readings. No existing build tree or older evidence was removed.
