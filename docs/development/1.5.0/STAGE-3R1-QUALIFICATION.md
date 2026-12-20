# Windows 3R.1 · Qualification of HTTP continuity

## Provenance

Windows x64, existing `work/1.5.0`, entry `230eddb717b59b2b08165a3453bdc80ba093ed5b`. Last Release code `ec99563794cfa2b452f0e3bab8139366a0f5e59c`. Both entry DLLs and the four executables below matched [3R](STAGE-3R-QUALIFICATION.md) by SHA-256. SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The entry repro is `426ca22`. The final application code is `3a41123b72a08ca99c7145b0f3baddfee5e9bcd7`. Release built in 35.39 s, zero warnings and errors.

| Input or output | SHA-256 |
|---|---|
| yt-dlp 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| yt-dlp 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| FFmpeg N-126435-gf93cd72dde-20260906 | `D2C44C04F7CA81A756B2C2F175D298E39A5CDE9EB64598DF63C8A83AF61FA21F` |
| FFprobe | `F635649A2EE8AAD4B4B32CB5AC235CE62F540D68479F571E8181637A496C95E5` |
| Final ModernTubeDownloader.dll | `07D454F6963F422B7317D8BB1479612B5603674C0B6EDE7807A8809D1F93950A` |
| Main matrix ModernTubeDownloader.Tests.dll | `14CD8C86CD889424274ECC685CB5DEEF176F64E0F3679E423BB00F71794E422C` |

The isolated evidence root was `%TEMP%\MTD-1.5.0-Stage3R1-Q1`. No application data from an existing user was opened. Player pages and an additional short clip came from retained synthetic 3R fixtures. No public media, real account, custom plugin, user config, global proxy change or executable patch was needed. A loopback server and local request replay supplied the media and extractor inputs. The UI evidence uses ModernFormsTestHost with the real controls, services and executable processes. These were automated interactions, without a manual desktop or device run.

## Independent byte references

[Qualify-HttpContinuity.py](../../../scripts/Qualify-HttpContinuity.py) generates two lossless H.264 / AAC MP4s, 160 × 96 YUV420p at 25 fps, four seconds with 440 Hz audio at 48 kHz. All 100 luma planes per reference were decoded and checked. FFprobe stream records and packet arrays including stream, position, size and PTS matched within each trio. Decoded PCM SHA-256 matched as well. N is the position of zero-based video packet 50 in the short file, **20,951 B**. The mixed control decodes through the transition after frame 49.

The extended pair inserts 10 MiB of unused bytes inside mdat at N and adjusts the mdat length and both stco tables. The randomized first YouTube range ends inside this gap. Every measured cut produced exactly the same bytes as the extended splice at N. All six controls were checked before the MTD comparison.

| Reference | Bytes | Frames at 40 / 216 | SHA-256 |
|---|---:|---:|---|
| A | 42,509 | 100 / 0 | `406ccdd88b8ba94f78a6ff3c99eee2d1614ad5ec7d860fdf4b272335ec7fbe4b` |
| B | 42,509 | 0 / 100 | `8ba5e54f1e81dfc8dcec572b1e945afdf58ee64f9766dc08ef7c701edbd716c1` |
| A[:N] + B[N:] | 42,509 | 50 / 50 | `438f3d08599a7d6eae6e5744df6f71485da036270bb667d976a731ffc68aeabb` |
| Wide A | 10,528,269 | 100 / 0 | `82f5fd981dfabf98158e738922a15d48e2f1cc0e8606712764e90f98238ab882` |
| Wide B | 10,528,269 | 0 / 100 | `c8344d57204b17edeb33ca09bcd524774d8be3d07a5afe2478f89f554d7af7e0` |
| Wide mix | 10,528,269 | 50 / 50 | `9518c06794f20047213301cdacae6365cedd0ca8551e26d80774f117d12b98c5` |

## Standalone CLI, one process per case

Each Windows executable ran all 11 cases with `--no-overwrites` and its own working directories. Only the last four cases preseeded a part. Each made one additional 74-byte HTML GET. Counts below describe media bodies offered by the origin. A rejected body need not be consumed. No CLI media request sent If-Range. The default fixture buffer was pinned to N with resizing off except for the normal-buffer and chunk cases. Normal single-object controls used zero chunk size. Except where noted, HTTP retries were one. These processes do not write MTD History or Download Archive.

