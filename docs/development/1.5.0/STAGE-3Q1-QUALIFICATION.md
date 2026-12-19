# Windows 3Q.1 · Qualification

Use the [3Q fixture and setup](STAGE-3Q-QUALIFICATION.md#reproduction) with a fresh root. The local receipts for this review are in %TEMP%\MTD-1.5.0-Stage3Q12-Q1. The source is synthetic H.264 and AAC, 24 seconds at 25 frames/s. The two public example IDs identify offline fixtures only. No public media or SponsorBlock requests, user profiles, system configuration changes, Android or native desktop sessions were involved.

## Reproduction on Windows

Use the tool variables, Invoke-SponsorQualification function and generated paths in the linked instructions. Select the reviewed executable with MTD_STAGE3A_YTDLP. Use a fresh MTD_STAGE3J_EVIDENCE per run. Build ModernTubeDownloader.Tests in Release with one MSBuild node and shared compilation disabled. For each of 2026.12.06 and 2026.12.12 run the following against the same assembly. The last command deliberately returns a failure for out-of-tolerance native cuts.

```powershell
$env:MTD_STAGE3Q_SOURCE = "$root/source"
$env:MTD_STAGE3O_PAGES = "$root/source/pages"
Invoke-SponsorQualification "oldQ1$v" "Fixture=Stage3QReal"
Invoke-SponsorQualification "newQ1$v" "Fixture=Stage3Q1|Fixture=Stage3Q1Real"
py -3.10 scripts/Qualify-SponsorBlock.py check "$root/source" "$root/oldQ1${v}Profiles"
py -3.10 scripts/Measure-DefaultSponsorBlock.py "$root/newQ1${v}Profiles" "$root/source"
```

Reset MTD_STAGE3O_PAGES to the 3P skip-list pages, use the .06 executable and run the original boundary and prior filters with separate names. Preserve each TRX. No change to the original 3Q oracle or acceptance tolerances. The old 404 responder now sends the API's empty list. The separate invalid-body tests cover bodyless responses.

## Initial characterization

13a8c5e contains the original production behavior and the new tests. The .06 observe run passed six characterization checks. The separate observe06 legacy run passed two of three. The .12 observe12 run passed eight of nine. Both legacy Mark attempts failed during MKV remux. Replaying FFmpeg against that retained MP4 confirmed that its text data track was incompatible with Matroska. A typed job with a chapter title and language preference instead published MP4 with a clean completion status despite the MKV selection. Native Remove reported clean completion on both tools.

The initial discovery invocation preceded typed settings. Profiled metadata refresh and media download carried the selected language. Off sent no segment request. Native Mark and Remove both forwarded the distinctive language to the segment handler. A separate local legacy header was observed for Off media and both Remove recipients. The failed Mark remux prevented a completed receipt in the legacy comparison. No inference about its headers is required for the finding.

## Test boundaries

- Parser and handler tests use a synthetic bucket with both ID orders, a 900-second peer interval, wrong prefix, malformed sibling, duplicate ID, 64/65 records, 128/129 total segments, 8/9 selected and bounded 404 decoding. Existing TLS tests cover trust failure, redirect, decompression and timeout. Identity, profile revision, approval and cancellation remain separate checks.
- ModernFormsTestHost drives real editor actions, queue admission, workers and local tools. The test runner supplies disk replay and a loopback-only proxy. The native API origin override exists only in the test assembly. YouTube metadata uses recorded synthetic page structures. An extra Generic HTTP request mirrors analyzer arguments against a local MP4, so the HTTP observation is distinct from the replayed YouTube request. Receipts store marker booleans. Browser User-Agent presence alone is expected.
- The four custom-profile combinations use a simulated segment response, real media and both shells. KeepFull is off. A forced optional JSON failure is repaired through Downloads, followed by two reopens. Assertions compare all source bytes, the restored status, 25 exported comments, one transfer invocation, one lookup, one History row and one archive acknowledgement per job. The original process-death tests use a separate child and cover recovery after rename without another request.
- No production TLS, live extractor, accessibility, physical-network or manual window assessment is implied. During harness development, missing category navigation, an unregistered synthetic player request hash and disposal across a UI thread transition were corrected before qualification. A unit fixture without selectable tracks was replaced with a direct snapshot input.

## Decoded media

| Windows native path | Video start / length (s) | Audio start / length (s) | Frames | Failed picture/tone pairs |
|---|---|---|---:|---:|
| Off MP4 | 0 / 24 | 0 / 24 | 600 | 0/72 |
| Initial typed Mark MP4, both intervals | 0 / 24 | 0 / 24 | 600 | 0/72 per file |
| Corrected Mark MKV, both intervals | 0 / 24 | 0 / 24.021 | 600 | 0/72 per file |
| Remove MP4, 4–8 | 0.021328 / 20 | 0 / 20.021333 | 502 | 16/60 |
| Remove MP4, 14–18 | 0.021328 / 20 | 0 / 20.021333 | 502 | 6/60 |

The strict media oracle returns **FAIL** for native removal. The 500 ±1 frame limit, 80 ms duration limit, 40 ms start skew, 65 ms track-length skew, luma tolerance 3 and tone tolerance 20 Hz are unchanged. Matroska track lengths use FFprobe DURATION tags when numeric stream duration is absent. Mark compares encoded audio and video hashes and the exact chapter boundaries. The native observation measures the actual published output independently of the queue warning tests.

At 3.88 → 4.12 seconds, both executables yielded luma 48 → 56 and 560 → 920 Hz instead of 48 → 88 and 560 → 960 Hz. At 13.88 → 14.12 the observed transition was 128 → 136 and 1360 → 1720 Hz instead of 128 → 168 and 1360 → 1760 Hz. The duration check alone missed both defects. Warning classification preserves the native choice. Only the separate approved re-encoding route is qualified for accurate removal on this sample.

## Release evidence

.NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The source changes committed in a8fd7d3 were built over f8507be with zero warnings and zero errors. The Release application DLL SHA-256 was 0F691AF5FD3D525BED9B5B8E650C3288507FC7B734645AA84039C65484A87A7B and the test DLL SHA-256 was B5F6119FC71C6741479DE439E4EAE0B83B5F34099168E278AA1FECBD9387E5E6.

The first boundary launch lacked the 3N loopback origin. Four fixture-dependent failures accompanied the known language failure. With the fixture running, q1boundary2 had 267/269, zero skipped. The global validation stopped at Queue.MetadataUnavailable and the Modern search selection test observed an empty queue immediately after the double click. Its cause is unconfirmed. Both unchanged variants passed in q1search (2/2). No timing or assertion changes. The language gaps were identical by key to 7da1b13 in all 14 affected files, 224 per file and 3,136 pairs. English and Polish had none. The new conflict message was present in all 16 resources.

With native SponsorBlock off, the real profile refresh and the media receiver carried the language marker. Initial discovery preceded that selection. The separate legacy marker reached discovery and media. With native Mark and Remove, the editor refused a typed conflict before queue admission. After an explicit edit clearing the preference, media and service received browser defaults without either marker. No silent fallback or proxy change. A synthetic legacy configuration also failed closed at snapshot capture.

| Final receipt | Passed / total | Approximate TRX wall time |
|---|---:|---:|
| oldQ106 | 10/10 | 217 s |
| oldQ112 | 10/10 | 217 s |
| newQ106 | 15/15 | 221 s |
| newQ112 | 15/15 | 221 s |
| q1boundary2 | 267/269 | 61 s |

The new runs each contain three policy and transport cases plus twelve real-tool editor cases. The original 20 real-tool executions and the 30 additional executions are counted separately from the native sample failures. The original oracle confirmed 792/792 decoded pairs per executable across 12 files each, 1,584/1,584 combined. Approved custom removal produced 500 frames and 20 seconds. Mark kept both encoded streams, 600 frames, 24 seconds and the requested chapter. The option registry check retained 250 groups, 317 spellings, 179 integrations including 44 partial, 32 baseline, 22 pending and 17 unavailable. All 81 synthetic 3F.5 markers matched their existing manifest.

q1prior passed all 11 real 3O and 3P cases in 244 seconds. Combined final TRX results were 328/330 executions across 305 distinct parameterized names with no skips. The two targeted search reruns and earlier harness diagnostics are outside these totals.
