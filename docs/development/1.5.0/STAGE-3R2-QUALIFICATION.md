# Windows 3R.2 · Release qualification

## Environment and preservation

The existing Windows x64 checkout was on `work/1.5.0` at `6d0d95896d2520f06da580bfcbb7e514d1086576`. The app and test binaries matched [3R.1](STAGE-3R1-QUALIFICATION.md), with code at `3a41123` and test synchronization at `7a88ce0`. No tracked changes or intervening 3S work were present. Untracked `AGENTS.md` and `docs/development/1.4.1/MODERNTUBEDOWNLOADER-1.4.1-PUBLICATION-REPORT.md` stayed outside the commits. The master and peeled v1.4.1 base was `adb46a5961c69d270e4ed872e0a6cd383981b493`. No other checkout, user profile, existing download tree, TLS setting, device, release or GitHub state was changed.

SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. Final Release build at `870f7822140cab9315ea9e91762324f6e97b0035` took 14.20 s with zero warnings and errors. The last production change was `2349736`. The final filters used --no-build. The table gives SHA-256 digests.

| Input | Digest |
|---|---|
| yt-dlp Windows x64 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| yt-dlp Windows x64 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| FFmpeg N-126435-gf93cd72dde-20260906 | `D2C44C04F7CA81A756B2C2F175D298E39A5CDE9EB64598DF63C8A83AF61FA21F` |
| FFprobe same build | `F635649A2EE8AAD4B4B32CB5AC235CE62F540D68479F571E8181637A496C95E5` |
| Deno 2.9.8 x64 | `924397800533D3EB0ED0C889B20AD70E18B970D93ACD8135BC043F425E528266` |
| Entry app | `07D454F6963F422B7317D8BB1479612B5603674C0B6EDE7807A8809D1F93950A` |
| Entry tests | `FDA2833CBFE42FB208CED9B71F77FDB4551774F548FEA538BF6BD61AACB7DE95` |
| Final app | `EEA9DF7B53F3894644048430FBFF91A64E72A5D11B27B8D8FCCD9D1052A990BF` |
| Final tests | `DE1D9F7D07068BB24AEAD7371A607784E18A2BEF20726D79773F5EBD3E6514CA` |
| Supplied SegmentProbe | `E14C180F9C2DDA6202D944634F2E0A8920FCAC3D0AAFDF9F09FE20763CF7D2CB` |

The isolated evidence root was `%TEMP%\MTD-1.5.0-Stage3R2-Q1`. Its `qa` subdirectory holds final TRX, logs and profiles. Each fixture uses an independent random key. Within a profile, `selection.json`, `processes.jsonl`, `result.jsonl` and `key` link the persisted intent, yt-dlp process IDs and phases, terminal state, artifact digest and corresponding `matrix/<key>/events.jsonl`. Sequence numbers record arrival and line order records the server response order. Status zero records a request held open without a response. Counts on rejected responses are bytes offered by the origin. They need not equal bytes consumed or persisted. Events include object number, synthetic source label, expected request and actual response range, validator, content length, offered bytes, body digest and FFmpeg user-agent flag. The source labels exist only in the laboratory. No production traffic dumping was enabled.

## Entry and independent controls

The supplied Python 3.10 probe exited zero. All three video-only sets (TS, mapped fMP4 and DASH) were byte-identical to the independently encoded intentional transition, including initialization and manifests. The decoded YUV SHA-256 was `fb2f9d1613d0cc590a8eeda577352c670828288624ec9548f4e5e1bac58ed029`. The separate MTD fixtures encode 160×96 H.264, 25 fps, four one-second closed GOPs with no B-frames, plus mono 48 kHz AAC. The video levels are 40 and 216. Tones are 440 and 880 Hz. TS null packets make the three one-file representations exactly 53,392 bytes while preserving packet alignment.

| Segment | Range requested and returned on the correct 206 path | Length | Switch | Scene | Retry |
|---|---|---:|---|---|---|
| 1 | 0–11279, explicit | 11280 | A | C | B |
| 2 | 11280–25191, inherited | 13912 | A | C | B |
| 3 | 25192–39291, explicit | 14100 | B | C | B |
| 4 | 39292–53391, inherited | 14100 | B | C | B |

A, B and C denote one strong validator each for the entire object. A sequential protected attempt stops at the third response. The fourth row describes the fixture and the original downloader. The four-worker barrier accepts all four requests before releasing replies 4, 3, 2, 1. The source decision uses the requested offset, independent of thread scheduling. Parallel stable and sequential stable runs are controls. The 206 start fault returns 25193, the end fault returns 39290, and the total fault advertises 53580. The short response sends 7050 of 14100 bytes. Other faults return 200 with all 53392 bytes or 416 with an unsatisfied range. Weak and absent validators are recorded separately.

