# Windows 3H — Qualification

## Baseline at `e30cbef`

Eight Release cases used the deterministic synthetic process. Standard analysis retained all 19, 20, 21 or 53 rows. The metadata-only setting retained 19 for the first case and 20 for each longer input. The metadata-only probe used `--no-flat-playlist --playlist-items 1:20`. Its managed result flagged 20, 21 and 53 as partial. These receipts describe the preview behavior of that exact commit and fixture. They make no claim about loss of persisted playlist jobs. [Baseline implementation context](STAGE-3G-REPORT.md)

## Pinned tool behavior and public provider

| Windows x64 yt-dlp | SHA-256 | Parser |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [Pinned source](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [Pinned source](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) |

Both executable help captures and pinned parsers describe the default prefix for unqualified inputs. The tested normal URL served a synthetic HTML5 video on loopback. The neutral public phrase was `public domain nature footage`. The native and application provider runs used no account or private data.

| Case | Both binaries |
|---|---|
| Unqualified phrase with no setting | Exit 1, invalid URL |
| Explicit `ytsearch1:` data prefix | Exit 0, one YouTube video slot |
| `--default-search ytsearch1` with the phrase | Exit 0, one YouTube video slot |
| `ytsearch1` then `error` as defaults | Exit 1, invalid URL |
| `error` then `ytsearch1` as defaults | Exit 0, one YouTube video slot |
| Qualified loopback URL with and without search default | Exit 0, the same generic HTML5 item |
| Fixed application-shaped invocation | Exit 0, ten ordered YouTube slots |
| Application service and real runtime | Ten verified video rows on each runtime. Zero queue, History or Batch session entries |

Search qualification ends at provider discovery and selection data. No online media transfer or account-backed playlist was exercised.

## Managed checks and interaction

The isolated Release process fixture opens 19, 20, 21 and 53 rows in both modes. The 53-row scenario uses three explicit full analysis calls for positions 21, 47 and 53, then one metadata-only recheck and one strict check for 47. Only the two Ready rows survive canonical queue reopen. The 50,000-entry model exercises positions 21, 25,000 and 50,000 with three inspections. Cancellation and retry cover the two-worker bound, untouched rows, and recovery from a known no-format result.

The ModernFormsNext test host drives the Classic and Modern search controls, including switching input modes, replacing a pending query and approving selected rows twice. The fixture checks that the original approved IDs survive queue reopen and the phrase stays out of persisted jobs. The playlist interaction test selects across two pages, waits for the selected checks, verifies the Details action on 47, and checks that selection, scroll and row identity survive the result and page navigation. The Batch integration uses a separate isolated profile and confirms ordered approval, normal analysis and handoff with pinned identities. The native Windows UI Automation launch was blocked by the execution policy. The native desktop dialog interaction remains unqualified.

## Local media and regressions

The Release build used .NET SDK 11.0.100, C# 15, and ModernFormsNext 1.12.1. The targeted suite passed 94 cases including 24 Stage 3H cases and 70 regressions. The regression selection includes approved two-playlist stop scopes, archive matches, limits before duplicate filtering, one set of playlist files, independent Batch import, and the 3F.5 unchanged-large-metadata checkpoint. The simulated 53-entry flat preview used around 70 ms in the final targeted fixture run, measured from the call through JSON parsing with the process already configured. These timings describe the fixture and host.

The Stage 3F real child-process case for playlist metadata publication recovery passed once with each pinned native yt-dlp. It uses a loopback origin, real FFmpeg and ffprobe, and a process interruption after the first playlist metadata rename. The fixture checks recovery without repeating the media transfer and one verified playlist metadata set. The 53-position no-format scenario and the 50,000-position checks use synthetic data.

## Reproduction

Receipts are in `%TEMP%\MTD-1.5.0-Stage3H-20261216`. Isolated process receipts use the evidence configuration described for Stage 3F. The provider test requires `MTD_STAGE3H_ONLINE_YTDLP` set to the absolute path of a verified executable. Run it once per pinned version. [Stage 3F process environment](STAGE-3F-QUALIFICATION.md)

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3H'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3G|Fixture=Stage3F5|Fixture=Stage3F4Batch|FullyQualifiedName~PlaylistSelectionPolicyTests|FullyQualifiedName~PlaylistTests|FullyQualifiedName~PlaylistDashboardTests|FullyQualifiedName~QueueBatchTests|FullyQualifiedName~BatchImportTests.MetadataOnly|FullyQualifiedName~DownloadPreset|FullyQualifiedName~InlineOptionsShareDraftValidateAndPersistWithoutEditingStartedItems'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3HOnline'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3FProcess&DisplayName~playlist-metadata'
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```
