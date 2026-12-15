# Windows 3G — Qualification

## Pinned native tool evidence

The loopback cases used public synthetic HTML5 playlists, an MP4 fixture, and a PNG image. The test read the help and parser of both binaries below. The no-format test uses a synthetic extractor result with an empty format list through native `--load-info-json`. A generic empty-manifest URL returned unsupported-source errors and served as a separate negative control. The description fixture supplied a controlled positive playlist description through native info-JSON. All files and network requests were scoped to the local fixture.

| Windows x64 yt-dlp version | SHA-256 | Parser |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [Pinned options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [Pinned options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) |

The parsers bind the flag pairs to shared booleans. The defaults are `False` for `ignore_no_formats_error` and `break_per_url`, and `None` for `allow_playlist_files`. Native playlist writers interpret that third default as enabled when the corresponding writer is active. The last of the two flags wins. The two verified binaries gave matching results in the following matrix. In the table, `+` denotes the positive flag in the indicated pair and `−` denotes its negative flag.

The captures have identical SHA-256 values for displayed help (`39309844b3fab7ab6b1a4140055e08d9f6f8dd366c3b802dbbb6c2a6794bcbdd`) and parser source (`a50a078d5ce8d59e9814783559a83442de15d8cc43dfb8da2cd6648ba1839672`).

| Native isolated case | Default | + | − | + then − | − then + |
|---|---|---|---|---|---|
| Info-JSON input with zero formats | Exit 1, zero JSON records | Exit 0, one record with ID `empty` and zero formats | Exit 1, zero JSON records | Exit 1, zero JSON records | Exit 0, one record with ID `empty` and zero formats |
| Playlist metafiles without a writer | Zero files | Zero files | Zero files | Zero files | Zero files |
| Playlist JSON writer | A plus A-1, A-2, A-3 | Same four files | Three item files | Three item files | Four files |
| Playlist description writer with supplied descriptions | A plus A-1, A-2, A-3 | Same four descriptions | Three item descriptions | Three item descriptions | Four descriptions |
| Playlist thumbnail writer | A plus A-1, A-2, A-3 | Same four PNG files | Three item PNGs | Three item PNGs | Four PNGs |
| Archive match on A-2 with break | A-1, exit 101 | A-1 then B-1, B-2, B-3, exit 0 | A-1, exit 101 | A-1, exit 101 | A-1 then B-1, B-2, B-3, exit 0 |
| Break filter at A-2 | A-1, exit 101 | A-1 then B-1, B-2, B-3, exit 0 | A-1, exit 101 | A-1, exit 101 | A-1 then B-1, B-2, B-3, exit 0 |
| Maximum of two downloads | A-1, A-2, exit 101 | A-1, A-2 then B-1, B-2, exit 0 | A-1, A-2, exit 101 | A-1, A-2, exit 101 | A-1, A-2 then B-1, B-2, exit 0 |
| Uninterrupted autonumber | A-1 to B-3, 1–6 | A-1 to B-3, 1–6 | A-1 to B-3, 1–6 | A-1 to B-3, 1–6 | A-1 to B-3, 1–6 |

After an archive or filter stop, native per-input numbering printed 1 for A-1 and 1, 2, 3 for B-1 to B-3. After the limit, A and B each printed 1, 2. In whole-group mode the stop prevented further output for B. Playlist JSON and item outputs were distinct files. Without a playlist description field the native description writer reported no description and emitted zero playlist description files. A separate controlled positive case verified the exact description text. Generic absence of description is a source limitation.

Combining an archive hit at A-2, a break filter at B-2, and a cap of two produced A-1 and B-1, each numbered 1, with the positive flag effective. Default, negative, and positive-then-negative produced A-1 only and exit 101. Negative-then-positive matched the positive case on both builds.

## App qualification and boundaries

The Release build finished with zero warnings and zero errors. The final targeted Release selection passed 70 cases in `targeted-release.trx`. It exercises the saved operation, approved ordering, archive stops, current input and whole-group limits, an independently admitted task, explicit cancellation, reopening, denied export, concurrent publication, sanitized files, thumbnail encoding, Batch inspection and retry, and the unchanged-large-metadata checkpoint from 3F.5. The local test-host scenarios use a controlled executable for the metadata-only result and exercise the shared Classic and Modern Downloads view.

An earlier run reached the thumbnail assertion in the existing recycled-row regression before the asynchronous preview arrived. An isolated run passed. The test now waits for the bitmap while processing the dispatcher, with its identity, pixel and row-reuse assertions preserved. The final targeted selection included this test.

The real Release process fixture uses a separate child and a current-user pipe. It kills the child following the first playlist sidecar rename and before its published checkpoint. It then opens the profile, retries, and opens it again. Each runtime passed its case in `process-release-06.trx` and `process-release-12.trx`. Both runs preserved the verified MP4 digest and unrelated JSON, published one numbered playlist JSON and description, kept one History row, and recorded zero origin requests after the cut.

The stage qualifies Windows managed equivalents. It does not activate the native playlist writers or native multi-URL traversal in an MTD job. Large full-playlist inspection, native autonumber templates, online EJS, additional operating systems, and native desktop interaction are outside this run.

## Build and reproduction

All raw receipts, process directories, local harness scripts, and result files are under `%TEMP%\MTD-1.5.0-Stage3G-20261215`. The real process cases use the verified tool paths and evidence environment documented in [Stage 3F qualification](STAGE-3F-QUALIFICATION.md). The native CLI tables use the original `observations.json` for the JSON and thumbnail writers, the `-refined` directories for no-format and input scope, the `-description-items` directories for the playlist and item descriptions, and the `-combined` directories for the combined stop case.

```powershell
dotnet build ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
$filter = 'Fixture=Stage3G|Fixture=Stage3F5|Fixture=Stage3F4Batch|FullyQualifiedName~PlaylistSelectionPolicyTests|FullyQualifiedName~PlaylistTests|FullyQualifiedName~PlaylistDashboardTests|FullyQualifiedName~QueueBatchTests|FullyQualifiedName~DownloadPreset|FullyQualifiedName~InlineOptionsShareDraftValidateAndPersistWithoutEditingStartedItems'
dotnet test $project -c Release --no-build --filter $filter
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3FProcess&DisplayName~playlist-metadata'
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```