| Condition | Media requests and offered bytes | Exit and actual file |
|---|---|---|
| A → A, Continue | 200 A 20,951 then 206 A from N, 21,558 | 0, A |
| A → B, Continue | 200 A 20,951 then 206 B from N, 21,558 | 0, 50/50 mix |
| A → B, no Continue | Same 2 requests | 0, 50/50 mix |
| No Continue, normal buffer | 200 A 20,951 then 206 B from 15,360, 27,149 | 0, 37/63 mix |
| No Continue, zero retries | 200 A 20,951 then disconnect | 1, only 20,951 B in the part |
| Range ignored | 200 A 20,951 then full 200 B 42,509 | 0, B |
| Chunk N, zero retries, no Continue | Three 206 responses. Dec 6 sent 20,247 + 20,371 + 1,891. Dec 12 sent 20,377 + 20,481 + 1,651 | 0, 49/51 mix on both |
| Valid existing A prefix | 206 A from N, 21,558 | 0, A |
| Foreign A prefix | 206 B from N, 21,558 | 0, 50/50 mix |
| Overlong A plus 32 zeros | Range from 42,541 twice, both 416 and empty | 1, overlong part retained |
| Same overlong part, second Range ignored | 416 then 200 B offering 42,509 | 0, old 42,541-byte A plus zeros promoted |

The CLI runner compared each actual splice against A and B at the observed offset. The normal-buffer SHA-256 was `aaab513d89f529f6687c223d0a7e68e541b2161df79c635493f421d050ee76b6`, the chunk mix was `eb2cbc4a167d3af1e095f901a15b6c61da8b962dbb6271bf0cf5fd82200e543b` and the overlong file was `cf4e6f572aeb7405320cbd90d36e5019b699ebee7ea3876099810f7447f438cf`. Both CLI matrices passed their characterization assertions, including the unsafe results. Each sent 388,172 B of media. See `clifinal06/native.json` and `clifinal12/native.json` for actual PIDs, arguments and per-case exchanges. The first 416 pilot disproved the assumption that a nearby length alone always leads to success. The separate second-200 control explains the difference.

## Application defect before the fix

The unchanged Release first passed 10 existing tests per runtime (`entry06`, `entry12`). Rebuilding with the new test alone exposed the following failures in `before06` and `before12`. All four runs used a fresh job, analysis followed by one native download invocation, two media GETs in that invocation, two 206 responses with different strong ETags and no If-Range. The second offset equalled the size of the first response. The entry test explicitly failed on the published file's full bytes.

| Runtime | Editor | A bytes + B bytes | Result | Successful History / archive |
|---|---|---:|---|---|
| Dec 6 | Classic default | 10,477,552 + 50,717 | Wide mix | 1 / 0 |
| Dec 6 | Modern explicit | 10,240,831 + 287,438 | Wide mix | 1 / 1 |
| Dec 12 | Classic default | 10,091,966 + 436,303 | Wide mix | 1 / 0 |
| Dec 12 | Modern explicit | 10,218,495 + 309,774 | Wide mix | 1 / 1 |

A discarded pilot (`try006`) passed two ordinary wide cases but failed the cap case. The first range requested bytes 0–1,094,510,310,205,462, the origin returned only 20,951 bytes of A in a 206 and the downloader appended 10,507,318 bytes of B in another 206. The same wide mix reached History. This option-only approach was removed. A separate prototype checked the stdin route against a 403 and a full 200. Early harness iterations corrected the HTML source dimensions, search navigation in Advanced and the assertion against a transient field on reload. The restored choice is read from the persisted snapshot.

## Queue after the fix

Both native executables were exercised in each row. Default means no visit to Advanced. Explicit means Continue selected and Skip Existing enabled in the real Advanced editor. In both shells the HTTP chunk, HTTP retry and fragment retry fields were disabled. No forbidden value was injected. The stored typed Continue choice survived restart. The native operation still received no continuation, zero retries and zero HTTP chunk size. For YouTube, the private resolution and transfer are separate invocations. The test verifies the pipe data has no inherited chunk size. See the [implementation report](STAGE-3R1-REPORT.md) for the branch and security boundaries.

