# Windows 3Q · Qualification

## Scope and evidence

Release build at `871faac4f955d8c4d518c830f0a39bfab501d2da`, .NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The existing checkout and isolated profiles were used. The receipts are local under `%TEMP%\MTD-1.5.0-Stage3Q-Q1`. The runs used synthetic pages and media, isolated queues and controlled services. No Windows trust-store edits. No native desktop, screen reader, physical network, production DNS, real proxy or power-loss qualification is claimed for the custom route. The Windows shells were hosted by ModernFormsTestHost. The controller terminated only its dedicated child at an acknowledged checkpoint.

## Upstream comparison

| Reviewed official Windows x64 executable | SHA-256 | Parser and processor |
|---|---|---|
| 2026.12.06 | `AC8ABEF21E2C2A6A341CFF7969B05497AAD40390B22BEB5AB1BD1CDCF8792DF5` | [options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L1860-L1903) · [processor](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/sponsorblock.py#L34-L105) |
| 2026.12.12 | `4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6` | [options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1860-L1903) · [processor](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/sponsorblock.py#L34-L105) |

Both real version and help outputs were read with user configuration and plugins disabled. Both help texts include the API option. Byte comparisons of the two source trees gave the same SHA-256 for each file below.

| File under yt_dlp | SHA-256 |
|---|---|
| options.py | `A50A078D5CE8D59E9814783559A83442DE15D8CC43DFB8DA2CD6648BA1839672` |
| __init__.py | `17A973557D2ADD12472B1B2B045D9D29DB8EAD6B16908C3F2888DF04515790DF` |
| postprocessor/sponsorblock.py | `31C0DFC4E4F0026B549C3F53C6646A9BD1B27FA0D15B85BA6C1A39B2A9C21BAC` |

The parser takes a single string value and defaults to `https://sponsor.ajay.app`. [Disable normalization](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L482-L483) clears both category sets. [Registration](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L636-L643) runs the lookup at after_filter. [ModifyChapters](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py#L684-L705) and FFmpeg act later.

The two `measuredOLD` and `measuredNEW` directories contain 22 independent native invocations each. The native servers were HTTP loopback fixtures, with a deny-by-default test proxy. The default destination CONNECT was intercepted. An early harness routed B through the A responder. That run was excluded. The measured proxy forwards B to its separate listener. These are native process observations, independent of the production HTTPS policy.

| Native trial on each build | Segment traffic and file observation |
|---|---|
| Default categories off, API alone | Zero requests. Full 24 s without added chapters. |
| Mark A and B | One request to the selected service before transfer. Test sponsor at 4–8 or 14–18. Native gap title Controlled discussion. |
| Remove A and B | One selected lookup each. 20.021333 s, 502 decoded frames, H.264 start 0.021328 s, AAC start 0. The independent strict oracle failed for both cuts. |
| A then B, B then A | Only B, only A respectively. Mark followed the last URL. |
| Disable before Mark, after Remove | No lookup or chapter in either ordering. Full media. |
| Generic, simulate YouTube with Mark | Generic made no lookup. Simulation looked up A once, without fetching media. |
| Empty array, 404, wrong-case-only ID, duration 45 s | One request to A each. Exit 0, unchanged full 24 s. Different duration produced a warning. |
| Early 0.7–2, late 22–23.2 | Native output extended to 0–2 and 22–24 respectively. |
| Transport disconnect, blocked default endpoint | Exit 1. A full file remained in each private test workspace. |
| Missing FFmpeg directory | One request before tool failure. Exit 1 reported missing FFprobe and left full media. |
| Synthetic source header | One selected lookup also carried X-Fixture. No real credentials supplied. |

For `mtd3o000001` the native GET path and query were

```text
/api/skipSegments/627c?service=YouTube&categories=%5B%22sponsor%22%5D&actionTypes=%5B%22skip%22%2C+%22poi%22%2C+%22chapter%22%5D
```

627c is the first four lowercase hexadecimal SHA-256 characters. The fixture listed the uppercase foreign ID with 9–10 s first. Only the exact ID determined the output. The URL and observed headers omitted the full video ID. Native headers included Host, browser User-Agent, Accept, Accept-Language, Sec-Fetch-Mode, Accept-Encoding and Connection. The injected source header demonstrated why forwarding the API option alone would be insufficient.

## Decoded media oracle

`scripts/Qualify-SponsorBlock.py create` generated a 24 s, 160×96, 25 fps H.264 and 48 kHz AAC MP4, SHA-256 `C6B25F2D9F58E762BBE1D423844BCCEAB81BE0F8B66D6A706AC9F7E6A8A634B2`. FFprobe confirmed keyframes at 4, 8, 14 and 18. Each second n carries luma 24 + 8n and tone 320 + 80n Hz. The controlled pages extend 3O/3P to 24 seconds.

Before measuring published output, the oracle fixed duration tolerance at 80 ms (two frames), start skew at 40 ms (one frame), stream-length difference at 65 ms (about three AAC packets), and decoded frame count at expected ±1. The three observations in every retained second are at offsets 0.12, 0.50 and 0.88 s. A 100 ms positive zero-crossing window resolves 10 Hz. Tolerances are ±20 Hz and ±3 luma levels. The script compares the expected original second independently at every point. It also checks chapter titles and intervals and hashes each compressed audio and video stream separately in Mark.

Native stream-copy removal **failed** the strict comparison on both builds. A had 16/60 out-of-tolerance pairs, B had 6/60. For instance A at 4.12 s yielded luma 56 and 920 Hz instead of 88 and 960 Hz. B at 14.12 s yielded 136 and 1720 Hz instead of 168 and 1760 Hz. Both had two extra frames. This measurement applies to the generated fixture. The observation command writes every failed pair and returns 1 for these results. The same limits apply to Windows output.

## Windows acceptance

The test assembly replaces the media origin with a private replay and routes only the two approved test DNS names to distinct loopback Kestrel HTTPS listeners. It uses a temporary certificate and handler-local custom trust. The normal handler rejects the untrusted certificate. Production has no loopback or trust switch. The server asserts GET, exact path, Host and only Host plus Accept-Encoding header names. The managed query changes actionTypes to `%5B%22skip%22%5D`. The replay rejects native SponsorBlock options. No network lookup occurs when adding the variants. Each shell saves the paused queue, closes services, reopens and executes Remove A, Remove B, Mark A, Mark B, Off with one worker. The existing duplicate dialog approves each additional variant.

All four combinations of Classic / Modern Dashboard and 2026.12.06 / 2026.12.12 produced the following results per run. Counts are individual A and B requests. Each stream begins at zero and lasts exactly as long as the file, with zero measured A/V duration difference.

| Choice | A / B | MP4 streams | Duration and frames | Chapters including title | Verified image and sound pairs |
|---|---|---|---|---|---|
| Off | 0 / 0 | H.264 + AAC | 24.000 s, 600 | None | 72/72, full sequence |
| Mark A | 1 / 0 | H.264 + AAC | 24.000 s, 600 | Video 0–4, Test sponsor 4–8, Video 8–24 | 72/72, both stream digests unchanged |
| Mark B | 0 / 1 | H.264 + AAC | 24.000 s, 600 | Video 0–14, Test sponsor 14–18, Video 18–24 | 72/72, both stream digests unchanged |
| Remove A | 1 / 0 | H.264 + AAC | 20.000 s, 500 | None | 60/60, second 3 → 8, original 14–18 retained |
| Remove B | 0 / 1 | H.264 + AAC | 20.000 s, 500 | None | 60/60, second 13 → 18, original 4–8 retained |

A at 3.88 → 4.12 s measured luma 48 → 88 and 560 → 960 Hz. B at 13.88 → 14.12 s measured 128 → 168 and 1360 → 1760 Hz. The 20 shell outputs account for 1,344 pairs. Two additional recovered or retried files per release add 240, giving 1,584/1,584. See `final06Profiles/samples.json` and `final12Profiles/samples.json`.

## Failure, retry and recovery

- The policy tests rejected malformed URLs, private address literals and reserved ranges, custom proxy and IP-family conflicts, missing approval, modified job or profile bindings, schema downgrades and unsupported data. Exact repeated rows collapsed. Wrong IDs, invalid categories, action types, intervals, overlap, full removal, excess counts and duplicate JSON properties failed closed.
- The HTTPS tests covered untrusted TLS, a redirect from A toward B without following it, gzip expansion beyond 256 KiB, 404 and the 10-second deadline. Public DNS rebinding was assessed by code review and address tests. Test routing replaces the actual DNS connector.
- For each release a single media download survived a cancelled pending response, a refused redirect, malformed data and cancellation on creation of the actual FFmpeg cut output. The fifth lookup completed the same job. A collision preserved a foreign destination. A same-size replacement of the retained source was rejected before a second API call. Missing configured FFmpeg, profile replacement and deletion each prevented the lookup. Empty and explicitly accepted invalid-data fallback saved byte-identical full media with distinct status.
- The combined 3O case failed optional JSON publication deliberately. Repair preserved the original comment options and made no new media or SponsorBlock request. An active archive hit also skipped both. Replay argument guards cover content analysis, media, comment probes and 3P simulations. The analysis argument checks for search and playlist inputs and the 3G/3H regressions supplement code inspection of the sole segment client call. No live playlist or search was performed.
- The 3F child paused at PrimaryMediaRenamed after the final rename and before journal acknowledgement. Its test-only handler supplied one A response. The parent terminated the child and deleted the profile. A retry in a new process and another reopen kept identical media bytes, one primary, one History row and one active archive receipt. The verified outcome remained SponsorServer.Removed. Both releases recorded one metadata invocation, one media invocation and one service lookup before the cut and zero additional calls for those operations on either reopen. Job-scoped tool start events recorded one yt-dlp runtime check, six FFprobe starts and one FFmpeg start before termination and zero on each reopen. The two replay invocations use a separate counting runner. Startup tool inventory is separate and still ran on each reopen (two yt-dlp, one each FFmpeg, FFprobe and Deno). No power failure was simulated.

## Final Release runs

Compiler output in `build-final.log` reports 13.57 s, zero errors and zero warnings. FFmpeg and FFprobe reported N-126435-gf93cd72dde-20260906. No production edits followed the build. The final TRX results are separate from the 17/17 baseline, earlier diagnostic attempts, 44 standalone native invocations and the Python sample checks.

| Receipt | Version | Passed / total | Approximate duration | Evidence |
|---|---|---|---|---|
| boundary.trx | .06 | 268/269 | 48 s | Policy, TLS, ordinary SponsorBlock, presets, raw and Expert restrictions, network profiles, typed media, schema 11, 3N.1 verification, 3N.2 policy, 3G, 3H, 3O, 3P, archives and 9 QueueMetadata tests |
| final06.trx | .06 | 10/10 | 188 s | Both shells, service faults, cancellation, retained input, collision, profile and tool rejection, comment repair, process death |
| final12.trx | .12 | 10/10 | 188 s | Same ten cases with the other executable |
| prior.trx | .06 | 11/11 | 238 s | Real 3O controls and replay, 3P palette, export, cancellation, import and publication provenance |
| media.trx | .06 | 16/16 | 277 s | Real chapter embedding, splitting and numeric removal, selected 3N.1 service and controls, 3N.2 service and controls |

The five final reports contain 316 executions, 315 successful and zero skipped. Grouping by the complete TRX test name, including parameters, leaves **305 passed, 1 failed, 306 unique**. The repeated ten cases on .12 add version evidence only. The larger historical regression groups ran on .06. The final build was shared by all five runs. The real-media fixture produced two chapter files and the numeric-cut MP4. Timings overlap.

**Open failure.** `LocaleResourceTests.EveryPublishedLocaleIsCompleteAndFormatsWithItsDeclaredCulture` reported missing older keys including `Queue.MetadataUnavailable` and `Diagnostics.Center.Counters`. Comparing the actual language dictionaries at af2524d against English found 228 missing keys in each of 14 locales, zero in English and Polish. The 20 server keys are present in all 16. Four pre-existing post-processing fields used here were added to each affected locale, leaving 224 unrelated missing keys per affected locale. The focused 24-field test passed. The global validator remains unchanged and failing. Native text fitting and translation review by speakers remain unverified.

**3P and 3G.** Both shell exports contained exactly A and B in that order. The import fixture read a retained 3P Classic export with those same bytes. In ordinary B/D/A preview, SkipExisting offered D alone and reported one selected with two hits. StopOnExisting and DownloadAgain retained the three planned positions for their respective execution rules. Both 3G stop scopes passed after restart. A verified publication of A survived reimport and reopening with the same job ID. B retained imported provenance.

**Preservation.** All 81 synthetic queue markers matched the original 3F.5 manifest. No stress runs, removals of prior evidence, global tool changes or user data operations were performed. Before work, logical checkout bytes including Git were 3,449,153,147. Application and test bin trees measured 1,232,018,079 and 990,107,239 bytes. At the post-run check before the documentation commit these totals were 3,450,842,227, 1,232,120,371 and 990,278,703 bytes. External 3Q evidence measured 62,743,878 bytes. Free space on C changed from 610.966 to 616.314 GiB across the session. Volume readings also reflect unrelated activity. Existing shared output trees were retained. The owned fixture server stopped via its own stop file.

## Reproduction

Use a fresh external root and the reviewed tools laid out as in 3F. In a separate PowerShell terminal use the same root and tool variables for the fixture server. Do not put FFmpeg on the global PATH. Do not use a production app profile. Use the same reviewed source revisions linked above for the file hash comparison.

```powershell
$root = Join-Path $env:TEMP ('MTD-3Q-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root
$tools = Join-Path $env:TEMP 'MTD-1.5.0-Stage3F-20261215/tools'
$env:MTD_STAGE3D_OLD = "$tools/2026.12.06/yt-dlp.exe"
$env:MTD_STAGE3D_NEW = "$tools/2026.12.12/yt-dlp.exe"
$env:MTD_STAGE3A_FFMPEG = "$tools/ffmpeg/ffmpeg.exe"
$env:MTD_STAGE3A_FFPROBE = "$tools/ffmpeg/ffprobe.exe"
$env:MTD_STAGE3A_DENO = "$tools/deno/deno.exe"
$env:MTD_STAGE3J_REQUIRE = '1'
$env:MTD_STAGE3N_SERVER = "$root/origin"
$env:MTD_STAGE3L_NATIVE = "$env:TEMP/MTD-1.5.0-Stage3L-20261217"
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
py -3.10 ./scripts/Qualify-SponsorBlock.py create "$root/source"
py -3.10 ./scripts/Qualify-YtDlpSkipList.py --pages "$root/pages"
# In the second terminal, set the same paths and run until the stop file appears
# py -3.10 ./scripts/Qualify-YtDlpPresets.py $env:MTD_STAGE3N_SERVER --serve

function Invoke-SponsorQualification([string]$name, [string]$filter) {
    $env:MTD_STAGE3J_EVIDENCE = "$root/${name}Profiles"
    dotnet test $project -c Release --no-build --no-restore -m:1 /p:UseSharedCompilation=false --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
}
$env:MTD_STAGE3Q_SOURCE = "$root/source"
$env:MTD_STAGE3O_PAGES = "$root/source/pages"
foreach ($v in '06','12') {
    $exe = if ($v -eq '06') { $env:MTD_STAGE3D_OLD } else { $env:MTD_STAGE3D_NEW }
    $env:MTD_STAGE3A_YTDLP = $exe
    Get-FileHash $exe
    & $exe --ignore-config --no-plugin-dirs --version
    & $exe --ignore-config --no-plugin-dirs --help > "$root/help$v.txt"
    py -3.10 ./scripts/Qualify-SponsorBlock.py native $exe "$root/source" "$root/native$v"
    # The observed native stream-copy discrepancy produces exit 1 here
    py -3.10 ./scripts/Qualify-SponsorBlock.py check-native "$root/source" "$root/native$v"
    Invoke-SponsorQualification "final$v" 'Fixture=Stage3QReal'
    py -3.10 ./scripts/Qualify-SponsorBlock.py check "$root/source" "$root/final${v}Profiles"
}
$env:MTD_STAGE3A_YTDLP = $env:MTD_STAGE3D_OLD
$env:MTD_STAGE3O_PAGES = "$root/pages"
$env:MTD_STAGE3A_EVIDENCE = "$root/chapters"
$env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$env:TEMP/MTD-1.5.0-Stage3P-Q1/final06Profiles/classic*/Moja*.txt").FullName
# If that evidence is absent, create a fresh 3P export first
if (!$env:MTD_STAGE3P_EXPORT) {
    Invoke-SponsorQualification 'makeExport' 'Fixture=Stage3PReplay'
    $env:MTD_STAGE3P_EXPORT = (Get-ChildItem "$root/makeExportProfiles/classic*/Moja*.txt").FullName
}
Invoke-SponsorQualification 'boundary' 'Fixture=Stage3Q|FullyQualifiedName~SponsorBlock|FullyQualifiedName~NamedDownloadPresetTests|FullyQualifiedName~LocaleResourceTests|FullyQualifiedName~Stage3CNetwork|FullyQualifiedName~YtDlpStage3AMediaTests|FullyQualifiedName~OnlyAnExplicitDesktopChoiceCanEnterAWorkingAudioSnapshot|Fixture=Stage3G|Fixture=Stage3H|Fixture=Stage3F5|Fixture=Stage3O|Fixture=Stage3P|Fixture=Stage3N1Verification|Fixture=Stage3N2Policy|FullyQualifiedName~DownloadArchiveTests|FullyQualifiedName~ExpertArgumentSecurityTests'
Invoke-SponsorQualification 'prior' 'Fixture=Stage3PReplay|Fixture=Stage3PImport|Fixture=Stage3OControls|Fixture=Stage3OReplay'
Invoke-SponsorQualification 'media' 'Fixture=Stage3ARealMedia|Fixture=Stage3N1Controls|(Fixture=Stage3N1Service&DisplayName~clip.mp4)|Fixture=Stage3N2Service|Fixture=Stage3N2Controls'
New-Item -ItemType File -Path "$root/origin/stop"
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
git diff --check
```

The controlled media probes and diagnostic recordings remain outside the repository. The native comparison fails on the two cuts even though both yt-dlp processes return zero. Review its samples separately from the MTD publication results. The global language test also returns a failure in the boundary run.
