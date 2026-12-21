# Windows 3S · Release qualification

## Checkout and build

The existing `work/1.5.0` checkout started at `5b3c79b7af975290b84dcdb0724b296ecb04206b`. [3R.2 report](STAGE-3R2-REPORT.md) and [qualification](STAGE-3R2-QUALIFICATION.md) identify `870f782` as the prior qualified tree and `2349736` as its last production change. No tracked changes or existing 3S implementation were present. Untracked `AGENTS.md` and `docs/development/1.4.1/MODERNTUBEDOWNLOADER-1.4.1-PUBLICATION-REPORT.md` were preserved. Master and peeled v1.4.1 stayed at `adb46a5961c69d270e4ed872e0a6cd383981b493`. No hotfix, 1.4.1 testing, new worktree, Android change, release or GitHub mutation.

The review covered the two registries, Expert architecture, security, configuration and file operations, the 3D.4, 3E.3, 3M, 3N and 3P reports, and [the scope issues](STAGE-3S-REPORT.md#scope-and-next-review). Windows x64, SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Final Release at `c6190b299610a5d27853f9d67693dadf597b1c25` took 31.43 s. Zero warnings and errors. The test lanes reused that build.

| File | SHA-256 |
|---|---|
| yt-dlp 2026.12.06 Windows x64 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| yt-dlp 2026.12.12 Windows x64 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| ModernTubeDownloader.dll | `5B4F1B5C4B4DDFDB1A4F8E507A591516067481A3BA986A215E4D12C9392A453B` |
| ModernTubeDownloader.Tests.dll | `1BF57EA3ED2C2CAF4BB3D146A4239485C21948EE006842CC8368897DE5E82021` |

Both executable versions and digests matched 3R.2. The two released sources have identical `options.py` (SHA-256 `A50A078D5CE8D59E9814783559A83442DE15D8CC43DFB8DA2CD6648BA1839672`), `__init__.py` and `postprocessor/exec.py`. The extractor line positions differ.

## Entry behavior

The pre-change tests are preserved at `7634513`. Two passing cases on each build, separate from the final total. Both exact catalog entries had arity zero. The Expert search returned zero rows for each. Manual validation disabled Run and the approved-file grammar rejected the direct line and alias. The unmodified application's loopback MP4 simulation printed `p021`. Neither flag appeared in its preview or the executable's verbose command-line diagnostic. The legacy queue parser already accepted each exact negative spelling. The overlay had neither implementation entry and both generated groups were pending. No new credit is assigned to that prior parser behavior.

## Source and controls

| Behavior | .06 source | .12 source |
|---|---|---|
| Watch default and last setting | [options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L531-L538) | [options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L531-L538) |
| Login or supplied session gate | [common](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/common.py#L3953-L3959) | [common](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/common.py#L3960-L3966) |
| Two callbacks | [YouTube](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/youtube/_video.py#L2303-L2342) | [YouTube](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/youtube/_video.py#L2355-L2394) |
| Command mappings | [options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L1770-L1791) | [options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1770-L1791) |
| Separate legacy field and Exec registration | [normalize](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/__init__.py#L578-L583) · [register](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/__init__.py#L730-L736) | [normalize](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L578-L583) · [register](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L730-L736) |
| Invocation replaced by recorder | [ExecPP](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/exec.py#L33-L40) | [ExecPP](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/exec.py#L33-L40) |

[Offline control script](../../../scripts/Qualify-ExpertRestrictions.py) ran separately against each retained tree using isolated CPython 3.12.10. The upstream library requires 3.11 or later. Each run exited 0 with seven watch and nine command checks. Both returned the following results, 32/32 observations in total. Subprocess creation and non-loopback connections were denied by the harness. No real credentials, browser profile or account were used.

### Watched callback

The script adds `videostatsPlaybackUrl` and `videostatsWatchtimeUrl` to a synthetic 3P player response. A loopback server returns that metadata and separately counts the two yt-dlp callbacks. Only the session-present property is substituted. The parser, session gate, URL derivation and HTTP calls are upstream code.

| Ordered flags | Synthetic session | Metadata | Playback | Watchtime |
|---|---|---:|---:|---:|
| none | yes | 1 | 0 | 0 |
| `--no-mark-watched` | yes | 1 | 0 | 0 |
| negative twice | yes | 1 | 0 | 0 |
| `--mark-watched` | no | 1 | 0 | 0 |
| `--mark-watched` | yes | 1 | 1 | 1 |
| positive then negative | yes | 1 | 0 | 0 |
| negative then positive | yes | 1 | 1 | 1 |

### Command phases

The script asserts the exact parser list and runs `pre_process`, `before_dl`, `post_process` and `after_move` through the upstream processor dispatcher. Only the final `Popen.run` is replaced. Its recorder accepts four inert markers. No shell command runs. The multi-entry input is `--exec before_dl:FIRST --exec before_dl:SECOND --exec THIRD`. Reset is `--no-exec`. Legacy is `--exec-before-download LEGACY`.

| Ordered input | Registered Exec processors | Recorded invocation intents |
|---|---:|---|
| absent, reset only, reset twice (three cases) | 0 each | none |
| multi-entry | 2 | before_dl FIRST, SECOND and after_move THIRD |
| multi-entry then reset | 0 | none |
| reset then multi-entry | 2 | before_dl FIRST, SECOND and after_move THIRD |
| multi-entry then reset then `--exec post_process:FIRST` | 1 | post_process FIRST |
| legacy then reset, reset then legacy (two cases) | 1 each | before_dl LEGACY |

The isolated controls demonstrate what suppression means. A successful simulation by itself would miss phases and might lack a session. No positive variant was executed through MTD.

## Actual Windows executable evidence

[Control and policy tests](../../../ModernTubeDownloader.Tests/Stage3SRestrictionsTests.cs) and [replay tests](../../../ModernTubeDownloader.Tests/Stage3SReplayTests.cs) used fresh profiles. The full matrix opened **Ctrl+K → yt-dlp Expert CLI** in ModernFormsTestHost. The file selection callback substituted a fixed local path. The import, review, controls, policy, verification, leased executable, argument list, consoles and queue were real. The Windows file picker and a visual inspection of a native desktop were **not executed**.

| Desktop | yt-dlp | Approved analyses | Version reads | Local watch page / player reads | Playback / Watchtime | Media / SponsorBlock / user commands | Exit |
|---|---|---:|---:|---|---|---|---|
| Classic | 2026.12.06 | 9 | 9 | 9 / 9 | 0 / 0 | 0 / 0 / 0 | 9 × 0 |
| Modern | 2026.12.06 | 9 | 9 | 9 / 9 | 0 / 0 | 0 / 0 / 0 | 9 × 0 |
| Classic | 2026.12.12 | 9 | 9 | 9 / 9 | 0 / 0 | 0 / 0 / 0 | 9 × 0 |
| Modern | 2026.12.12 | 9 | 9 | 9 / 9 | 0 / 0 | 0 / 0 / 0 | 9 × 0 |

All 36 analyses returned `mtd3o000001` and `18`. Each Run made one separate `--ignore-config --version` probe and one utility start. The counts cover application-owned launches. No OS-wide process tracing was used. The service supplied no private stdin, JSON handoff, extractor replacement, extra manifest fetch, JS runtime or transfer. No managed JS helper was requested or observed. Both versions warned of no supported JavaScript runtime. No positive Deno test or public-site compatibility claim is included. Startup of the test profiles and the subsequent queue jobs are outside the table.

The recorded application argv for the imported example was as follows. The session path and source are placeholders. The explicit second `--simulate` is the editor token.

```text
--ffmpeg-location <session> --ignore-config --no-plugin-dirs --no-remote-components --no-js-runtimes --no-cookies --no-cookies-from-browser --no-cache-dir --no-playlist --simulate --socket-timeout 10 --retries 0 --extractor-retries 0 --encoding utf-8 --no-exec --no-mark-watched --simulate --print id --print format_id -- <media URL>
```

For the synthetic YouTube runs the test adapter inserted `--load-pages --proxy http://127.0.0.1:<port> --no-quiet` immediately before `-- <media URL>`. It used a fresh per-run fixture directory, directed media and tracking URLs at loopback and filtered only diagnostic lines from the displayed stdout. The actual URL token was `https://www.youtube.com/watch?v=mtd3o000001`. The two metadata reads were from disk. No missing-page fallback or extra load appeared. The proxy had no forwarding route. There were no server requests in Expert. The player responses included both tracking URLs. These zero counts are distinct from the positive upstream HTTP controls. The adapter compared directory entries before and after each analysis. The app session was empty and removed.

| Run | Tokens after the managed prefix and before the editor simulation | Additional projection after `--print format_id` |
|---|---|---|
| 1 | none | none |
| 2 | `--no-mark-watched` | none |
| 3 | `--no-exec` | none |
| 4 | `--no-exec --no-mark-watched` | none |
| 5 | `--no-exec --no-mark-watched --no-exec --no-mark-watched` | none |
| 6 | none, editor `-t mp4` | MP4 projection |
| 7 | `--no-exec --no-mark-watched`, editor `-t mp4` | MP4 projection |
| 8 | `--no-exec --no-mark-watched` from the example file | none |
| 9 | `--no-exec --no-mark-watched` via relative `nested/żółć.conf`, then `--no-exec` from the editor | none |

The MP4 projection was `--format-sort vcodec:h264,lang,quality,res,fps,hdr:12,acodec:aac --format bv*+ba/b`. Each redacted preview matched the final application argument sequence. No preset, alias declaration, path to a configuration file or personal profile appeared in the source arguments. As a second check outside the replay adapter, each build ran each negative flag separately on a loopback MP4 with `--verbose --simulate --print id -- <loopback MP4>` after the flag. All four printed `p021`. Their native command-line diagnostics confirmed the requested flag and absence of the other.

Search, insertion, review, editing, import, changed file and refusal started zero analyses. Edited configurations required a fresh review. Replacing the included file after review blocked Run before a probe. Re-review restored the permitted path. Unused unsafe definitions, attached values, unknown aliases, abbreviations, both orders of the positive settings, legacy command hooks, private JSON, credential, plugin, JS, archive and extractor options failed closed. Error text omitted the sentinel value. Opening the utility again restored `--help`, no config and empty output. Authenticated loopback Remote requests to `/api/expert/run` exposed no command endpoint or queue/History effects.

In each matrix cell the app retained its settings bytes, legacy arguments and saved native selector `b`. The queue, History and default archive were empty after Expert. A subsequent ordinary queue job performed one media transfer with `b`, no new flags, a published file and exactly one History row. This check is separate from the legacy parser tests and the independent 3R.2 jobs.

With each executable the Cancel button interrupted a real stalled loopback proxy connection. A separate controlled clock left the operation running at 44 seconds and triggered its existing deadline at 45. The UI showed Cancelled or Timeout as appropriate. Peer EOF/reset, no pending new connection, empty process tracking and empty session root were asserted. This was an accelerated deadline test. A 540,000-character synthetic title produced exit 0 with truncation reported at 524,288 captured stdout characters, one probe, one utility and no extra file. The limit drains the stream. It does not convert an otherwise successful utility into a download.

## Final test accounting

13 Release TRX files contain **353 passed executions, 335 unique test IDs and names, 0 skipped, 0 failed**. 317 ran once and 18 ran against both binaries. The separate 32 upstream checks, four entry executions, exploratory runs, repeats and the historical 539 from 3R.2 are excluded. The initial local test build needed a missing namespace import for the text-scale fixture. No acceptance criterion or runtime timeout was relaxed.

| TRX name without extension | Passed | Reported duration |
|---|---:|---|
| finalpolicy06 | 166 | 21 s |
| finaldesk06 | 122 | 22 s |
| finalnative06 (both executables) | 29 | 152 s |
| finals06 / finals12 | 7 / 7 | 154 / 154 s |
| finaln06 / finaln12 | 2 / 2 | 121 / 96 s |
| finalp06 / finalp12 | 4 / 4 | 65 / 65 s |
| finalimport06 / finalimport12 | 1 / 1 | 31 / 30 s |
| finalr06 / finalr12 | 4 / 4 | 82 / 85 s |

The language check inspected each of four new strings in all 16 resource sets. Sixteen host cases exercised English, Polish, German and Japanese at 100% and 150% app text scale, in each shell. They checked names, translated search hints, accessible help, insertion, localized effect lines, scrollability, control separation, redaction and Run availability. They do not prove native pixel appearance, OS DPI behavior or screen-reader speech.

The targeted 3R.2 jobs ran on each executable. Both editors refused the HLS range switch on `single.ts`. Strong ETags were `"da13f8bff87f6582"` twice then `"f212e2eafa198ceb"`. The first attempt produced zero published bytes, zero History and zero archive. Only explicit retry from byte zero published stable B (35,277 bytes, SHA-256 `BB30DE39C78147CC6C6643419CA72DD42B71B3ED7913D4C4287937E4095AD7F6`). The known duplicate DASH plan failed with zero published bytes, History and archive. Both refusals used `Transfer.UnverifiedHttpResponse`. The valid native Mark job recorded one service request each and completed without a post-processing warning. No shared launcher, runtime verifier or private JSON handling changed.

## Reproduction

Use a fresh external directory. The run used `%TEMP%\MTD-1.5.0-Stage3S-Q1`. The existing 3F tools, two read-only upstream trees retained from 3M, 3L native inputs and the [3R](STAGE-3R-QUALIFICATION.md) source directory are inputs only. The 3M fixture script is the retained loopback proxy from [3M](STAGE-3M-QUALIFICATION.md). This run copied it outside the repository and replaced its 900-second wait with a loop bounded to the same duration that also checks `native-app-qualification/stop`. It used a fixture certificate local to the test process. No system trust changes.

```powershell
$root = Join-Path $env:TEMP ("MTD-3S-" + [guid]::NewGuid().ToString("N"))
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
$env:MTD_STAGE3L_NATIVE = "$env:TEMP/MTD-1.5.0-Stage3L-20261217"
$env:MTD_STAGE3D_EXPERT = "$root/print"
$env:MTD_STAGE3M_FIXTURE = "$root/native-app-qualification/ready.json"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_STAGE3O_PAGES = "$root/pages"
foreach ($exe in $env:MTD_STAGE3D_OLD,$env:MTD_STAGE3D_NEW) {
    Get-FileHash -LiteralPath $exe
    & $exe --ignore-config --no-plugin-dirs --version
}
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
py -3.10 ./scripts/Qualify-SegmentContinuity.py create "$root/matrix"
foreach ($revision in "8e2116f51251506f0f041f089695a375b528ed4b","86991dfea6bcfd83eb25c29579026f60460aed13") {
    & "$tools/../ejs-offline/python312/python.exe" -I -B ./scripts/Qualify-ExpertRestrictions.py "$cacheInputs/yt-dlp-$revision" "$root/pages"
    if ($LASTEXITCODE) { throw "Upstream control failed" }
}
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
# Start in separate terminals with the same paths and FFmpeg variables.
# py -3.10 ./scripts/Qualify-SegmentContinuity.py serve "$root/matrix"
# py -3.10 ./scripts/Qualify-YtDlpPresets.py "$root/origin" --serve
# py -3.10 "$cacheInputs/serve-qualification.py" $root $tools
# Wait for matrix/address, origin/origin.txt and native-app-qualification/ready.json.

function Invoke-ExpertQualification($name, $filter) {
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    $env:MTD_STAGE3A_YTDLP = if ($name.EndsWith("12")) { $env:MTD_STAGE3D_NEW } else { $env:MTD_STAGE3D_OLD }
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-build --no-restore --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
    if ($LASTEXITCODE) { throw $name }
}
Invoke-ExpertQualification finalpolicy06 'Fixture=Stage3SPolicy|Fixture=Stage3EExpert|FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~Stage3DOptionsResolveLabels|FullyQualifiedName~Stage3EFeaturesHaveExplicitResources|FullyQualifiedName~WebRemoteSecurityTests|FullyQualifiedName~WebRemoteIntegrationTests.RemotePresetsAndPriority|FullyQualifiedName~WebRemoteIntegrationTests.OptInAuthQueueActionsValidationAndShutdown'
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
git diff --check
```

The commands show the filters in dependency order. Independent runs used separate profiles and could overlap. The original 3M proxy exits on its own timer. The stop file applies to the qualification copy. All three local servers exited. No test binaries, TRX files, raw logs or media were added to Git.

At entry the summed checkout size was 3,458,614,603 bytes, including app bin 1,232,531,483 and test bin 990,937,859. C: had 450.585 GiB free. After tests and before the final documentation commit these sums were 3,459,931,993, 1,232,552,123 and 991,017,631. External evidence occupied 13,090,689 bytes including the cleanup manifest. Twelve synthetic oversized title copies matched reconstructed fixture hashes and passed path, ownership and exclusive access checks. Removing only those copies left 6,602,040 bytes of evidence. Volume free space read 449.545 GiB before and 449.551 GiB after this step. Volume changes include other activity. Existing build directories and historical evidence were retained.