| Native route, per runtime | Request sequence and media bytes | Final bytes | Successful History / archive |
|---|---|---|---|
| Generic page, Classic and Modern, default and explicit | Four 112-byte page GETs. Invocation 1 analyzed, 2 downloaded, 3 rechecked and 4 downloaded. Media 200 A cut at 20,951 then 200 B 42,509. Two different attempt paths | B, old 15,360 B unchanged | 1 / 0 default, 1 / 1 explicit |
| YouTube replay, Classic and Modern, default and explicit | Three yt-dlp invocations including analysis and fresh resolution. One media GET in call 3, 200 A 10,528,269 without Range | Wide A | 1 / 0 default, 1 / 1 explicit |
| YouTube replay, Classic default with cap for Range | Same single ordinary 200. No range for the cap to split | Wide A | 1 / 0 |
| YouTube replay, Classic default and Modern explicit, interrupted | Calls 3 and 6 transferred media. 200 A cut at 20,951 then a fresh 200 B 10,528,269. Two different attempt paths | Wide B, old 15,360 B unchanged | 1 / 0 default, 1 / 1 explicit |

The retry tests saved the paused queue, opened it, ran the original entry to failure or cancellation, closed the services, opened again and retried the same job session. No completed MP4, History entry or archive row existed at the interruption. The assertions compare the entire retained prefix against A and the final output against a separately generated reference. A second check compared all 40 published MP4s on disk with their expected references. After each completion two more service openings preserved the single path, last write time, bytes, queue status, History and archive counts with no further media request. These are service restarts over persisted state. The separate 3R and 3Q.3 regression tests also exercise child process death.

### Managed 3E.1

Each synthetic job used the supported direct media contract from [transfer integrity](YTDLP-TRANSFER-INTEGRITY.md). It was admitted through preparation and the durable queue, outside the Generic Original editor shortcut. HTTP was performed by `VerifiedHttpTransfer` using .NET. Zero yt-dlp media processes were observed. Both runtime profiles ran these cases. No archive option is admitted on this path. Each success recorded exactly one History row and no archive entry.

The first response offered 20,951 A bytes of a declared 42,509. The adapter retained all 20,951. The conditional request was `Range: bytes=20951-` with `If-Range: "A"`. A changed validator resulted in a full response in accordance with [RFC 9110 §13.1.5](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.5). The deliberately inconsistent responses below are separate negative controls.

| Condition | Subsequent GETs and body bytes offered | Total offered | Result |
|---|---|---:|---|
| Exact strong validator and prefix | Conditional 206 A 21,558 | 42,509 | A, confirmed piece promoted. Saved 20,951 bytes on retry, 49.29% of a fresh body |
| Changed strong validator | Conditional 200 B 42,509 | 63,460 | B in a new generation |
| Weak or missing initial tag | Unconditional 200 B 42,509 | 63,460 | B, no Range |
| Prefix replaced with B after close | Unconditional 200 B 42,509 | 63,460 | B, hash mismatch prevented a Range even though the substitute prefix happened to match B |
| Cancel while response is open | Conditional 200 B 42,509 after explicit retry | 63,460 | B, no success at cancellation |
| Invalid 206 starting at 20,950 under old tag | Reject 21,559 offered bytes, then unconditional 200 B 42,509 | 85,019 | B |
| 206 reporting changed ETag | Reject 21,558 offered bytes, then unconditional 200 B 42,509 | 85,018 | B |
| Unexpected 416 with unchanged total | Empty 416 then unconditional 200 B 42,509 | 63,460 | B |

Every non-append route preserved the pre-retry piece unchanged. The byte counts are response bodies offered, excluding request headers, TLS and local replay pages. They do not measure transport overhead or discarded bytes actually read by the client.

## Test accounting

