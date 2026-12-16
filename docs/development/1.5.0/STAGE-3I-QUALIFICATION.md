# Windows 3I — Qualification

## Baseline

The existing Release binaries at `6264e17` passed 92 targeted tests before production edits. The baseline covered the previous Expert restrictions, playlist and queue flows, typed media outputs, and the 3F.5 large metadata checkpoint. The two native captures below established that native JSON writes can retain arbitrary test fields and that a tag choice can attach existing info JSON.

| yt-dlp Windows x64 | SHA-256 | Parser and runtime rules |
|---|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | [Options](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) · [Resolution](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/__init__.py) · [YouTube](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/youtube/_video.py) |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | [Options](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) · [Resolution](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/__init__.py) · [YouTube](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/youtube/_video.py) |

## Native effects

Both binaries emitted matching help for these options. Comments default to false, while the JSON sidecar and JSON attachment start from unset choices. The two spellings for each comment direction set one parser value. The last conflicting value wins. Tag embedding implies attachment of an available info JSON when the attachment choice remains unset. The public online test below separately verified actual comment acquisition.

The local matrix used a synthetic Matroska file served on loopback and an info-JSON fixture with invented nested markers and a synthetic comment. All cases below exited zero on both builds.

| Native choices | Sidecar | Attachment | Other observations |
|---|---:|---:|---|
| Default | 0 | 0 | No title tag |
| `--write-comments` or `--get-comments` | 1 | 0 | The fixture's comment was written |
| `--get-comments --no-write-comments` | 0 | 0 | Last choice disables implied export |
| `--no-get-comments --write-comments` | 1 | 0 | Last choice enables implied export |
| `--write-comments --no-write-info-json` | 0 | 0 | Explicit sidecar opt-out wins |
| `--no-get-comments --write-info-json` | 1 | 0 | Existing fixture comments remain in native JSON |
| `--embed-info-json` or `--no-embed-info-json --embed-info-json` | 0 | 1 | Native attachment includes nested marker and fixture comments |
| `--no-embed-info-json` or `--embed-info-json --no-embed-info-json` | 0 | 0 | Negative clears attachment choice |
| `--embed-metadata` | 0 | 0 | Title tag present |
| `--embed-metadata --write-info-json` | 1 | 1 | Title tag and native attachment |
| `--embed-metadata --write-info-json --no-embed-info-json` | 1 | 0 | Title tag preserved |
| `--no-embed-metadata --write-info-json` | 1 | 0 | No title tag |
| `--no-embed-metadata --embed-info-json` | 0 | 1 | Explicit attachment independent of tags |
| `--embed-info-json --no-write-info-json` | 0 | 1 | Explicit attachment independent of sidecar |
| `--write-comments --embed-info-json` | 0 | 1 | No implied sidecar in this combination |

## Public provider and application

The online probe used a single public Blender Foundation video with no account, saving only counts, status and sizes in the receipts. Native default and positive-then-negative returned zero comment objects. Native positive and negative-then-positive returned 100 rows including nine replies on each version. The application's own leased runtime and allowlisted parser returned the same counts with `limited` status and a 12,243-byte serialized section on each build. This test performed metadata and comment retrieval only. It did not download the public video. [Public test material](https://www.youtube.com/watch?v=YE7VzlLtp-4)

Managed tests cover malformed JSON, empty and disabled responses, unknown availability, duplicate and nested fields, count and encoded size bounds, timeout, cancellation, optional retry, preset changes after queue admission, and partial Batch selection. The metadata-only and playlist paths retain their existing probes. The UI test exercises the JSON dependency, explicit enable action, filename and limit preview in Classic and Modern through the ModernFormsNext test host.

## Local files, interrupted processes and large preview

The final targeted Release selection passed 131 cases, including real FFmpeg/FFprobe MKV verification and the 3F.5, 3G and 3H managed regressions. SDK 11.0.101, C# 15, and ModernFormsNext 1.12.1 built without warnings or errors.

- The Expert operation created a 109-byte attachment named `mtd-metadata.json` with MIME `application/json` and SHA-256 `d104d8334fb2b890d5e2bcd09495991f4f4e0b2a0ca63c656dcfe2eab0c632b4`. Extraction after moving the MKV matched the prepared bytes. One video stream, one audio stream, one subtitle stream, an unrelated attachment and one chapter survived. The audio default and subtitle forced dispositions survived. The negative copy matched the source's full file hash. MP4, an existing attachment of the same name and a competing output were rejected. Cancellation after the owned attachment workspace became active left the destination absent.
- Each pinned tool passed two real loopback child-process cases. The new case interrupted the child after renaming the public video JSON and before the checkpoint. Two reopens produced one MP4/JSON pair, one History entry and one enabled archive entry, preserved a foreign JSON file, and produced zero origin requests after the interruption. The local extractor was unsupported for comments, so this test establishes recovery of the JSON publication and its status field. The positive comment-bearing section and optional retry were separately checked with controlled data. The older case requalified playlist metadata publication recovery.
- Three trials of 50,000 synthetic flat rows measured JSON parsing and model materialization at a median of **63.3 ms** (38.6–75.8 ms). Preparing and showing the first page in the initialized test host measured a median of **22.0 ms** (20.5–28.2 ms). The test measured stages independently using the in-memory payload and host, excluding disk and network acquisition. Opening the preview and changing page each invoked zero full checks. Explicit checks invoked the simulated inspector three times for positions 21, 25,000 and 50,000. The separate 53-entry regression reopened the canonical queue with `p021` and `p053` in order.

The execution policy rejected the Windows UI Automation launch command before it ran. Native desktop window interaction and a real online movie transfer with comments are unqualified. Provider discovery, app parsing, publication recovery, and real local MKV output are distinct fixtures.

## Reproduction

The isolated receipts are under `%TEMP%\MTD-1.5.0-Stage3I-20261216`. Use the fixture environment described for [Stage 3F process qualification](STAGE-3F-QUALIFICATION.md) for crash recovery. Set `MTD_STAGE3I_FFMPEG` and `MTD_STAGE3I_FFPROBE` to the verified executables for the MKV test. Set `MTD_STAGE3I_YTDLP` to one verified runtime for the opt-in provider test and repeat for the other.

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3I|Fixture=Stage3IMkv'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3IOnline'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3FProcess&(DisplayName~comment-sidecar|DisplayName~playlist-metadata)'
py -3.10 ./scripts/Update-YtDlpOptionProgress.py --check
```