The CLI ran first. `lab` retained 118 independent cases (59 per binary, 37 zero and 22 nonzero exits each). Nonzero exits include intended fault controls. The original dummy-offset range MPD was replaced with a real fragmented file and byte offsets. Ten further CLI trials covered that replacement, repeated the period control and added the three planned edits on each version. The revised MPD uses initialization 0–814 followed by 815–2147, 2148–2967, 2968–3787 and 3788–4607. Both extractors failed on missing sourceURL for a same-resource initialization range before media delivery. This is a limitation of the tested representation. The compatible two-period video-only fixture decoded to 100 frames. This period check is CLI evidence only.

| CLI experiment | .06 | .12 |
|---|---|---|
| Plain leaf from private JSON | 1 playlist + 4 whole media GETs | Same |
| Inherited 4096-byte chunk | 1 playlist + 4 whole GETs | 1 playlist + 15 ranged GETs |
| Same inherited value with saved HLS leaf | 0 playlists + 4 GETs | 0 playlists + 15 GETs |
| Native HLS ranges, stable, switch, reverse, scene, weak or absent tag | 4 manifest + 4 media GETs, 100 frames | Same |
| Third range start or total wrong | Exit 0, 100 frames | Same |
| Third range end wrong | Exit 0, strict decoder failed | Same |
| Full response for slice 3 | Exit 0, 175 frames | Same |
| Third response short or 416 | Exit 1. Three media requests for short and four for 416 including the tool's 416 check | Same |
| Forced FFmpeg switch | One coalesced 0–53391 request for A, 100 frames | Same |
| DASH serialized generator, extraction disabled | Nonzero exit, zero origin requests | Same |
| Missing 404, indices 1, 2, 4 per track fixture | Strict failure, explicit skip 75 frames | Same |
| Body cut at indices 1, 2, 4 | Nonzero even with skip. A local output may exist | Same |

At `f251d75` the two four-case queue runs failed all eight safety assertions as intended. In both editors the switch was published as 35,495 bytes, SHA-256 `266498e090414783efaacc4ff66f439142b689819836a09a47d8570d28733fe`. Each had one History row. Modern also recorded one archive entry. The full response produced 60,325 bytes and 175 frames. MPD 1,2,2,4 produced 34,535 bytes with 100 frames but consecutive video PTS of 1.960000, 1.960078, 1.960156 and 1.960234 seconds near the duplicate. Both Modern controls also confirmed the archive. Two Classic .06 native mix controls passed with one History row each. On .12 the initial native Off test passed and Mark and Remove failed with two service calls each.

## Queue observations

| Final route | Analysis | Attempt under stable conditions | Publication rule |
|---|---|---|---|
| Single HLS object | yt-dlp master twice and leaf once | yt-dlp resolves with three manifest requests. Managed client reads one leaf and four ranges. FFmpeg remuxes a local TS. | Only with full byte and identity proof. Sequential switch offers three slices, reverse offers four. No native media fallback after contradiction. |
| Separate HLS TS | Same | Three yt-dlp manifest requests plus one managed classification read. Native yt-dlp reads four manifests and four media objects. | Independent validators are valid. A compatible change can pass. |
| HLS fMP4 | Same | Same plus one initialization object before four media objects. | Compatible replacement initialization accepted. |
| Static MPD, combined Modern | One MPD | One MPD in resolution. Stdin transfer reads two initializations, four video and five audio objects. | Repeated timed object and missing selected representation stop before media. |
| Static MPD, separate Classic | One MPD | Two resolutions, one MPD each. First transfer reads five video objects including initialization, second reads six audio objects. | Separate selections can resolve at different moments. |
| Ordinary replayed HTTP(S) | Saved extractor pages | Resolution reads no media. One full GET per successful selected track. | Direct continuation retains its separate 3E.1 contract. |

Counts describe these exact fixtures. A fresh archive identity check can add three manifest reads on Modern retry. The process harness arms a phase before each native launch. An immediately following managed leaf or range read shares that phase label but is outside the completed child. The native media flag and recorded input byte count distinguish the two paths. No FFmpeg range inference was made from a merge alone.

