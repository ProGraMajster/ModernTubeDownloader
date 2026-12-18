# Windows 3N.1 qualification

## Question and baseline

**Yes.** MTD published ADTS as `.m4a` from the complete MP4. Before modifying packaging, the direct admission tests reproduced it with both `-t aac` and manual AAC. The main-window controls reproduced it with the preset in both shells. The affected job, journal where applicable, History and physical file agreed on the wrong suffix. The Opus case in [3N](STAGE-3N-QUALIFICATION.md) had produced a valid M4A.

The starting HEAD was `94d41941a7b59365f9356b25abdb036993048fee`. The characterization is in `7df4b87`. The only application seam for the control harness delegates presentation of the existing modal to the in-process host. Its default still calls ShowDialog on the owner. The publication changes are in `9164798`.

## Runtime and evidence isolation

Windows x64, .NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1, Release. The executable SHA-256 values were checked against the retained tool manifest. Both yt-dlp versions also passed the independent hash and version gate in the fixture generator.

| Executable | SHA-256 |
| --- | --- |
| yt-dlp 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` |
| yt-dlp 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` |
| FFmpeg N-126435-gf93cd72dde-20260906 | `d2c44c04f7ca81a756b2c2f175d298e39a5cde9eb64598df63c8a83af61fa21f` |
| FFprobe, same build | `f635649a2ee8aad4b4b32cb5ac235ce62f540d68479f571e8181637a496c95e5` |
| Deno 2.9.8 | `924397800533d3eb0ed0c889b20ad70e18b970d93acd8135bc043f425e528266` |

