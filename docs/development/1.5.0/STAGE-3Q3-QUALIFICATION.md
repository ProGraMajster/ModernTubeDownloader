# Windows 3Q.3 · Qualification of default-service processing

## Scope and provenance

Work started on work/1.5.0 at ee944581972eadde2376ce426fb2702a0295cbc2. The history includes 7da1b13, ed89bce and the qualified 3Q.2 code 823f909. The Release under test is e374ff0241abeda998cf760d48ffd5336327a57a. The SDK was 11.0.101, C# 15, with ModernFormsNext 1.12.1. The final targeted build took 32.50 s with zero warnings and errors. The test runs reused these binaries with no rebuild.

| Artifact | SHA-256 |
|---|---|
| Windows application DLL, module 7e84a60e-891b-42be-b470-9eca26cb197d | `9ECE48DA1BC6BC15E83A8CA214647FB4F79A5030EA905EA6B27A369B8EDD7852` |
| Tests DLL | `75EE753C4E66EE759D5D38120E3A26777BD293A7837977E235F747611CC7CFA0` |
| Windows x64 yt-dlp 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` |
| Windows x64 yt-dlp 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` |
| FFmpeg N-126435-gf93cd72dde-20260906 | `D2C44C04F7CA81A756B2C2F175D298E39A5CDE9EB64598DF63C8A83AF61FA21F` |
| FFprobe from the same package | `F635649A2EE8AAD4B4B32CB5AC235CE62F540D68479F571E8181637A496C95E5` |