The static manifest uses SegmentTemplate, SegmentTimeline and separate representation IDs. Video starts at number 1. Audio includes a short fifth packet group after four media segments. Removing selected ID 0 in favor of ID 7 fails format resolution. A compatible changed manifest with the original selected IDs can supply a full B. The HLS mid-transfer case changes the available manifest after segment 2. A downloader that never asks for it again cannot see the edit. The valid discontinuity case and mapped initialization controls prevent treating a scene or header change as proof of corruption.

The media verifier reconstructs each local reference from the actual source objects and remuxes independently. It compares all 100 decoded frames, 40 ms cadence, full PCM hashes, audio packet timing and tones at 0.1 and 0.8 seconds inside each second. HLS has 193536 decoded samples and DASH has 192512. AAC priming accounts for approximately 1024/48000 s of initial offset. A continuously encoded transition has different AAC history and boundary packets than a cut between two independent encodes. The planned edit therefore also uses a second reference built before serving, with the exact A1 A2 B3 B4 packet sequence. In all six planned CLI controls, the ordered manifest, initialization and media bytes matched the corresponding switch under separate URLs. The planned edit and continuously encoded change share video hash `fb2f9d1613d0…`. Their HLS PCM hashes start with `8286edbea` and `340f71241`, respectively. DASH PCM starts with `a9da5fe70` and `5ed040202`.

## Private handoff, overhead and side effects

The 3R.1 wide fixture uses a 10,528,269-byte media file with the YouTube extractor's 10,485,760-byte default. The successful attempt must issue one full HTTP 200 media GET. A cut after 20,951 offered bytes belongs to a failed attempt. Manual retry obtains a new full B. This is a local HTTP transport test with synthetic YouTube pages. No public HTTPS session or TLS override was used.

A separate CLI differential compared one-step extraction with private JSON handoff using the same controlled player responses. Explicit `137+140` and automatic selection both resolved the expected video ID and separate MP4/M4A pair in .06 and .12. Before stripping inherited chunks each track request carried Range. Afterward the requests were one full GET each for 3,892 and 29,984 bytes. The local synthetic caption was requested once, matched all 46 bytes, and source requests retained the selected language. Full decoded video and PCM matched the one-step outputs. Resolution made no media requests. This test injected a VTT entry into the test-only private payload to exercise transport. It did not qualify public caption discovery or the entire subtitle editor. Resolution output was 11,901 bytes and the test payload was 7,324 bytes. Elapsed resolution times for explicit and Auto were 1.672 and 2.469 s on .06 and 4.047 and 2.078 s on .12. These concurrent-run samples are observations from a development machine under concurrent load.

Private-channel controls cover malformed and incomplete JSON, the truncation signal, a selected non-list DASH generator, cancellation inside resolution, at the handoff and in transfer. Cancellation phase tests inject a controlled process runner. A real redirected child closed a 1 MiB stdin early. A second child exceeded the configured 8,388,608-character output limit. The bounded reader reported truncation. No uncontrolled URL retry was permitted. The raw handoff stays in process memory and the child pipe. The pre-existing admission cache under `profile/metadata` is separate. For example, an analysis-side index.json of 7,273 bytes existed both before and after the change, with derived selections that are explicitly removed from transfer input. The test did not purge or migrate that cache. The guard protects the new private result. It does not imply that ordinary user-requested metadata or the existing analysis cache has been disabled.

The twelve wide queue scenarios (six per executable) each issued one complete un-ranged media GET on success. Each of the four cut scenarios also recorded exactly one interrupted GET. All forty original HTTP queue outputs matched the appropriate A or B file byte for byte. The original 3R.1 HTTP CLI comparison was rerun for 11 scenarios per executable. All 22 expected outcomes matched, including expected failed exits and deliberately reproduced splices. The comparison does not constitute a 1.4.1 application run.

## Evidence accounting

Development runs are outside the final counts. The first implementation pilot passed 3/6 and 2/5 segment cases. Windows initially returned a null proxy with IsBypassed false. The selected path therefore stayed native. The filtered editor also hid retention controls. Resolving the proxy address explicitly and returning to the recovery controls fixed those two causes. The SponsorBlock pilot passed 4/4. The next scoped runs passed 2/2, 2/2 and 4/4. They included real child termination and retained fragments. A subsequent Release run passed the initial range assertions but revealed that a truncated HTTP body was reported as a disk error. The final code handles read failure at the stream boundary. The short case now also asserts the localized verification key. Early development of the improved generator had a name collision and an incomplete file inventory for the planned edit. The first adaptive differential incorrectly required the one-step baseline to omit Range. The final comparison explicitly requires its observed inherited Range and rejects Range on the protected transfer. No earlier result is counted as a final pass.