The [first FFmpeg postprocessor](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/ffmpeg.py#L488-L515) and [second FFmpeg postprocessor](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/ffmpeg.py#L488-L515) were inspected as pinned source text. Both files had SHA-256 `17a3dec49793302cfd0c654dbbfd0d1c5d59ed13c2e9624fd6536ba856a992fe`. The [report](STAGE-3N1-REPORT.md) describes the ACODECS, copy and conversion branches.

All sources were generated locally. A loopback server mapped each representation to its own file and recorded requests under a unique case key. The app used separate profile, output, workspace and archive directories with automatic updates, automatic retries, automatic restart and Web Remote disabled. Tool binaries came from the retained qualification installation. Earlier evidence directories were read only. All 81 synthetic queue markers from the 3F.5 manifest matched. The large benchmark was not repeated.

## Native tools and direct service admission

The following results apply independently to **both** binaries. The service tests admitted typed values through DownloadPreparation and Queue.Add, shut down, reopened and compared the frozen fields before releasing the queue, then opened the profile again to check the result. Each service row used `Zażółć.%(ext)s`, a JSON companion and the fixture archive. The private basename was `source`. The native column uses the independent CLI output basename `result`. The MTD columns show the names that reached History.

| Source and choice | Selected IDs | Native result | MTD before | MTD after | FFprobe, codecs | Seconds | Integrity |
| --- | --- | --- | --- | --- | --- | ---: | --- |
| Complete MP4, aac preset | mp4 | result.m4a | Zażółć.m4a | Zażółć.aac | aac / ADTS, AAC | 1.024148 | A |
| Complete MP4, manual AAC | mp4 | result.m4a | Zażółć.m4a | Zażółć.aac | aac / ADTS, AAC | 1.024148 | A |
| Complete MP4, manual M4A | mp4 | result.m4a | Zażółć.m4a | Zażółć.m4a | MOV family, AAC | 1.000000 | B |
| Separate AAC in M4A, aac | aac | result.m4a | Zażółć.m4a | Zażółć.m4a | MOV family, AAC | 1.000000 | C |
| Opus only, aac | fopus | result.m4a | Zażółć.m4a | Zażółć.m4a | MOV family, AAC | 1.000000 | D |
| VP9 and Opus only, mp4 | vp9+fopus | result.mp4 | Zażółć.mp4 | Zażółć.mp4 | MOV family, VP9 + Opus | 1.001000 | E |
| Mixed DASH, mp4 | avc+aac | result.mp4 | Zażółć.mp4 | Zażółć.mp4 | MOV family, H.264 + AAC | 1.000000 | F |
| Mixed DASH, mkv | vp9+fopus | result.mkv | Zażółć.mkv | Zażółć.mkv | Matroska, VP9 + Opus | 1.008000 | G |
| Mixed DASH, mp4 → mkv | avc+aac | result.mkv | Zażółć.mkv | Zażółć.mkv | Matroska, H.264 + AAC | 1.023000 | H |
| Mixed DASH, mkv → mp4 | avc+aac | result.mp4 | Zażółć.mp4 | Zażółć.mp4 | MOV family, H.264 + AAC | 1.000000 | F |

The reported demuxer strings were `aac`, `mov,mp4,m4a,3gp,3g2,mj2` and `matroska,webm`. The complete source had a single H.264 video track and a single 48 kHz AAC track. The mixed manifest also offers a lower-priority MP3 track. Selection was checked against actual media requests. The two ordered inputs both retained the MP4 sort. MKV alone had no such sort. The service order tests projected each reviewed preset in sequence and reopened the stored job. They did not type multi-preset CLI text into the VOD editor.

### Integrity

For A–F the whole-file digests agreed across native output and the two application runs. For G and H the Matroska file identity can vary between independent muxes. Each private result still matched its own public file byte for byte. The ordered encoded stream hashes matched the corresponding inputs in both orders.

| Key | Whole-file SHA-256 or stream pair |
| --- | --- |
| A | `ced67840063892fbd5a98237f4abf48a78b0aaf0e6a7a6c0d7c9841194b45ff5` |
| B | `4930c601f02a028706508cf202691aec8befd3c8d6fd9be03d729b84b2a40c7b` |
| C | `5276a4ccba1b545939d4903b661ccbb0bf05896dcb31c077f117fe4c9cf5aabc` |
| D | `ae337cdc9589fa289ad33f5531c4c5e761e8355a35a0bfbdfc630c93e38771e8` |
| E | `dbbb446c8e201afde1ebb8c5d7adfd10e4c43ce9401064950d1981e7103a9634` |
| F | `f8c191e8a4c2f9a487dc44dfcebd201020d9eae731e503ad62e2e42f6d005f80` |
| G | VP9 and Opus, same payloads as E |
| H | H.264 and AAC, same payloads as F |

FFmpeg streamhash measured the encoded streams by copy.

| Stream | SHA-256 |
| --- | --- |
| VP9 | `370ed5c64f69461fd11e0f0e27076d18c563a7c5a302e0ccd9a352e193c95d8b` |
| Opus | `e1c155bfcf0adb1e44af226dc27ffb770a0a2ac34d1ea87515ba301394276169` |
| H.264 | `14a707318ac6180760dd429f9b641286ae0d37d5703895956eecfda1a52320c4` |
| AAC | `6770fc8a05ae1b58a9eeae974d791c3c4ef2b1cfb8e85d823c7f552d86b7de4a` |

For A–C, remuxing the source and result to ADTS with `-map 0:a:0 -c:a copy -f adts` yielded digest A for 48 ordered packets. B and C retained the original PTS and DTS. A shifted both by +0.021333 s. The MP4 edit list trims encoder priming and the final padded packet. The fixture allows one 1024-sample frame at 48 kHz plus 2 µs for the initial offset, 2 µs residual per timestamp after offset removal, and 25 ms total duration difference for that frame, the partial tail and raw bitrate estimation. The separate M4A underwent an upstream MP4 fixup by copy. Its container bytes changed from the served file while the AAC payload stayed identical.

For D, both native verbose traces contained one AAC encoding command. Scoped FFmpeg reports from the application runs showed the same single Opus → AAC operation with `-acodec aac -q:a 2.05`. The private AAC output and public result matched. The application added no second encode. E used `-c copy` for both tracks.

## Main-window controls

ModernFormsTestHost drove the production MainForm and DownloadsView in Classic (English) and Modern Dashboard (Polish). The test entered the URL, triggered analysis, opened Advanced, found the built-in preset section, chose the name, reviewed and applied it, accepted the editor and clicked Add. Queue admission came from the view's own handlers. Only modal presentation used the test host. The dashboard Video chip runs AnalyzeAsync. The dashboard arrow opens a menu and clicking the arrow alone does not run analysis.

The first setup exposed two fixture issues. A bare generic MP4 URL supplied no dimensions or codec information and the normal format picker had no selectable quality. The final control test served the same single clip through a local HTML video source with its real 160 × 90 dimensions. The initial dialog and menu attempts also failed in the headless host. The modal presenter and the visible Video action resolved those issues without enabling a disabled control or injecting analyzed metadata. The direct service tests retained the bare URL.

| Control route | Before | After | Final detail facts |
| --- | --- | --- | --- |
| Both shells, complete MP4 → aac | `Clip (1) [combined-1].m4a` | `Clip (1) [combined-1].aac` | ADTS · aac, digest A |
| Both shells, VP9 + Opus → mp4 | `fallback [fallback].mp4` | `fallback [fallback].mp4` | MP4 · vp9 · opus, digest E |

Each shell and binary ran both routes before and after the change. The job was paused, persisted and reopened before execution. The tests compared the forecast text in the review and the completed details formatter against real stored primary receipts. The controls used schema 2. Template and archive service tests used schema 6. The 3K tests read schema 11. The typed preset provenance regression also read a schema 2 job. The 16 active locale resources contained the new messages.

**Native desktop and visual layout checks were not executed.** The in-process control evidence covers events and state. No external desktop clicks, UI Automation, screenshot approval, manual playback or individual language layout review is claimed. Named-preset compatibility was checked at the typed policy and snapshot boundary. The separate named-preset management window was outside the control run.

## Failure and recovery evidence

* The fallback verification test deliberately supplied real ADTS under an M4A name. The reviewed native tools had already produced valid containers for the explicit M4A request. For this forced case a new M4A passed the ordered payload, 48-packet, 1.024 s duration and timestamp comparison. Production wrapping allows 1 ms for container duration rounding and one sample per timestamp against the AAC-LC frame clock. A wrong clock, an unsupported header and an unapproved target were rejected.
* Verification covered reversed audio suffixes, a truncated ADTS frame, a truncated box, an unknown MP4 file type, inconsistent probe evidence, the wrong codec, two audio streams and ordinary video in an audio job. A real attached JPEG remained eligible. 3K fake-tool cases also exercised empty or corrupt output with a successful exit.
* With both `Zażółć.aac` and `Zażółć.m4a` occupied and a foreign `Zażółć (2).json`, Rename produced a matched third pair. Fail reported `OutputOptions.OutputCollision`, preserved all three foreign files and the private source, and wrote no History or archive entry.
* A separate process acknowledged the requested checkpoint over a private pipe. The parent terminated that specific test process. A new process observed Interrupted, another explicitly retried the job, and a further reopen verified stable completion. At the rename cut the journal still reported Staged. Substituting different bytes of the same size caused refusal with no History or archive entry. The test restored its own fixture bytes and verified replay. The recorded request list was unchanged.

| Plan and cut | Cases across both binaries | Final file per case | History / archive per case | Later media requests / processing |
| --- | ---: | --- | --- | --- |
| New AAC, plan saved and primary renamed | 4 | Zażółć.aac + JSON | 1 / 1 | 0 / 0 |
| New VP9 + Opus, plan saved and primary renamed | 4 | Zażółć.mp4 + JSON | 1 / 1 | 0 / 0 |
| New AAC, default name, primary renamed | 2 | `clip [clip].aac` | 1 / disabled | 0 / 0 |
| Pre-change AAC, plan saved and primary renamed | 4 | Zażółć.m4a + JSON | 1 / 1 | 0 / 0 |

For new jobs, the test-only checkpoint trace counted one plan, one primary rename, one History save and one archive save when enabled. Scoped FFmpeg reports showed just the original copy or merge per case. Tool version checks and duration probes are separate from processing. For legacy qualification the original cut profiles from the characterization build were retained until the corrected application reopened them. The original journal was compared with the saved snapshot at the cut. Replay preserved all primary fields except the expected state transition to Published. Matching History and archive records, stable completion time, digest A and exactly the original two output names were checked on both reopens. No journal was edited to simulate the old behavior.

## Targeted runs and reproduction

Release built without warnings or errors. The final packaging tests are in `eac23ff`. All profiles and raw evidence stayed outside the checkout. The counts below exclude development retries and repeat runs.

| Selection | Passed | Coverage |
| --- | ---: | --- |
| Native packaging CLI | 20/20 | 10 variants per binary |
| Before, service | 20/20 | 10 per binary |
| Before, main-window controls | 8/8 | 2 sources × 2 shells × 2 binaries |
| After, Stage3N1Service / Stage3N1Controls / Stage3N1Cut | 38/38 | 20 service, 8 controls, 10 process cuts |
| Stage3N1Verification and focused regression | 75/75 | 4 packaging checks, 3N preset and review, 3K real, fake and process cases, 3F.5 large metadata, 3I JSON, templates, publisher and archive |
| YtDlpStage3AMediaTests | 12/12 | Typed options, preset provenance, legacy snapshots and conflicts |
| Earlier focused Stage3NVod and Stage3NExpert run | 9/9 | Real 2026.12.06 tools, including cancellation and restart |

The nine earlier native regression cases preceded the final brand and timestamp refinements. The 38 packaging cases and the 75 and 12 regression cases ran against the final Release code. The pre-change and post-change comparison used 28 pairs of stored proof files, including eight from controls. The 3F.5 selection covered nine focused tests with new synthetic data. No full-suite, cross-volume, load, live-stream, physical-device or external site run was performed.

To reproduce, use the hashes above. Set `MTD_STAGE3D_OLD` and `MTD_STAGE3D_NEW` to the respective Windows executables. Set `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE` and `MTD_STAGE3A_DENO` to absolute paths. Supply a new evidence parent as `$root`. Use a separate terminal for the loopback server and keep it running while executing the app cases.

```powershell
py -3.10 scripts/Qualify-YtDlpPresets.py "$root/native" --packaging
py -3.10 scripts/Qualify-YtDlpPresets.py "$root/fixture" --serve
```

The application test terminal uses the same verified tool variables and evidence parent. Each of the two test invocations needs its own fresh evidence directory.

```powershell
$project = "ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj"
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
$env:MTD_STAGE3N_SERVER = "$root/fixture"
$env:MTD_STAGE3J_REQUIRE = "1"
foreach ($build in @("OLD","NEW")) {
    $env:MTD_STAGE3A_YTDLP = [Environment]::GetEnvironmentVariable("MTD_STAGE3D_$build")
    $env:MTD_STAGE3J_EVIDENCE = "$root/profiles-$build"
    dotnet test $project -c Release --no-build --filter "Fixture=Stage3N1Service|Fixture=Stage3N1Controls|Fixture=Stage3N1Cut"
}
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
$env:MTD_STAGE3J_EVIDENCE = "$root/regressions"
dotnet test $project -c Release --no-build --filter "Fixture=Stage3N1Verification|Fixture=Stage3N|Fixture=Stage3NReview|Fixture=Stage3K|Fixture=Stage3KFake|Fixture=Stage3KMedia|Fixture=Stage3KProcess|Fixture=Stage3F5|Fixture=Stage3I|FullyQualifiedName~DownloadArtifactPublisherTests.Template|FullyQualifiedName~DownloadArtifactPublisherTests.Rendering|FullyQualifiedName~DownloadArtifactPublisherTests.Resumes|FullyQualifiedName~DownloadArchiveTests"
dotnet test $project -c Release --no-build --filter "FullyQualifiedName~YtDlpStage3AMediaTests"
$env:MTD_STAGE3J_EVIDENCE = "$root/preset-regressions"
dotnet test $project -c Release --no-build --filter "Fixture=Stage3NVod|Fixture=Stage3NExpert"
py -3.10 scripts/Update-YtDlpOptionProgress.py --check
```

The server accepts a `stop` marker in its own fixture directory and has a 30-minute lifetime. For a legacy comparison, use the characterization build to produce cut profiles in a separate evidence folder. Retain the original absolute paths and `at-cut.json`. On the corrected test assembly, use the existing Stage3FProcessHost operations `observe`, `retry` and `again` on those dedicated profiles only. Compare the saved observations, journal digests, primary names and timestamps and filter the loopback log by the stored request key. No current user profile is required.
