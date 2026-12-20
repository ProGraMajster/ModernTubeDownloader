# Windows 3R · Qualification of an approved JSON replacement

## Provenance and isolation

Work began on `work/1.5.0` at `46ae66c1677de72a8dd89319e94ecad161797737` with [3Q.3](STAGE-3Q3-QUALIFICATION.md) code `e374ff0`. The untracked AGENTS.md and 1.4.1 publication report were preserved. Master and the peeled v1.4.1 remained at `adb46a5961c69d270e4ed872e0a6cd383981b493`. No second checkout, reset, release, version change, remote write or shared cleanup. The Windows build used .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1. The source and test profiles were synthetic. No public media, account, global proxy, TLS policy or personal data was used.

The baseline was captured before production edits and committed in `7451525`. Publication and recovery are in `9a10a56`. The two shells and translations are in `c4d4c8d868eccf82c21143281d3de8853692790b`. The initial Release build took 36.86 s with zero warnings and errors. The last test-only change is `ec99563794cfa2b452f0e3bab8139366a0f5e59c`. A new Release build then took 31.11 s with zero warnings and errors. The final Windows and test DLL SHA-256 digests were `01E3DDACD56506245FAABDF369F01CEEF4582CBC6F0DFEFD9E957367FDEF9EBA` and `D24EC370141415A2C1BB37A231D69C735AEB6252A6239B0B676F5138622BF319`.

| Verified input | SHA-256 |
|---|---|
| yt-dlp Windows x64 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| yt-dlp Windows x64 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| FFmpeg N-126435-gf93cd72dde-20260906 | `D2C44C04F7CA81A756B2C2F175D298E39A5CDE9EB64598DF63C8A83AF61FA21F` |
| FFprobe from that build | `F635649A2EE8AAD4B4B32CB5AC235CE62F540D68479F571E8181637A496C95E5` |

## Before production changes

The two real executor baselines (`baseline06`, `baseline12`) each passed 1/1. After changing the replay pages to B, retry of the complete publication kept the 1,466-byte JSON with SHA-256 `88c01505a24f0213b1c6100c9b1c0282eabcd02ee134b07f9a40171e6bf96f17`. Title Controlled, 25 entries, no new comment or media call, one History entry and one archive receipt. That test used a directly prepared job, so A differs from the later editor-generated document.

## Native comparison

`scripts/Qualify-JsonRefresh.py` used the reviewed Windows binaries, private working directories, fixed `clip.mp4` and `clip.info.json` names and a loopback Generic watch page. Configuration, plugins, remote components, cache and JS runtimes were disabled. Each binary produced the following 18 results. Every case made one 114-byte metadata GET, even the archive hit. Totals per binary were 18 metadata requests (2,052 body bytes) and 8 media requests (646,640 body bytes offered by the origin). The only expected nonzero exit was the interrupted transfer. Both matrices passed. Full before/after sizes and SHA-256 values, arguments and request offsets are in `cli06/native.json` and `cli12/native.json` outside Git.

| Native choice or fixture | Media result | Media GET body bytes per case | JSON |
|---|---|---:|---|
| Default, reset, or `-w` followed by reset | Old complete movie | 0 | Replaced |
| `-w`, `--no-overwrites`, or reset followed by `-w` | Old complete movie | 0 | Original |
| Force, its yes alias, or force followed by continue | New movie | 96,996 | Replaced |
| Reset with missing JSON | Old complete movie | 0 | Created |
| Reset with correct 32,332-byte part | Resumed at 32,332, new movie | 64,664 | Replaced |
| Reset with wrong 32,332-byte prefix | Resumed at 32,332, mixed bytes, exit 0 | 64,664 | Replaced |
| Reset with no-continue, or force with continue and a part | Restart at 0, new movie | 96,996 | Replaced |
| Reset, origin disconnects | Exit 1, 31,744 bytes in part | 32,332 | Replaced before failure |
| Reset and matching Generic archive entry | Old complete movie | 0 | Original |
| Reset with either post-overwrite setting | Old complete movie | 0 | Replaced |

