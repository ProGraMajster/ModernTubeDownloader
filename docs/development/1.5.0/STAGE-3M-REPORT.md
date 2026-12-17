# Stage 3M — Private yt-dlp cache in Windows Expert

From the command palette in Classic or Modern Dashboard, open **yt-dlp Expert CLI → yt-dlp cache**. The dialog shows the cache for the selected runtime, its verified file count, logical size, estimated removal size and skipped entries. Choose **Expert cache** and close the dialog to save the preference. The command preview identifies the effective mode before Run. A standalone utility and an explicit `--no-cache-dir` command use the disabled policy. **Off** preserves previously saved entries. If the private cache is unavailable, choose **Off** and run the analysis again.

Use **Review cleanup** to refresh the plan, inspect each approved receipt and then select **Clear Expert cache**. Closing or cancelling review does not remove a cache entry. The result identifies removals, changed files, missing files and unavailable files. A consumed plan cannot authorize a second operation. After a denial or interruption, inspect again for a new plan. Counts and bytes describe logical files, with no estimate of physically reclaimed disk space.

Each reviewed executable's SHA-256 selects a separate per-profile partition. The tool receives a newly created session cache populated with verified copies. Only a supported bounded JSON wrapper produced by the reviewed runtime and paired with its save trace can become durable. The retained payload families are the SoundCloud anonymous web client ID and YouTube signature index arrays. A partition retains up to 128 entries and each payload is capped at 256 KiB. Inventory has an eight-second deadline and a 512-entry inspection bound. Unknown entries have no receipt and are never seeded. Live YouTube cache reuse is outside the representative evidence. File content and cache keys stay out of app diagnostics and cached console exports.

The manifest is stored outside the removable partition. The gate is shared across instances that open the same profile. It covers an Expert CLI invocation until the process tree stops and its results finish, and it covers the complete cleanup. The review binds the profile, exact runtime partition, directory identities and per-file receipt. Before removal the app locks the file, checks its NTFS identity, single link, byte count and SHA-256, then removes it by handle. It rejects a replacement even at the same length and keeps files that were added after approval. An interrupted removal can leave an older receipt for a missing object. A fresh review excludes that object from further consent and does not report it as a new deletion.

| Group | Before | After | Windows effect |
| --- | --- | --- | --- |
| `--cache-dir` | Pending | Managed partial | An opt-in passes one app-owned session directory. The exact runtime partition supplies approved input and receives eligible verified output. |
| `--no-cache-dir` | Expert integration since 3D.4 | Expert integration | Default and explicit override. The process receives one disabled policy and retained entries are preserved. |
| `--rm-cache-dir` | Pending | Managed partial | An explicit local plan removes individual confirmed files. The app preserves foreign and changed files and issues no native recursive deletion. |

The change stays on the local Expert entry point. Global yt-dlp caches, Tools installations, thumbnails, notifications, downloaded media, queue, QueueMetadata, History, Download Archive and publication journals remain independently owned. The normal VOD, Batch, Remote, PWA, LIVE, preset, clipboard and automation paths receive no Expert cache option. Existing VOD snapshots use schema 11 as before. The earlier Tool cleanup and thumbnail retention work govern different storage owners. [Tool cleanup #63](https://github.com/ProGraMajster/ModernTubeDownloader/issues/63) · [Thumbnail retention #82](https://github.com/ProGraMajster/ModernTubeDownloader/issues/82)

The checkout started on `work/1.5.0` at `eb47e20d0b21287244266aff9690927d34852c73` following 3L commits `3b45b08`, `a47895b` and `eb47e20`. Both `master` and the peeled `v1.4.1` tag resolve to `adb46a5961c69d270e4ed872e0a6cd383981b493` for the independent hotfix base. The build used .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1. The audit covered the Expert, execution and option contracts and the issues that own the roadmap, catalog, typed boundaries, UI, local CLI and qualification. [Roadmap #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108) · [Catalog #110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) · [Typed policy #111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) · [UI #112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) · [Expert #118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) · [Qualification #119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119)

| Registry | Before | After |
| --- | ---: | ---: |
| Public groups / names | 250 / 317 | 250 / 317 |
| Integrated | 173 | 175 |
| Partial, included in integrated | 39 | 41 |
| Existing baseline | 32 | 32 |
| Pending | 28 | 26 |
| Unavailable | 17 | 17 |

`--no-force-overwrites` retains its Stage 3K evidence and pending status. [Stage 3M qualification](STAGE-3M-QUALIFICATION.md)
