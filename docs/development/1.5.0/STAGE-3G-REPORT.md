# Windows 3G — Playlist and metadata workflows

The Windows builds on `work/1.5.0` extend the local Downloads and Batch workflows. Stage 3F.5 at `a725c12` was the starting point. The project uses .NET 11, C# 15, and ModernFormsNext 1.12.1. The hotfix base remains `adb46a5961c69d270e4ed872e0a6cd383981b493` on both `master` and the peeled `v1.4.1` tag.

The Stage 3G work follows [typed-option ownership](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [shared editor and preset behavior](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [format and post-processing workflows](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113), [playlist and archive admission](https://github.com/ProGraMajster/ModernTubeDownloader/issues/114), [filesystem and sidecar contracts](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116), and the [capability qualification gate](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) in the [1.5.0 roadmap](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108).

## Metadata without a downloadable format

The Windows **Downloads** settings expose **Allow metadata-only analysis**. The default is off. Local single-source analysis and Batch use the same result model. Turning the setting on gives the native extractor permission to return metadata without a format. A complete result with an identity, title, and no downloadable format can show Details and be analyzed again. Normal authentication and availability failures retain their own paths. An empty, truncated, or unusable result has an incomplete-analysis outcome.

For playlist review, the same setting allows full inspection of the first 20 entries. Metadata-only and unresolved entries are excluded from admission. Ordinary review continues to use the established flat playlist contract. A Batch row with metadata only can open Details and be reanalyzed. Queue preparation also rejects the metadata-only result for native format mode. Analysis itself produces zero downloads, History entries, and archive receipts. The Remote entry points remain on their existing contract.

## One metadata set per approved playlist

In the shared Advanced Output editor and named presets, **Playlist metadata files** selects one set for a locally approved playlist. Windows defaults to enabled item writers with the playlist writer off until explicitly selected. Positive enables only the selected writers. Negative leaves the item writers independent.

| Writer | Windows playlist result |
|---|---|
| JSON | Playlist ID, sanitized title and channel, and approved item IDs, sanitized titles and source positions in approval order. The JSON schema omits extractor transfer URLs, cookies, tokens, filesystem paths and private queue data. |
| Description | Sanitized playlist description when the extractor supplies one. |
| Thumbnail | One verified source image through the existing bounded thumbnail loader. The output follows the selected JPEG, PNG or WebP format. Multiple individual thumbnail outputs continue to use their existing item workflow. |

The review shows the intended folder and filenames before queue admission. Each import requires one destination root and a filename template without subfolders. An empty selection or an import with no eligible writers creates zero playlist sets. A staged but unapproved group writes no public files. An import that is cancelled before any complete result also produces zero public files. After the first complete result, the set represents the approved input, including selected rows that may later be skipped or cancelled. Partial transfers alone leave the set unpublished.

The private profile contains one prepared artifact set and publication intent. Each admitted row holds the same small import ID. Publication serializes on the import ID, uses the existing artifact journal and verifies staged bytes and final files. Name conflicts use the profile's Fail preference or the shared numbered-name policy. Existing files are preserved. Independently approving the same playlist creates a separate import. A failed sidecar publication can be retried through the item whose media is already in its journal. The executor replays that journal before opening raw metadata or making media requests.

## Two explicitly approved inputs

The **Stop rules for two inputs** editor has three states. The default retains independent playlist imports. The positive choice stops the current input and can continue into the second. The negative choice stops the remaining group when the configured break condition reaches its scope. Select a rule, stage the first playlist from Downloads, analyze a different playlist, then review and confirm the combined admission. Discarding the review abandons the staged group. The staging step exists in the current window. An admitted group is durable across restart.

The group reuses the canonical selection scope, queue and archive handling. It stores input index, approved ordering and break scope on each admitted item. The first input freezes the filter and accepted-position limit used in both inputs. In group-wide mode a break during selection or a full cap in the first input excludes the second before admission. Otherwise the second consumes the remaining cap. In per-input mode each input has its own cap. At execution, an archive match stops only the current input or the rest of the approved group according to the saved choice. The existing final-error limit remains per playlist. Scheduler priorities and local reordering preserve the ordinal barrier inside the approved group. An explicitly cancelled item can be passed over. Rows stopped by the group rule require a fresh approval to download.

The preview describes the two-input bound and the approved numbering. It counts accepted positions before queue duplicate checks, so skipped jobs can leave gaps. In per-input mode planned positions restart at each approved input. Native yt-dlp resets `autonumber` after a stop and normally continues numbering across two uninterrupted inputs. The app numbering is a durable planned position. Native output-template autonumber remains outside this route.

## Stage 3F.5 scratch space

In the read-only review, all **81** manifest rows existed, matched their marker, size and file count, and were contained under `%TEMP%\MTD-1.5.0-Stage3F5-20261215` without reparse points. Confirmed logical size was **18,196,366,066 B**. Missing and ambiguous rows were both zero. The queue and History files in the three original fixtures matched all six recorded SHA-256 values. The preserved fixture directories, retained converted reference profiles, per-process results, logs, manifests and test receipts are sources or evidence outside the candidate set. The review performed zero deletions and recreated zero large benchmark profiles. Available space at the read-only check was 706,915,700,736 B on C.

## Option accounting

The [implementation overlay](YTDLP-OPTION-IMPLEMENTATION.json) and [generated ledger](YTDLP-OPTION-PROGRESS.json) account for **250 public groups**, with **162 integrated**, **32 covered by baseline workflows**, **39 pending**, and **17 unavailable**. The four analysis and break-scope entries are partial managed equivalents. The two playlist-file entries have representative managed effects. See the [qualification receipts and limitations](STAGE-3G-QUALIFICATION.md) for all six spellings and the tested effects.