## Service requests and cancellation

All 22 editor runs recorded zero native SponsorBlock operations during private resolution. On each runtime the two Off cases made zero service calls. Each native Mark and Remove job made one. Source-specific language and synthetic headers were absent from service requests. The forced native cut ran once and kept `SponsorBlock.RemoveExperimentalWarning`. Isolated exact RemoveA made one service call and completed with `SponsorServer.Removed`. The HTML error retained the source and surfaced `SponsorCut.Kept404`. Median resolution and transfer times across eleven jobs were 2.808 and 4.245 s on .06 and 3.429 and 2.625 s on .12. Resolution returned 8,254–8,337 characters. Transfer input occupied 6,294–6,348 bytes.

The initial active comment export recorded exactly one media and one comment operation per baseline on each binary. In the two editors on both versions, each 3R repair trace kept API and media counts at one through A, B, two reopens, C and unchanged refresh. Explicit refresh may run separate metadata/comment reads. It never redownloaded the movie or repeated SponsorBlock. Counts here are operation counts for replayed comment extraction, separate from internal continuation-page reads.

The interruption fixture held media object 3 after two completed objects. Cancellation used the queue's active cancellation API. The kill case compared the child PID to the currently tracked yt-dlp process before terminating that child's tree. Each retained the prior attempt, including `.part`, `.ytdl` and kept fragments. The new transfer requested B from the first object with no A reuse. Each completed publication was reopened twice, comparing the file digest, timestamp, History and archive counts. These are service recreations inside one test process. The child kill was real. The separate 3R and 3Q.3 crash regressions use their own process hosts. A hard exit of the Windows app mid-segment was outside this fixture.

The six explicit 404 skips per binary each published a 75-frame partial with `Transfer.PotentiallyIncomplete`, one partial History row and no archive record. All strict 404 and cut-body cases failed without success. Explicit skip could not turn a cut body or conflicting range identity into a publication. The fixture faults DASH video segments 1, 2 and 4. Audio was independently selected and tested for a compatible switch. Missing audio-only segments and multi-period audio are outside the measured fault set.

## Final Release gate

All 27 final TRX reports used the same two DLLs. SHA-256 matched again after all runs. **539/539 passed, zero failed, zero skipped**. The first 366 reproduce the complete prior matrix. There was no final rerun. The previously failing permissive 3N.2 cancellation case passed in the full .12 direct group. Both original cancellation variants passed on each executable.

The `coverage` command checks equality of the complete sets of (TRX testId, parameterized testName) within the corresponding runtime group. It rejects duplicates and requires exactly 366 distinct tuples including the runtime. The historical failure is included in the comparison. The retained `qa/coverage.json` contains all IDs, names, versions and both outcomes. SHA-256 `f30b93668137b26a8b6967d6213b647dc9a587ddec05d4d1878808ffa1ca2b67`. Each fingerprint below is the first 16 hex digits of SHA-256 of the sorted JSON identity pairs. The same group on both binaries has the same IDs. Shared filters are counted once.

| 3R.1 filter | .06 | .12 | Shared | Identity fingerprint |
|---|---:|---:|---:|---|
| windows | 20 | 20 | | `8fbb317722ac3196` |
| refresh | 9 | 9 | | `0b88a9c6eb16b050` |
| direct | 20 | 20 | | `80138e8fed72f60e` |
| transfer | 10 | 10 | | `97f021639b301fea` |
| queue | | | 101 | `f04922c99ac34703` |
| policy | | | 137 | `9acb09eadc16c29f` |
| source | | 8 | | `6661ee7a3691b4ed` |
| comments | 2 | | | `b01b481697b4a285` |
| Total | 61 | 67 | 238 | 366 |

| Additional filter | .06 | .12 | Shared |
|---|---:|---:|---:|
| views, both editors | 14 | 14 | |
| ranges | 11 | 11 | |
| media | 14 | 14 | |
| lost | 24 | 24 | |
| abort | 4 | 4 | |
| handoff | | | 9 |
| sponsors | 11 | 11 | |
| frags, real 3C and 3F | 4 | 4 | |
| Total | 82 | 82 | 9 |