| Release evidence outside Git | Result | Duration |
|---|---|---|
| `entry06/12`, existing 3D.0, 3E.1 and transfer policy before changes | 10/10 each | 32 s each |
| `before06/12`, application repro | 2 expected failures each | Four mixed publications |
| `windows06/12`, final 3R.1 | 20/20 each | 6 m 53 s, 6 m 52 s |
| `transfer06/12`, final 3D.0, 3E.1 and transfer policy | 10/10 each | 50 s each |
| `refresh06/12`, 3R controls, baseline, faults, recovery | 9/9 each | 4 m 8 s each |
| `direct06/12`, 3N.2 | 20/20 and 19/20 on the first run | 4 m 34 s, 4 m 21 s |
| `directCancel12`, same cancellation scenarios without edits | 2/2 | 32 s |
| `policy`, 3N.2, 3R, 3R.1, UI and Expert argument guards | 137/137 | 22 s |
| `queue`, 3F.5, queue, archive, journal, History, markers and telemetry | 101/101 | 6 s |
| `comments06`, 3O replay with the updated fixture runner | 2/2 | 1 m 9 s |
| `source12`, 3Q.3 recovery including retained source and publication | 8/8 | 3 m 4 s |
| `recheck06/12`, synchronized 3N.2 cancellation test | 2/2 each | 31 s each |

The first full regression matrix passed 365 of 366 case/runtime combinations. Nothing was skipped. In `direct12`, `OriginalWithoutArchiveKeepsIdentityAcrossRetry(true)` failed a boolean assertion after the second request. The persisted state was Cancelled, one attempt, no publication. The Release trace does not identify the exact assertion line. The unchanged isolated pair passed. Inspection confirmed a race in the test. `QueueProcessor` sets Cancelled before the final save and admission release. `DownloadQueueService.Retry` can legitimately return false during this interval.

Test-only commit `7a88ce06c31ec70543ca5ccf8e4cde5a9faa1d2d` waits for the read-only queue preview to stop reporting Active, requires eligibility and still calls Retry exactly once. No production change, timeout increase or extra retry. A Release test-only build took 12.38 s with zero warnings and errors. Test DLL SHA-256 `FDA2833CBFE42FB208CED9B71F77FDB4551774F548FEA538BF6BD61AACB7DE95`. The app DLL digest stayed unchanged. Both affected cases passed on each executable. All 366 combinations have passing evidence across these runs. Only the affected tests were rerun after the synchronization change.

## Reproduction on Windows

Use an empty external root, the verified tools, existing restored packages and the synthetic 3R source and page directories. To recreate missing inputs, run the two fixture creation commands in [3R](STAGE-3R-QUALIFICATION.md) in a fresh directory and point `$previous` there. Run the server line in its own PowerShell session with the same environment. Wait for `origin.txt` before running 3N.2. Use the existing Release DLLs for entry comparisons. The two failing pre-fix cases are reproducible by building the test-only revision `426ca22` with the extractor filter. The commands below target the fixed revision.