All media was synthetic. Tests used fresh external profiles, saved extractor responses, loopback and test-only handlers. No production service, user download, machine-wide proxy, trust or DNS change was required. The Windows application and upstream binaries used their normal processing code. See the [design and upstream references](STAGE-3Q3-REPORT.md#why-the-native-warning-stays).

## Baseline and native diagnosis

Before changing production code the old capture path accepted native Remove plus positive ForceKeyframes without a separate re-encoding grant. The baseline also distinguished the schema 13 saved profile grant. A first characterization used incomplete metadata and was corrected to provide a usable selector. The corrected entry2 run passed 6/6. The current policy test requires rejection of that unapproved new job. Native sequencing experiments below ran only against the approved 24 s, 25 fps H.264 + AAC MP4. Re-measuring the prior actual editor publications with Measure-DefaultSponsorBlock.py in separate evidence directories returned exit 1 for **both** versions.

### Direct CLI trials

Each row ran twice per binary, once for A [4, 8) and once for B [14, 18). All 20 yt-dlp exit codes were zero. Off and on here refer to keyframe forcing. The two conflicting orders were CLI experiments only. The Windows editor offers one choice.

| Switch order | Extra encodes | Frames A / B | Failed pairs A | Failed pairs B |
|---|---:|---:|---:|---:|
| omitted | 0 | 502 / 502 | 16/60 | 6/60 |
| --no-force-keyframes-at-cuts | 0 | 502 / 502 | 16/60 | 6/60 |
| --force-keyframes-at-cuts | 1 | 502 / 502 | 16/60 | 6/60 |
| on then off | 0 | 502 / 502 | 16/60 | 6/60 |
| off then on | 1 | 502 / 502 | 16/60 | 6/60 |

The last switch controls the intermediate. The two ModifyChapters sources have identical blob d82685ed850faabadb943892034c55f5ecdd6657. Test-only forwarding executables recorded command lines and saved the concat file and any intermediate before cleanup. Selected arguments in execution order, with paths omitted, were

```text
-map 0 -dn -ignore_unknown -c:s mov_text -force_key_frames 4.000000,8.000000 -movflags +faststart
-f concat -safe 0 -i <list> -map 0 -dn -ignore_unknown -c copy -c:s mov_text -movflags +faststart
```

B uses 14.000000,18.000000. The first command occurs only for effective on. The list reads the same input twice, with outpoint 4.000000 then inpoint 8.000000 for A, or outpoint 14.000000 then inpoint 18.000000 for B. Replaying it against the retained input gives the following video counts before final packaging.

| Point | A packets / decoded frames | B packets / decoded frames |
|---|---:|---:|
| Original and pre-concat, including forced intermediate | 600 / 600 | 600 / 600 |
| First part delivered by concat | 102 packets, target 100 | 352 packets, target 350 |
| Second part delivered by concat | 400 packets | 150 packets |
| Concat demux and decode | 502 / 502 | 502 / 502 |
| Published native file | 502 / 502 | 502 / 502 |

For A the first part still supplies video PTS/DTS 4.000/3.920 and 4.160/3.960 s. The second part starts at 4.000/3.920. Decoded presentation times around the join are 3.960, 4.000, 4.000 and 4.040. The final file shows 3.981328, 4.021328 twice and 4.061328, with DTS 3.941328 and 3.981406 for the duplicate presentation time. B has the same pattern ten seconds later. The extra packets are visible at concat input processing in all 20 traces. Decode order allowing packets past a presentation boundary is consistent with the timestamps. No evidence points to an incorrect switch built by MTD.

The A forced trace has 1,126 audio packets and 1,125 decoded frames before concat, 943 and 942 at concat, then 943 and 943 in the output. The second audio part starts at 3.914667 s while the last first-part packet starts at 3.989333. The measured output offset is consistent with audio priming or timestamp adjustments. This does not establish AAC delay as the cause of the excess video packets.

## Controls, transport and recovery

ModernFormsTestHost drove the production download controls in Classic and Modern Dashboard. Each editor run applied the choices, enqueued once, saved, closed, reopened, executed, saved and reopened again. The worker saw no saved server profile. The form and queue admission made no segment request. The test recorded method, grant, re-encode and keep choices, selector, transfer count, calls, encodes, warning, final status, language presence and final file in editor.json.

- The initial pre-profile analysis had no language marker. For isolated Mark and Remove, the selected language reached the profiled refresh and media receiver. YouTube metadata was replayed from disk. A second local receiver observed the actual analyzer arguments pointed at a synthetic URL for the header check. The separate HTTPS receiver allowed only Host and Accept-Encoding, checked the exact path, categories and action type and rejected any source header. The test transport connected to loopback with private, handler-only trust. Native header guards covered both header spellings, Referer, custom User-Agent and XFF. Off retained source settings. No raw session or header dump is needed.
- The previous profile tests still exercise the revision, replacement, deletion, proxy and response restrictions. The isolated handler permits no redirects or shared cookies. Tests cover a 256 KiB decompressed cap, 10 s budget, 64 records, 128 total segments and 8 matching segments, with local case-sensitive ID comparison. A four-character prefix collision was tested through Classic Mark and Modern Remove with keep-full disabled. Both kept identical bytes, a single request and the empty outcome after JSON repair.
- The policy checks reject missing approvals, an unknown processor, a new unauthorized native re-encode, incompatible input and altered job, mode, session, quality, video, schedule, keep policy or schema. The old schema 13 grant passed both readers. The actual older application assembly (SHA-256 `FB9CF56E4AEE4E038382FF9077B7538A47313799223641F0732B3EED4B1F87DF`) returned SnapshotUnsupported on the isolated schema 14 job. Legacy audio and comment snapshot regressions and the existing publication recovery tests were retained. No bulk rewrite or cross-account transfer was attempted.
- EN, PL, DE and JA at 100% and 150% application text scale in both shells gave 16 new host combinations. They covered locating controls by search, the native conflict, declining each required permission, the 360p versus 1080p notice, approval reset, keeping the language, returning and cancelling. The tests measured text, control bounds and warning placement. All 16 language files contain 2,398 entries each, including 18 new keys per language. The embedded hashes matched all source files. LocaleResourceTests, including EveryPublishedLocaleIsCompleteAndFormatsWithItsDeclaredCulture, ran on the final DLL.
- Native desktop window, operating-system DPI, assistive technology and native-speaker review were **not executed**. The host checks cannot prove glyph rendering or behavior on every display. No live DNS, public service uptime, live YouTube format availability, long-duration or load test is claimed.

### Recovery per executable

| Scenario | Media transfers | Segment requests | Result |
|---|---:|---:|---|
| Revocation before work | 0 | 0 | Rejected before tool invocation, even with keep-full |
| Input reports 36 s but file measures 24 s | 1 | 0 | Rejected before lookup |
| HTML 404, malformed JSON, timeout without keep-full | 1 | 3 | Three distinct errors without publication |
| Output collision, then same-size retained file substitution | 1 | 1 | Foreign destination preserved, substitute rejected before a second lookup |
| Cancel during lookup, redirect, malformed response, cancel during FFmpeg, retry | 1 | 5 | Interrupted encode and a fresh successful cut, one final History entry |
| Prefix collision and JSON repair, per shell | 1 | 1 | No encode, complete file, one History and archive entry |
| Child process stopped at PrimaryMediaRenamed | 1 | 1 | One encode, one primary, one History entry and one active archive receipt |

The rejection tests checked for missing History and archive receipts. The child test revoked consent after rename, observed two distinct recovery processes and used the Modern action to repair the missing optional 3O comment JSON. The primary bytes were unchanged after repair and a further reopen. The checkpoint and invocation logs recorded one interval encode, one segment request and one media transfer throughout. Only the comment operation ran twice. Independent decoding of retry, crash and both prefix publications gave 60 + 60 + 72 + 72 pairs per executable, **528/528** overall. These supplementary checks are separate from the editor and original 3Q counts.

Development runs are excluded from final counts. Two test-code build errors were corrected. A preliminary recovery run passed 7/8 after the child reached the checkpoint but the test disposed the UI host across an asynchronous continuation. Closing the host on its original thread before the asynchronous save corrected the harness. Partial media experiments were rejected by the full scenario check and do not count as qualification.

## Final Release results

| TRX | 3Q.2 executions | Current passed / total | Approximate wall time |
|---|---:|---:|---:|
| boundaryQ2 | 271 | 271/271 | 74 s |
| prior | 11 | 11/11 | 400 s |
| media | 16 | 16/16 | 461 s |
| final06 / final12 | 10 + 10 | 10/10 + 10/10 | 319 / 327 s |
| new06 / new12 | 15 + 15 | 15/15 + 15/15 | 339 / 341 s |
| localesQ2 | 70 | 70/70 | 48 s |
| **Previous eight filters** | **418** | **418/418** | |
| checks3 | — | 19/19 | 26 s |
| classic06 / classic12 | — | 14/14 + 14/14 | 497 / 501 s |
| modern06 / modern12 | — | 14/14 + 14/14 | 511 / 508 s |
| recovery06 / recovery12 | — | 8/8 + 8/8 | 236 / 237 s |
| doubleClick | repeated separately | 2/2 | 7 s |
| **All targeted runs** | | **511/511** | |

Comparing full TRX UnitTestResult testName attributes including all parameter values gave zero additions and zero omissions within each of the eight previous runs. Outcomes were unchanged. The union was 378/378 distinct baseline cases. The new filters added 91 executions and 55 distinct cases. Repeating the Classic and Modern search double-click cases separately added two executions and no distinct cases. Total **433/433 distinct, zero failed, zero skipped**. The previously intermittent Modern failure did not recur. Its cause is still unknown. No delay or retry was added to the search test. Durations overlap. The previous filters include the old profile, 3O, 3P, QueueMetadata, journal and process-death regressions.

### Independent editor media results

The unchanged 3Q checker returned zero twice, **792/792 per executable and 1,584/1,584 overall** on 24 original-profile publications. The new default-route checker returned zero for each of the four shell/version combinations in the first twelve scenarios below, **814/814 per combination, 3,256/3,256 overall**. Of these, 952 pairs cover actual accurate cuts. Each row describes one final publication per combination. The last two rows belong to a separate native test that returned **FAIL** each time.

All files here were MP4. Combined means `b[ext=mp4][vcodec^=avc1][acodec^=mp4a]`. The other selector was 18. Approval columns show local access, re-encode and keep-full choices, respectively. A dash means no local grant for that choice. Calls are media transfers, segment requests and encoding starts. The native encoder count comes from the actual FFmpeg command, the MTD counts from worker checkpoints. Passed pairs are picture and tone together.

| Scenario | Method / selector | Approvals | Calls | Publication | Seconds / frames | Passed pairs |
|---|---|---|---|---|---:|---:|
| Off | Off / 18 | – / – / – | 1 / 0 / 0 | Complete | 24 / 600 | 72/72 |
| Explicit disable over Remove | Off / 18 | – / – / – | 1 / 0 / 0 | Complete | 24 / 600 | 72/72 |
| Mark A | MTD / combined | yes / no / no | 1 / 1 / 0 | Chapters A | 24 / 600 | 72/72 |
| Mark B | MTD / combined | yes / no / no | 1 / 1 / 0 | Chapters B | 24 / 600 | 72/72 |
| Remove A | MTD / combined | yes / yes / no | 1 / 1 / 1 | B retained | 20 / 500 | 62/62 |
| Remove B | MTD / combined | yes / yes / no | 1 / 1 / 1 | A retained | 20 / 500 | 62/62 |
| Both | MTD / combined | yes / yes / no | 1 / 1 / 1 | Both removed | 16 / 400 | 52/52 |
| Offset [4.40, 8.40) | MTD / combined | yes / yes / no | 1 / 1 / 1 | Removed | 20 / 500 | 62/62 |
| Empty 404 array | MTD / combined | yes / yes / no | 1 / 1 / 0 | Unchanged, no match | 24 / 600 | 72/72 |
| HTML 404 | MTD / combined | yes / yes / yes | 1 / 1 / 0 | Unchanged, 404 warning | 24 / 600 | 72/72 |
| Invalid JSON | MTD / combined | yes / yes / yes | 1 / 1 / 0 | Unchanged, invalid warning | 24 / 600 | 72/72 |
| Timeout | MTD / combined | yes / yes / yes | 1 / 1 / 0 | Unchanged, timeout warning | 24 / 600 | 72/72 |
| A with positive force | yt-dlp / 18 | yes / yes / – | 1 / 1 / 1 | Experimental warning | 20.021333 / 502 | **44/60** |
| A with negative force | yt-dlp / 18 | – / – / – | 1 / 1 / 0 | Experimental warning | 20.021333 / 502 | **44/60** |

Both Mark files contain the exact Test sponsor title over the selected interval, Video over the gaps and matching hashes for both encoded streams. Each isolated output has both streams starting at zero and equal video and audio durations. Every unchanged fallback was byte-identical to the source. All native force comparisons missed 16/60 each, **128 failed pairs out of 480**, with two excess frames in each file.

The unchanged Measure-DefaultSponsorBlock.py gave **FAIL, exit 1** for new06 and new12 on application publications without a force switch. Per executable, Off had 600 frames, 24 s, 72/72. Each native MKV Mark had 600 frames, matching encoded stream hashes, video 24 s, audio 24.021 s and 72/72. A had 16/60 bad pairs and B had 6/60. Both cuts had 502 frames, video start/length 0.021328/20 s and audio 0/20.021333 s. These results match the pre-change measurements. The passing warning assertions certify that the application disclosed the risk. The native cuts failed the media thresholds.

### Independent timing reference

The new checker confirms keyframes at 4, 8, 14 and 18 s and their absence at 4.40 and 8.40. It generates source indices 0 through 599, excluding the selected half-open intervals in frames. It checks every retained frame's luminance and uses three picture/tone pairs per second at 0.12, 0.50 and 0.88 s plus points 80 ms either side of every join. Each 100 ms tone window stays within a single source tone. Limits remain ±1 frame, 80 ms duration, 40 ms stream start difference, 65 ms stream length difference, ±3 luminance and ±20 Hz. The reference does not call production interval code.

| Output join | Adjacent source frame indices | Source times | Observed adjacent luminance |
|---|---|---|---|
| A at 4 s, also first of Both | 99 → 200 | 3.96 → 8.00 s | 48 → 88 |
| B at 14 s or second of Both at 10 s | 349 → 450 | 13.96 → 18.00 s | 128 → 168 |
| Offset at 4.40 s | 109 → 210 | 4.36 → 8.40 s | 56 → 88 |

These results apply to the controlled source and two reviewed tools. Its luminance and tone change once per second. The oracle checks index-based expectations, lengths, joins and decoded content within those limits. It cannot distinguish arbitrary permutations of indistinguishable frames within a constant section.

## Reproduction

Use an external empty root on Windows. Set the tool variables, project and Invoke-SponsorQualification function from [3Q reproduction](STAGE-3Q-QUALIFICATION.md#reproduction). Use the same reviewed tool hashes above. Keep the 3P fixture export available as described there. The function sets a separate evidence directory for each run and writes a uniquely named TRX. No real app profile is needed.

For the old-reader comparison, preserve the baseline Windows and Core DLLs and one synthetic schema 13 record under the same Windows account. In the baseline build with the characterization test from 1a92cdb, before production changes, use the following commands. For a later reproduction use an isolated external source export of that commit, with its own restored build outputs. The saved files must exist for the two-way check.

```powershell
$reader = New-Item -ItemType Directory -Path "$root/reader"
$env:MTD_Q3_BASELINE = "$root/reader/old.json"
dotnet test $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore --filter 'Fixture=Stage3Q3' --logger 'trx;LogFileName=baseline.trx' --results-directory $root
$bin = 'ModernTubeDownloader.Tests/bin/Release/net11.0-windows10.0.26100.0'
Copy-Item -LiteralPath "$bin/ModernTubeDownloader.dll","$bin/ModernTubeDownloader.Core.dll" -Destination $reader.FullName
Remove-Item Env:MTD_Q3_BASELINE
```

In the current source, build once. Set the same origin path in a second terminal and run the commented server command there until its own stop file appears. The skip-list pages and the sponsor pages are different sets.

```powershell
$env:MTD_Q3_READER = "$root/reader"
$env:MTD_STAGE3J_REQUIRE = '1'
$env:MTD_STAGE3Q_SOURCE = "$root/source"
$env:MTD_STAGE3N_SERVER = "$root/origin2"
$env:MTD_STAGE3A_EVIDENCE = "$root/chapters2"
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
py -3.10 ./scripts/Qualify-SponsorBlock.py create "$root/source"
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
# py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve

$env:MTD_STAGE3O_PAGES = "$root/pages"
Invoke-SponsorQualification 'boundaryQ2' 'Fixture=Stage3Q|FullyQualifiedName~SponsorBlock|FullyQualifiedName~NamedDownloadPresetTests|FullyQualifiedName~LocaleResourceTests|FullyQualifiedName~Stage3CNetwork|FullyQualifiedName~YtDlpStage3AMediaTests|FullyQualifiedName~OnlyAnExplicitDesktopChoiceCanEnterAWorkingAudioSnapshot|Fixture=Stage3G|Fixture=Stage3H|Fixture=Stage3F5|Fixture=Stage3O|Fixture=Stage3P|Fixture=Stage3N1Verification|Fixture=Stage3N2Policy|FullyQualifiedName~DownloadArchiveTests|FullyQualifiedName~ExpertArgumentSecurityTests'
Invoke-SponsorQualification 'prior' 'Fixture=Stage3PReplay|Fixture=Stage3PImport|Fixture=Stage3OControls|Fixture=Stage3OReplay'
Invoke-SponsorQualification 'media' 'Fixture=Stage3ARealMedia|Fixture=Stage3N1Controls|(Fixture=Stage3N1Service&DisplayName~clip.mp4)|Fixture=Stage3N2Service|Fixture=Stage3N2Controls'
Invoke-SponsorQualification 'localesQ2' 'FullyQualifiedName~LocaleResourceTests|FullyQualifiedName~LocalePickerPresentationTests|FullyQualifiedName~RemoteLocaleRegistryTests|FullyQualifiedName~LocalizationAndAppearanceTests|FullyQualifiedName~SettingsLanguageWriteFailure|FullyQualifiedName~RepeatedSettingsReflowKeepsLanguage|FullyQualifiedName~SettingsOptionSearchTests|FullyQualifiedName~EveryPublishedLocale|FullyQualifiedName~EveryActiveLanguage|FullyQualifiedName~EveryTranslation|FullyQualifiedName~DirectSelectionResources|FullyQualifiedName~PackagingResources|FullyQualifiedName~NativeProcessorCannotReceiveSourceHeaders|FullyQualifiedName~EveryPublishedLanguage|FullyQualifiedName~ActiveLanguages|Fixture=Stage3Q2'

$env:MTD_STAGE3O_PAGES = "$root/source/pages"
Invoke-SponsorQualification 'checks3' 'Fixture=Stage3Q3|Fixture=Stage3Q3UI'
Invoke-SponsorQualification 'doubleClick' 'FullyQualifiedName~DownloadShellsOnlyQueueAnExplicitSearchSelection'
foreach ($v in '06','12') {
    $exe = if ($v -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    $env:MTD_STAGE3A_YTDLP = $exe
    Get-FileHash $exe
    & $exe --ignore-config --no-plugin-dirs --version
    py -3.10 ./scripts/Trace-SponsorCuts.py $exe "$root/source" "$root/trace$v"
    Invoke-SponsorQualification "final$v" 'Fixture=Stage3QReal'
    Invoke-SponsorQualification "new$v" 'Fixture=Stage3Q1|Fixture=Stage3Q1Real'
    Invoke-SponsorQualification "classic$v" 'Fixture=Stage3Q3Classic'
    Invoke-SponsorQualification "modern$v" 'Fixture=Stage3Q3Modern'
    Invoke-SponsorQualification "recovery$v" 'Fixture=Stage3Q3Recovery'
    py -3.10 ./scripts/Qualify-SponsorBlock.py check "$root/source" "$root/final${v}Profiles"
    py -3.10 ./scripts/Measure-DefaultSponsorBlock.py "$root/new${v}Profiles" "$root/source"
    "Native default exit $LASTEXITCODE"
    foreach ($shell in 'classic','modern') {
        $profiles = "$root/$shell${v}Profiles"
        py -3.10 ./scripts/Qualify-DefaultSponsorCuts.py "$root/source" $profiles
        "Isolated and control exit $LASTEXITCODE"
        py -3.10 ./scripts/Qualify-DefaultSponsorCuts.py "$root/source" $profiles --native
        "Native keyframe comparison exit $LASTEXITCODE"
    }
}
New-Item -ItemType File -Path "$root/origin2/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
```

Inspect exit statuses individually. To repeat the pre-change measurement, copy only the earlier new06 and new12 observed.json records into fresh matching subdirectories and use Measure-DefaultSponsorBlock.py there while the referenced original publications exist. The script writes measurements into its input directory. To recover the segment-specific packet counts from the trace, run the following command for each replay.concat and group packets by stream_index and lavf.concatdec.start_time. The saved commands.txt, list.concat and trace.json preserve the invocation, cut boundaries and measured timelines.

```powershell
Get-ChildItem "$root/trace??/*/replay.concat" | ForEach-Object {
    & $env:MTD_STAGE3A_FFPROBE -v error -f concat -safe 0 -segment_time_metadata 1 -i $_.FullName -show_packets -show_entries 'packet=stream_index,pts_time,dts_time:packet_tags=lavf.concatdec.start_time' -of json > "$($_.DirectoryName)/packets.json"
}
```

Supplementary recovery decoding uses the unmodified check function on the final MP4s. Run with the above tool variables still set.

```powershell
@'
import json,sys,pathlib,runpy
q=runpy.run_path("scripts/Qualify-SponsorBlock.py")
p=pathlib.Path(sys.argv[1])
for v in ('06','12'):
 root=p/('recovery'+v+'Profiles')
 d={}
 for scenario,case,count in [('retry','RemoveA',1),('crash','RemoveA',1),('prefix','Off',2)]:
  files=list(root.glob(scenario+'*/output/*.mp4'))
  assert len(files)==count
  for f in files:
   i=q['check'](f,case,p/'source/p021.mp4')
   print(v,scenario,i['frame_count'],len(i['failed_pairs']),len(i['samples']))
   d[f.parent.parent.name]=i
 (root/'recovery.json').write_text(json.dumps(d))
'@ | py -3.10 - $root
```

## Preservation

Receipts, synthetic media, per-case profiles, reader evidence, packet traces, TRX and command outputs are external under `%TEMP%\MTD-1.5.0-Stage3Q3-Q1`. The previous 3Q.1 and 3Q.2 evidence was read in place. All 81 synthetic 3F.5 marker hashes still matched their manifest. The test origin stopped through its own stop file. Shared build trees were retained. No release, upstream binary edit, framework change, branch switch, remote write or extra worktree was needed. The pre-existing untracked maintenance instructions and 1.4.1 publication report were preserved. Master and the peeled v1.4.1 tag remain at adb46a5.

| Logical bytes | Entry | Before final build | After runs, before documentation commit |
|---|---:|---:|---:|
| Checkout including Git | 3,454,322,314 | 3,455,811,506 | 3,455,843,129 |
| Application bin | 1,232,382,315 | 1,232,420,763 | 1,232,421,403 |
| Test bin | 990,591,139 | 990,679,675 | 990,683,335 |
| External evidence | 0 | 25,338,338 | 92,434,950 |

Bin counts are included in the checkout. Free space on C was 550.197, 567.467 and 559.802 GiB respectively. Concurrent activity contributes to volume changes. These numbers do not measure recovered space.

The progress registry was regenerated for the existing API, keyframe, chapter-title and disable options. Counts and classifications are unchanged at 250 groups, 317 spellings, 179 integrations including 44 partial, 32 baseline, 22 pending and 17 unavailable. The registry check and Git whitespace checks passed.