The additional 173 cases comprise 134 new queue scenarios, 9 private-channel and parser controls and 30 targeted service and transport regressions. Independent verification found zero errors in 134 profiles. First attempts ended in 50 Completed, 68 Failed, 4 Cancelled and 12 Partial. After the twelve explicit retry cases, final states were 62 Completed, 60 Failed and 12 Partial. Forty-eight completed jobs had one archive confirmation each. The 60 intentional failures are successful tests of refusal to publish. The verifier checked the sole published artifact, decoded references, timing, wire order, state and the two reopens. Its `matrix/references-05f2a8db56ed497d9befaf668edc2c05/verified.json` SHA-256 is `372b8e79a9c4c5aeb3e6d20ed4080213b980d397f45fff29a06f5f25f4953858`. A scan of 802 generated profile logs found none of the tested raw JSON markers (fragment list, fragment base URL, HTTP headers or requested formats). This is a bounded check of the fixture profiles. No user downloads were scanned.

The unchanged option progress check and whitespace checks passed. The two untracked files and all 81 synthetic 3F.5 markers were retained and rechecked. Before work, summed checkout, app bin and test bin lengths were 3,458,133,404, 1,232,509,055 and 990,880,391 bytes. After qualification and before the final report commit they were 3,458,559,061, 1,232,531,483 and 990,937,859. The two bin totals are included in the checkout. External evidence occupied 384,943,849 bytes after removing 248 byte-identical setup duplicates from two failed generator attempts. Paths, SHA-256 against retained inputs and exclusive access were checked first. Free C volume space was 509.603 GiB before and 488.078 GiB at the final sample. This system-wide change cannot be attributed to the test files. No build tree was broadly removed. No binaries, raw logs, TRX, dumps or media were added to Git.

The editor runs used ModernFormsTestHost with the actual application controls and local processes. Manual desktop, external media, live capture, device, stress, full solution, package, hotfix and release tests were **NOT EXECUTED**.

## Reproduction on Windows

Use an empty external evidence root. Set `$tools` to the verified tool tree, `$prior` to the retained 3R.1 qualification root containing TRX and references, and `$previous` to the synthetic 3R source and page root. The [3R](STAGE-3R-QUALIFICATION.md) and [3R.1](STAGE-3R1-QUALIFICATION.md) commands recreate the input fixtures. An exact historical TRX comparison requires the historical reports. Keep both origins running in separate PowerShell sessions with the same environment. Wait for `address` and `origin.txt`. Run the CLI characterization before queue tests. The optional probe requires the supplied file. The servers have finite lifetimes. Start the preset origin immediately before the direct tests when running groups sequentially.