```powershell
$root = Join-Path $env:TEMP ("MTD-3R1-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root
$previous = "$env:TEMP/MTD-1.5.0-Stage3R-Q1"
$tools = "$env:TEMP/MTD-1.5.0-Stage3F-20261215/tools"
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
$env:MTD_STAGE3D_OLD = "$tools/2026.12.06/yt-dlp.exe"
$env:MTD_STAGE3D_NEW = "$tools/2026.12.12/yt-dlp.exe"
$env:MTD_STAGE3A_FFMPEG = "$tools/ffmpeg/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$tools/ffmpeg/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$tools/deno/deno.exe"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3Q_SOURCE = "$previous/source"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_3R1 = "$root/references"
Get-FileHash $env:MTD_STAGE3D_OLD,$env:MTD_STAGE3D_NEW,$env:MTD_STAGE3A_FFMPEG,$env:MTD_STAGE3A_FFPROBE
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
py -3.10 ./scripts/Qualify-HttpContinuity.py create $env:MTD_3R1
# py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve

function Invoke-ContinuityQualification($name, $filter) {
    $env:MTD_STAGE3A_YTDLP = if ($name.EndsWith("12")) { $env:MTD_STAGE3D_NEW } else { $env:MTD_STAGE3D_OLD }
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    $env:MTD_STAGE3D_RECOVERY = "$root/${name}Evidence"
    $env:MTD_STAGE3O_PAGES = if ($name -eq "comments06") { "$previous/pages" } else { "$previous/source/pages" }
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-build --no-restore --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root *> "$root/$name.log"
    if ($LASTEXITCODE) { throw "Inspect $root/$name.log" }
}
foreach ($v in "06","12") {
    $exe = if ($v -eq "06") { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    py -3.10 ./scripts/Qualify-HttpContinuity.py compare $exe $env:MTD_3R1 "$root/clifinal$v"
    Invoke-ContinuityQualification "windows$v" 'Fixture=Stage3R1Recovery|Fixture=Stage3R1Extractor'
    Invoke-ContinuityQualification "transfer$v" 'Fixture=Stage3DRecovery|Fixture=Stage3EHttp|FullyQualifiedName~Stage3CTransfer_ValidatesUnitsDelaysAndLegacyOwnership'
    Invoke-ContinuityQualification "refresh$v" 'Fixture=Stage3RFaults|Fixture=Stage3RRecovery|Fixture=Stage3RControls|Fixture=Stage3RBaseline'
    Invoke-ContinuityQualification "direct$v" 'Fixture=Stage3N2Input|Fixture=Stage3N2Analysis|Fixture=Stage3N2Controls|Fixture=Stage3N2Rejection|Fixture=Stage3N2Service'
}
Invoke-ContinuityQualification "policy" 'Fixture=Stage3N2Policy|Fixture=Stage3RPolicy|Fixture=Stage3RUI|Fixture=Stage3R1Policy|FullyQualifiedName~ExpertArgumentSecurityTests|FullyQualifiedName~Stage3DExpertTests'
Invoke-ContinuityQualification "queue" 'Fixture=Stage3F5|FullyQualifiedName~DownloadArchiveTests|FullyQualifiedName~DownloadArtifactPublisherTests|FullyQualifiedName~HistoryRecoveryTests|FullyQualifiedName~QueueRecoveryTests|FullyQualifiedName~QueueProcessorTests|FullyQualifiedName~QueueBatchTests|FullyQualifiedName~FakeToolMarkerPublicationTests|FullyQualifiedName~DownloadTransferTelemetryTests'
Invoke-ContinuityQualification "source12" 'Fixture=Stage3Q3Recovery'
Invoke-ContinuityQualification "comments06" 'Fixture=Stage3OReplay'
# Test-only synchronization recheck used --no-dependencies on the build and this filter
# Invoke-ContinuityQualification "recheck12" 'FullyQualifiedName~OriginalWithoutArchiveKeepsIdentityAcrossRetry'
New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
git diff --check 230eddb HEAD
```

The check script and whitespace checks passed. The ledger remains unchanged. The retained per-profile evidence includes `call-*.json` for pre-fixture yt-dlp arguments, `origin.jsonl` for media exchanges and `result.json` for logical process number, body sizes, validators, final SHA-256 and row counts. Call zero identifies the managed adapter. The test runner adds only local replay, proxy and isolation arguments. Only the listed targeted filters ran. The full suite and endurance tests were outside scope.

## Preservation

Master and the peeled v1.4.1 hotfix base remain `adb46a5961c69d270e4ed872e0a6cd383981b493`. The existing untracked AGENTS.md and 1.4.1 publication report, prior evidence and all 81 verified 3F.5 markers were preserved. No new checkout or remote writes. No change to Android, dependencies or version.

Logical byte snapshots before work and after tests, before the final documentation commit, were 3,457,836,734 → 3,458,084,909 for the repository including Git, 1,232,505,703 → 1,232,509,055 for app bin and 990,833,963 → 990,880,391 for test bin. The new external evidence measured 374,177,529 bytes after cleanup. C: free space was 512.876 → 511.137 GiB across the session. Only 177 verified, unused pilot output copies with matching SHA-256 in the regular test output were removed, 481,343,059 logical bytes. Free space changed by 481,574,912 bytes during that operation. Volume deltas include concurrent activity. Unique pilot files and the comparison manifest remain outside Git.