There was no conversion in the last pair. See [3K](STAGE-3K-QUALIFICATION.md) for the separate private M4A behavior. The [parser and normalizer review](STAGE-3R-REPORT.md#what-the-native-option-does) explains why passing reset after the mandatory guard would be unsafe.

| Native sample | SHA-256 |
|---|---|
| Old complete media, 402,974 bytes | `c6b25f2d9f58e762bbe1d423844bcceab81be0f8b66d6a706ac9f7e6a8a634b2` |
| New complete media, 96,996 bytes | `6a4200e39444befec3f17c7599da0da004870f79a9b0db09a30f4b68eb5ce603` |
| Mixed media, 96,996 bytes | `72542acfd7b8387f1777a76334f150fc1662c1af512845f66ac05609feab6bd5` |
| Old info JSON, 28 bytes | `0b759a85e66da6f5c23722b04048a948b21146dd5d420231d044cf5b183ee350` |
| Reset info JSON, .06, 1,553 bytes | `5e85f3aa5b11475946c6d0919335e143230e3569efb595c434bb6aac8d3db861` |
| Reset info JSON, .12, 1,553 bytes | `9514feda96ef9248b422b1ccb21d3d931c344f98cb14802e574c9d27e9704097` |

## Production controls and files

`finalControls06` and `finalControls12` used the ModernFormsNext test host, real Downloads controls, real queue/executor, publisher, provider extractor and media tools. The 3O transport injected local page dumps with a loopback-only origin. The 3Q service handler returned a controlled exact cut in Modern and invalid HTML for a 404 in Classic. Both builds produced the following identical JSON sequence under the original basename. The 3L reader detected the MTD schema on every observation.

| Phase | Title and discussion | Public JSON SHA-256 |
|---|---|---|
| A | Controlled discussion, TOP, 25 entries | `cddec1727600eb6354beafce6a71d3a49e702488a7078959594014414e72c6aa` |
| B, repair and two reopens | Discussion B, Top B, 25 entries | `490fcc28094f08bf177a6328033d693a50c2d48ccecff12442401b15e12fa123` |
| C and same response | Discussion C, Top C, 25 entries | `6f45d3967a66f5b7e5125151c0f629518b9f65917116facd52f0dae8b09c0944` |

After publishing a job configured through the editor, the test saved a matching Top preset and changed that saved preset to New with replies off. The job did not depend on resolving the preset again. Every subsequent comment invocation retained `youtube:comment_sort=top;max_comments=25,25,25,2,2` and the public projection retained reply links. Canceling B and repeating C preserved the last-write timestamp. Every check found exactly two output files, one completed History row with the original instant, one original archive job and the matching current JSON digest in queue, History and publication journal. Journal version 1 retained the initial digest, source binding, archive data and primary probe, with a new revision for each accepted change. The following journal digests are prefixes from the final Release's per-profile `refresh.json` records. Profile IDs and protected proofs vary by run.

| Shell / version | Journal A → B → C | Unchanged primary and state |
|---|---|---|
| Classic .06 | 79237df812 → 393b6d4655 → a28bf44860 | Full movie, SponsorCut.Kept404 |
| Classic .12 | d6ac5c1cd4 → eac6b254cb → 551831f487 | Full movie, SponsorCut.Kept404 |
| Modern .06 | 53d92e3848 → 4972f811d7 → 9ffef1398e | Exact cut, SponsorServer.Removed |
| Modern .12 | c9923f3196 → c7e7b68a0d → e11c14d5c7 | Exact cut, SponsorServer.Removed |

After shutdown an independent disk check compared all artifact records in queue, History and the journal with each other and the actual lengths and hashes in four controls and two recovery profiles. The archive had one original job ID and provider identity. All six intent directories were empty. The full movie retained the old media digest above. The 190,427-byte cut retained `d4c3a351eb6f27d302ae8f1522497f4a5d7f4a2dad18090f86614bdbf7fc4462`. No cut tolerance was changed.

### Counters per controls profile

| Phase | yt-dlp metadata / download invocations | Media requests / payload | Sponsor API | Interval encodes | Archive saves |
|---|---|---|---:|---:|---:|
| Original publication | 3 / 1 | 1 combined MP4 / 402,974 B | 1 | 0 Classic or 1 Modern | 1 |
| Cancel B, review B, review C, identical C | 4 / 0 | 0 / 0 B | 0 | 0 | 0 |
| Confirmations, receipt replay and reopens | 0 / 0 | 0 / 0 B | 0 | 0 | 0 |

Counts use the invocation boundary, the origin's GET/HEAD observer, the API handler and encode/archive checkpoints. Metadata was read by yt-dlp from local page dumps, with no metadata HTTP body transferred. No separate audio path was available or requested. These are fixture measurements, excluding runtime identity checks, file hashing and process startup overhead. They do not measure traffic to a public service.

## Failure, concurrency and recovery evidence

* **Same length, different ownership.** After preview, a second file with identical JSON bytes was rejected by identity. A different 1,376-byte payload and an in-place change under the original identity also failed. Replacing the movie by a byte-identical copy invalidated approval. After the verified original had been secured, the checkpoint observer created an unrelated file at the public path. Commit and recovery refused to replace it. The two retained foreign samples per build have SHA-256 `1c5e7245c86de1443e13a35d39b7d1b3e0da102f622804592d142fe8860bc675`. The test read the original from `.old` and the approved bytes from `.new`, observed the pending conflict, moved the competing sample aside and recovered the accepted JSON. Only the two public outputs remained.
* **Access and capacity.** An exclusive lock, a second hard link, an output-directory junction and an injected zero-space storage probe stopped publication. The test read the unchanged prior bytes, including at the junction target. No real volume was filled and no user ACL was edited.
* **Concurrent actions.** Two live previews shared one revision. After one committed, the other failed. A verified Organizer move of the refreshed set succeeded. Approval obtained before that move failed in the new location and after undo. Fresh verification and update succeeded after undo. Replay of published B through the ordinary repair service made no source call.
* **Source and permission.** Cancellation during a held read, synthetic process failure, invalid JSON, wrong identity, a modified journal, duplicate or orphan entries and an inconsistent empty list failed closed. A verified public zero produced an empty complete discussion while retaining local duration. New order with no replies used `max_comments=25,25,0,0,1`. The no-comments profile requested metadata only, then changed the pages again before confirmation. It published the previewed B and created no archive entry. The separate legacy-shaped persisted profile had no origin marker, seal or archive. Its old receipt replayed after reopen, refresh was refused and its original files and History survived.
* **Controls.** The EN, PL, DE and JA checks used both shell owners and text scales 100% and 150%. The host measured wrapped warnings, search feedback and decision buttons, verified a long Unicode name in a read-only field and checked cancellation. The resource validator checks complete keys and composite formatting. A separate inventory checked all 17 new entries in all 16 locales, the five diff placeholders and both argument spellings.
* **Process death.** Discarding an unapproved B preview and reopening kept A. A child was then terminated at each boundary in order, alternating B and C. Two distinct observer processes reopened each time. The eight cuts across both versions produced sixteen observations. Each process sequence preserved the movie, one original archive job, a single matching History receipt, current JSON digest and two output files, with no pending record after recovery.

| Last checkpoint | Durable state | Next start |
|---|---|---|
| JsonRefreshIntent | Verified new bytes, prior public file, protected intent | Secure old, install new and reconcile |
| JsonRefreshSecured | Old and new owned files, public name vacant | Install only into the still-free name |
| JsonRefreshRenamed | New public file, old backup, previous journal | Verify both, advance journal and references |
| JsonRefreshReferences | New journal and History, queue checkpoint outstanding | Accept the matching updated receipts and finish queue persistence |

Per process-death profile, original publication logged one download and two analyses. The discarded preview and four approved attempts added five metadata invocations. Neither reopen added a process invocation to the source trace. No additional origin media request, API call, interval encoding or archive save was observed. Recovery read the protected intent and existing files. It needed no live source.

## Reproduction

Use an empty external evidence root on Windows. The measured root was `%TEMP%\MTD-1.5.0-Stage3R-Q1`. Use the reviewed tools and retained synthetic 3L fixtures, 3P two-row export and 3Q.2 reader saved by 3Q.3. Keep the two page sets separate. Run the server line in its own PowerShell session with the same environment until its own stop file appears.

```powershell
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
$root = Join-Path $env:TEMP ("MTD-3R-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root
$tools = "$env:TEMP/MTD-1.5.0-Stage3F-20261215/tools"
$env:MTD_STAGE3D_OLD = "$tools/2026.12.06/yt-dlp.exe"
$env:MTD_STAGE3D_NEW = "$tools/2026.12.12/yt-dlp.exe"
$env:MTD_STAGE3A_FFMPEG = $env:MTD_STAGE3I_FFMPEG = "$tools/ffmpeg/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = $env:MTD_STAGE3I_FFPROBE = "$tools/ffmpeg/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$tools/deno/deno.exe"
$env:MTD_STAGE3J_REQUIRE = "1"
$env:MTD_STAGE3Q_SOURCE = "$root/source"
$env:MTD_STAGE3L_NATIVE = "$env:TEMP/MTD-1.5.0-Stage3L-20261217"
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_Q3_READER = "$env:TEMP/MTD-1.5.0-Stage3Q3-Q1/reader"
$env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$env:TEMP/MTD-1.5.0-Stage3P-Q1/final06Profiles/classic*/Moja*.txt").FullName
Get-FileHash $env:MTD_STAGE3D_OLD,$env:MTD_STAGE3D_NEW,$env:MTD_STAGE3A_FFMPEG,$env:MTD_STAGE3A_FFPROBE
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
py -3.10 ./scripts/Qualify-SponsorBlock.py create "$root/source"
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
# py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve

function Invoke-RefreshQualification($name, $filter) {
    $env:MTD_STAGE3A_YTDLP = if ($name.EndsWith("12")) { $env:MTD_STAGE3D_NEW } else { $env:MTD_STAGE3D_OLD }
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    $env:MTD_STAGE3O_PAGES = if ($name -match 'prior|^reg$') { "$root/pages" } else { "$root/source/pages" }
    dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
    if ($LASTEXITCODE) { throw $name }
}
foreach ($v in '06','12') {
    $exe = if ($v -eq "06") { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    & $exe --ignore-config --no-plugin-dirs --version
    py -3.10 ./scripts/Qualify-JsonRefresh.py $exe "$root/source" "$root/cli$v"
    Invoke-RefreshQualification "finalControls$v" 'Fixture=Stage3RControls|Fixture=Stage3RBaseline'
    Invoke-RefreshQualification "finalFaults$v" 'Fixture=Stage3RFaults|Fixture=Stage3RRecovery'
}
Invoke-RefreshQualification 'finalPrior06' 'Fixture=Stage3PReplay|Fixture=Stage3PImport|Fixture=Stage3OControls|Fixture=Stage3OReplay'
Invoke-RefreshQualification 'finalQ12' 'Fixture=Stage3Q3Recovery'
Invoke-RefreshQualification 'audio12' 'Fixture=Stage3K|Fixture=Stage3KFake|Fixture=Stage3KMedia|Fixture=Stage3KProcess'
Invoke-RefreshQualification 'finalRef' 'FullyQualifiedName~DownloadArchiveTests|FullyQualifiedName~DownloadArtifactPublisherTests|FullyQualifiedName~HistoryRecoveryTests|FullyQualifiedName~HistoryRelinkTests|FullyQualifiedName~OrganizerTests|FullyQualifiedName~OrganizerPathRegressionTests|FullyQualifiedName~OrganizerRecoveryBatchTests|FullyQualifiedName~WebRemoteSecurityTests|FullyQualifiedName~HistoryOutputFactsTests'
Invoke-RefreshQualification 'rUi' 'Fixture=Stage3RUI|Fixture=Stage3RPolicy|Fixture=Stage3Q3|Fixture=Stage3Q3UI|FullyQualifiedName~LocaleResourceTests|FullyQualifiedName~RemoteLocaleRegistryTests|FullyQualifiedName~SettingsOptionSearchTests'
Invoke-RefreshQualification 'reg' 'Fixture=Stage3I|Fixture=Stage3IMkv|Fixture=Stage3L|Fixture=Stage3LNative|Fixture=Stage3LUI|Fixture=Stage3F5|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3N1Verification|Fixture=Stage3N2Policy|FullyQualifiedName~RemotePresetsAndPriorityUseGuardedCanonicalStateAndLivePaging|FullyQualifiedName~NamedDownloadPresetTests|FullyQualifiedName~ExpertArgumentSecurityTests|Fixture=Stage3O|Fixture=Stage3P'
New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
```

To reproduce the earlier measurements, run `Fixture=Stage3RBaseline` on the characterization revision with each binary. The first Release used the controls and fault filters as `rControls06/12` and `rFaults06/12`, the prior filter as `prior06/12`, the reference filter as `references` and the 3Q.3 recovery filter as `recoveryQ06`. Each name has a separate TRX, log and fixture location.

## Release results and discrepancies

The final build was tested with the filters above. Durations include the test host, rounded to seconds. Runs overlapped. A unique case is the full TRX UnitTestResult testName with its parameter values, counted once across versions and filters.

| TRX | Passed / executed | Seconds | Coverage |
|---|---:|---:|---|
| finalControls06, finalControls12 | 3/3 + 3/3 | 142, 142 | Both shells, repair baseline |
| finalFaults06, finalFaults12 | 6/6 + 6/6 | 104, 104 | Ownership, Organizer, consent, old profile, four child deaths per binary |
| rUi | 69/69 | 58 | Review layout, search, locales, raw protection, 3Q.3 policy and UI with earlier reader |
| reg | 256/256 | 64 | 3I including MKV, 3L including native samples, 3F.5, 3N, 3O, 3P, Expert and Remote preset boundaries |
| finalRef | 104/104 | 81 | Publisher, archive, History, Organizer and Web Remote |
| audio12 | 14/14 | 240 | 3K policy, controls, synthetic failures, actual media and process death |
| finalQ12 | 8/8 | 195 | 3Q.3 recovery including original JSON repair |
| finalPrior06 | 11/11 | 279 | 3O and 3P controls, replay and import |

**Final Release at ec99563 — 480/480 executions, 468/468 unique cases, zero skipped and zero failed.** Of the 433 distinct names in the historical 3Q.3 result of 511/511, 252 ran again. This targeted selection omitted 181 historical names and added 216 other distinct names. The 511 executions remain historical. Across all 25 TRX files in this stage there were 677 executions, 676 passes, one earlier failure and no skips. All 468 distinct cases passed on the final build.

Earlier evidence is separate. Seven characterization and development TRX files contain 45/45 executions (36 unique). One earlier compilation failed because layout registration needed the content control. It produced no TRX. The first Release produced 151 passes and one failure in 152 executions (129 unique, no skips). In the .06 Organizer test two simultaneous reads raced while appending the fixture's operations.txt. The stack ended in Stage3OReplay.RunAsync. The correction serializes trace I/O only. Both real reads remain concurrent. Both fault suites and all unique cases from that first Release passed in the last build. No timeout, assertion, cut tolerance or skip was relaxed. Initial 3O and 3P replay passed on both versions. The final rerun of that shared filter used .06. Initial 3Q.3 recovery used .06 and the final run used .12. The two native matrices are additional CLI evidence, outside TRX totals.

## Scope of the result

Only `--no-force-overwrites` changed in the per-group comparison with `46ae66c`. It moved from pending to `managed-partial`. The updated ledger has 250 groups and 317 spellings, 180 integrated including 45 partial, 32 baseline, 21 pending and 17 unavailable. The generated registry check and Git whitespace checks passed.

No public-provider or signed-in run, native desktop UI Automation, manual monitor/DPI check, power loss, real disk exhaustion, cross-volume refresh, malicious same-account code or long load run was qualified. The 3L samples, earlier reader and 3P import source were reused read-only. The failure probes used controlled runner outcomes for malformed data, cancellation and network failure. The filesystem conflicts and child terminations used real Windows files and processes. The previous release evidence and shared outputs were retained.

### Retention

All 81 preserved 3F.5 synthetic queue marker hashes matched the existing manifest after the runs. The local fixture origin stopped through its own stop file. Logs, TRX, controlled responses and file receipts remain outside Git. The following are summed file lengths, measured before work and after testing, prior to the final documentation commit.

| Location | Before, bytes | After, bytes |
|---|---:|---:|
| Checkout including Git | 3,455,950,151 | 3,457,743,244 |
| Windows app bin, included above | 1,232,421,403 | 1,232,505,703 |
| Test bin, included above | 990,683,335 | 990,833,963 |
| Isolated 3R evidence | 0 | 53,602,631 |

Free space on C changed from 524.583 GiB to 520.907 GiB. This volume-wide observation does not measure storage attributable to the test run.