```powershell
$root = Join-Path $env:TEMP ("MTD-3R2-" + [guid]::NewGuid().ToString("N"))
$qa = New-Item -ItemType Directory -Path "$root/qa" -Force
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
$env:MTD_STAGE3D_OLD = "$tools/2026.12.06/yt-dlp.exe"
$env:MTD_STAGE3D_NEW = "$tools/2026.12.12/yt-dlp.exe"
$env:MTD_STAGE3A_FFMPEG = "$tools/ffmpeg/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$tools/ffmpeg/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$tools/deno/deno.exe"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3Q_SOURCE = "$previous/source"
$env:MTD_STAGE3O_PAGES = "$previous/source/pages"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_3R1 = "$prior/references"
$env:MTD_3R2 = "$root/matrix"
Get-FileHash $env:MTD_STAGE3D_OLD,$env:MTD_STAGE3D_NEW,$env:MTD_STAGE3A_FFMPEG,$env:MTD_STAGE3A_FFPROBE
dotnet --version
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
py -3.10 "$HOME/Downloads/MTD-3R2-SegmentProbe.py" --ffmpeg $env:MTD_STAGE3A_FFMPEG --output "$root/probe"
py -3.10 ./scripts/Qualify-SegmentContinuity.py create $env:MTD_3R2
# Separate sessions
# py -3.10 ./scripts/Qualify-SegmentContinuity.py serve $env:MTD_3R2
# py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve
py -3.10 ./scripts/Qualify-SegmentContinuity.py cli $env:MTD_3R2
py -3.10 ./scripts/Qualify-SegmentContinuity.py tracks $env:MTD_3R2

function Invoke-SegmentQualification([string]$name, [string]$filter) {
    $env:MTD_STAGE3A_YTDLP = if ($name.EndsWith("12")) { $env:MTD_STAGE3D_NEW } else { $env:MTD_STAGE3D_OLD }
    $env:MTD_STAGE3J_EVIDENCE = "$qa/${name}Profiles"
    $env:MTD_STAGE3D_RECOVERY = "$qa/${name}Evidence"
    $env:MTD_STAGE3F_EVIDENCE = "$qa/${name}Fragments"
    $env:MTD_STAGE3C_TRANSFER_EVIDENCE = "$qa/${name}Transfer"
    $env:MTD_STAGE3O_PAGES = if ($name -eq "comments06") { "$previous/pages" } else { "$previous/source/pages" }
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $qa *> "$qa/$name.log"
    if ($LASTEXITCODE) { Write-Warning "Inspect $name.log and $name.trx" }
}
foreach ($v in "06","12") {
    $exe = if ($v -eq "06") { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    py -3.10 ./scripts/Qualify-HttpContinuity.py compare $exe $env:MTD_3R1 "$qa/clifinal$v"
    Invoke-SegmentQualification "direct$v" 'Fixture=Stage3N2Input|Fixture=Stage3N2Analysis|Fixture=Stage3N2Controls|Fixture=Stage3N2Rejection|Fixture=Stage3N2Service'
    Invoke-SegmentQualification "windows$v" 'Fixture=Stage3R1Recovery|Fixture=Stage3R1Extractor'
    Invoke-SegmentQualification "refresh$v" 'Fixture=Stage3RFaults|Fixture=Stage3RRecovery|Fixture=Stage3RControls|Fixture=Stage3RBaseline'
    Invoke-SegmentQualification "transfer$v" 'Fixture=Stage3DRecovery|Fixture=Stage3EHttp|FullyQualifiedName~Stage3CTransfer_ValidatesUnitsDelaysAndLegacyOwnership'
    Invoke-SegmentQualification "views$v" 'Fixture=Stage3R2Views'
    Invoke-SegmentQualification "ranges$v" 'Fixture=Stage3R2Range'
    Invoke-SegmentQualification "media$v" 'Fixture=Stage3R2Media'
    Invoke-SegmentQualification "lost$v" 'Fixture=Stage3R2Missing'
    Invoke-SegmentQualification "abort$v" 'Fixture=Stage3R2Interrupt'
    Invoke-SegmentQualification "sponsors$v" 'FullyQualifiedName~DefaultServiceThroughEditor|FullyQualifiedName~ModernDefaultServer&DisplayName~RemoveA|FullyQualifiedName~ClassicDefaultServer&DisplayName~Force|FullyQualifiedName~ModernDefaultServer&DisplayName~Html'
    Invoke-SegmentQualification "frags$v" 'Fixture=Stage3FFragments|FullyQualifiedName~Stage3CTransfer_Real'
}
Invoke-SegmentQualification "queue" 'Fixture=Stage3F5|FullyQualifiedName~DownloadArchiveTests|FullyQualifiedName~DownloadArtifactPublisherTests|FullyQualifiedName~HistoryRecoveryTests|FullyQualifiedName~QueueRecoveryTests|FullyQualifiedName~QueueProcessorTests|FullyQualifiedName~QueueBatchTests|FullyQualifiedName~FakeToolMarkerPublicationTests|FullyQualifiedName~DownloadTransferTelemetryTests'
Invoke-SegmentQualification "policy" 'Fixture=Stage3N2Policy|Fixture=Stage3RPolicy|Fixture=Stage3RUI|Fixture=Stage3R1Policy|FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~Stage3DExpertTests'
Invoke-SegmentQualification "comments06" 'Fixture=Stage3OReplay'
Invoke-SegmentQualification "source12" 'Fixture=Stage3Q3Recovery'
Invoke-SegmentQualification "handoff" 'Fixture=Stage3R2Policy'
py -3.10 ./scripts/Qualify-SegmentContinuity.py verify $env:MTD_3R2 $qa
py -3.10 ./scripts/Qualify-SegmentContinuity.py coverage $qa $prior
New-Item -ItemType File -Path "$env:MTD_3R2/stop","$env:MTD_STAGE3N_SERVER/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
git diff --check 6d0d958 HEAD
```

The entry controls use the test-only revision `f251d75` with the original application. Filter with `FullyQualifiedName~SegmentedEditor&DisplayName~switch|FullyQualifiedName~SegmentedRanges&DisplayName~full|FullyQualifiedName~SegmentedMedia&DisplayName~duplicate` and `FullyQualifiedName~DefaultServiceThroughEditor&DisplayName~4&DisplayName!~14` for the native service control. The original CLI set ran in `lab` with 59 cases per version. The final generator replaces the initial placeholder single-file ranges with real initialization and media offsets and includes three preassembled edits. `extra` reran these inputs and the two-period control in `matrix` before the final queue runs. Current `cli` includes the revised cases directly.
