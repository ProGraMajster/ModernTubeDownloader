# Windows 3F.5 — Large VOD queue persistence

The Windows queue now stores large, immutable VOD metadata separately from frequently updated queue state. On the synthetic 350 → 357 sequence, all payload writes fell from **1,820,986,963 B to 6,623,042 B** after migration, a reduction of **99.64%**. The first run of the same sequence from the legacy format wrote **525,399,243 B**, including the migration backup and metadata files. Keeping the rollback copy increased the startup footprint of the queue and History together from **262,042,940 B to 521,622,282 B**.

Work started from `1e7da0c` on `work/1.5.0` in the existing checkout. The release tag `v1.4.1` and `master` point to `adb46a5961c69d270e4ed872e0a6cd383981b493`. Related issues are [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9), [#109](https://github.com/ProGraMajster/ModernTubeDownloader/issues/109), [#126](https://github.com/ProGraMajster/ModernTubeDownloader/issues/126), and [#127](https://github.com/ProGraMajster/ModernTubeDownloader/issues/127).

## What required the metadata

| Workflow | Save and read behavior |
|---|---|
| Startup and ordinary queue views | AppServices passes the validated queue snapshot to DownloadQueueService. Startup deserializes the canonical file once for a VOD-only profile. The Dashboard reads a large payload after opening Options. Both the read and format parsing run off the UI thread. |
| Admission, phase changes, retry, and removal | Queue checkpoints retain order, task and workspace IDs, attempt counters, schedules, options, and extension fields. Durable transitions still request the original queue checkpoints. An assigned payload belongs to one generation, and a phase-only checkpoint reuses its reference. |
| Running VOD and metadata exports | The executor verifies saved data before using it for format and size preflight, internal metadata or sidecar export, and publication timestamps. When the workflow has to analyze the source again, it uses the newly analyzed data and assigns that generation to the queue item. |
| Verified artifact publication | Publication journal replay runs before the executor requests the raw metadata. A verified result can complete History and archive recovery even if its queue metadata file is missing. |
| History, Batch, Organizer, and Remote | History records completion facts. Batch uses the canonical queue checkpoint. Organizer edits media paths in the same store. Remote uses its mapped DTOs. None of these operations need to open a large metadata file. Support export uses the existing log allowlists and store size counters. |
| Legacy LIVE | Existing migration saves the LIVE destination first, then removes the source rows from the VOD queue. The existing stable LIVE identity and duplicate protection still apply if saving the source queue fails. |

## Store and recovery

- `IQueuePersistence` remains the authority for `queue.json`. Legacy arrays load without conversion on an ordinary read. When a checkpoint contains raw metadata of at least 64 KiB in UTF-8, the queue uses an envelope with `storeVersion: 1`. This version is independent of the embedded yt-dlp plan versions 1–9. A first save for a new profile can use the envelope directly. Small-only legacy queues without a pending migration continue to use an array.
- A reference holds a generated GUID, exact UTF-8 byte length, and SHA-256. The store writes to a new file under `QueueMetadata`, flushes and verifies it, and renames it without replacement. Only then can the queue stage and replace its canonical document. The generated filename, held local directories and no-follow file handles prevent reparse-point redirection. Reads verify exact length and SHA-256 before decoding. The 128 MiB verification bound covers the existing managed yt-dlp structured output cap of 32 Mi UTF-16 code units.
- Queue snapshots share a generation reference. Once that generation has a durable file, saves reuse it with zero content reads, hashes, or serializations. A subsequent assignment creates its own identity and each snapshot retains its generation. The queue service serializes checkpoints and preserves revision ordering.
- A missing, unreadable, or damaged blob leaves its queue item intact. Operations that need the data report a recoverable, non-automatic-retry failure. An explicit retry works after restoring the required data. Existing publication, cancellation, and durable checkpoint behavior remain available on their existing paths.
- When a successful versioned commit gives the store an opportunity to sweep, it can remove its own unreferenced generated blobs and staging files older than seven days. It protects current references and live in-process snapshots. The sweep runs at most daily per store instance. A self-contained legacy backup is outside the sweep. Current-format backups must retain their own copy of the metadata directory.
- Before replacing an existing legacy array, migration checks free space for the legacy copy, new data, and queue staging. It writes and SHA-256 verifies the exact old file at `queue.json.legacy`. An interrupted migration can reuse an existing backup if it matches the still-canonical legacy array. If validation or writing fails, the previous canonical file remains recoverable. An actual write error also goes through the existing queue persistence safety latch.

### Returning to 1.4.1 or restoring a current backup

1. Stop the application and preserve the current profile before restoring anything. For a current-format backup, capture the complete stopped profile, including `queue.json`, `QueueMetadata`, History, LIVE, settings, and relevant workspace or publication journals. Include any referenced media, output, or workspace directories stored outside that profile. Restore the matching set together.
2. To return to the last pre-migration checkpoint, create a separate rollback profile and copy `queue.json.legacy` to `queue.json` there. Use the other saved stores and workspace from the corresponding backup when needed. The legacy file is an exact copy of the original array and includes its original metadata. It reflects the point before the first format change, so later queue changes are absent from this rollback.
3. Keep the current profile for returning to 1.5.0. The legacy array contains everything the old queue reader needs. For profiles created directly in the new format, use a time-consistent whole-profile backup for recovery.

The tests restored a copied envelope and blob set to another profile and verified the exact payloads, ordering, identities, schedules, option snapshots, and extension fields. A separate Release reader built from the `v1.4.1` tag opened the pre-migration copy and verified 350 distinct jobs. Its queue hash matched the original input. The first metadata hash matched both the reference in the migrated profile and the corresponding blob. An interrupted LIVE migration was exercised with both insufficient available space and Windows ACL denial, followed by two successful migration attempts with one LIVE row.

## Measurement method

Windows x64, .NET SDK 11.0.100, Release, ModernFormsNext 1.12.1. Stage3F4Queue supplied the 8- and 350-row fixtures. The mixed fixture used 117 large, 117 small, and 116 absent metadata values. Every measurement group used three fresh processes and copies of the same queue and History inputs, with normal Windows file caching. The existing seven checkpoint scenario adds seven jobs, completes the first, and observes the second reach its durable first attempt. The fixture's executor exercises queue and History and issues no media requests. Real publication and transfer recovery were exercised separately.

The write observer counts payload bytes at the staging file boundary. It includes every successful queue and History stage, each blob stage, and the migration backup stage. A same-volume rename reuses the staged bytes. The sequence creates no other journals or media files. These are logical bytes written, independent of NTFS journal, allocation, and device-level write amplification. The store sizes are the sum of canonical queue, blobs, legacy backup when present, and History, excluding logs and unrelated profile files.

| Input | Queue bytes | History bytes | Queue SHA-256 | History SHA-256 |
|---|---:|---:|---|---|
| 8 | 19,681 | 7,341 | `0daff4aba21ed9e60124dec491e3d58bf486d846b30e64c5f17861878aa7ad57` | `34f1141d4f279ac7b4440e1f021145d90af25ecc73c8277377857f726ee8e994` |
| 350 | 259,738,007 | 2,304,933 | `7b504453538e69567c4ce36121d807eb1a558654f9ff916012ba4c20fde6f2a3` | `5d97020d2e989f9c5bd002f1d4ee49b021d344ed6cb7f3d4bfee6518e497b362` |
| 350 mixed | 87,582,255 | 2,304,933 | `5c839aa6c18ff88d4bb2598212a7007aceb3c53e4bb7e916235cc50aa5df0bd5` | `de371ee74e9dd96c9f7503b65b83704a8d2d7db26f83869f6c2ea20d107f8df4` |

The clock for first access starts after AppServices initialization and ends when the store returns the exact first queued payload. Before the change this is already in memory. After migration the first row of both 350-row fixtures requires one on-demand read of a 415,257-byte blob. The separate Dashboard test covers format parsing. Peak values are process working-set high-water marks.

| Fixture | Start, ms before → after | First access, ms before → after | Start allocations, B before → after | First-access allocations, B before → after | Start peak, B before → after | Peak through first access, B before → after |
|---|---:|---:|---:|---:|---:|---:|
| 8 | 365.62 → 386.25 | 0.34 → 2.15 | 9,003,312 → 9,025,120 | 160 → 4,880 | 68,538,368 → 68,845,568 | 70,209,536 → 70,918,144 |
| 350 | 1,040.90 → 433.00 | 0.36 → 8.65 | 546,475,528 → 15,239,816 | 5,960 → 1,352,752 | 610,426,880 → 75,259,904 | 610,852,864 → 78,876,672 |
| 350 mixed | 623.36 → 418.54 | 0.38 → 7.80 | 200,290,512 → 15,708,440 | 2,896 → 1,367,936 | 261,242,880 → 76,218,368 | 262,483,968 → 78,991,360 |

All six startup groups opened and deserialized `queue.json` once. Blob opens during startup were zero. First access added one file open in the two migrated 350-row groups and zero in the remaining groups. The combined startup and first-access probe recorded one queue deserialization and zero format deserializations.

### Ordinary sequence after migration

| Fixture | Queue stages and History stages | All write bytes before → after | Queue stage bytes before → after | Sequence time, ms before → after | Sequence peak working set, B before → after |
|---|---|---:|---:|---:|---:|
| 8 → 15 | 7 + 1 | 661,082 → 661,096 | 653,298 → 653,311 | 293.33 → 296.16 | 56,844,288 → 57,290,752 |
| 350 → 357 | 7 + 1 | 1,820,986,963 → 6,623,042 | 1,818,681,586 → 4,317,665 | 5,815.46 → 385.24 | 1,150,214,144 → 69,865,472 |
| 350 mixed → 357 | 7 + 1 | 615,896,699 → 8,941,421 | 613,591,322 → 6,636,044 | 2,590.04 → 410.53 | 450,510,848 → 69,742,592 |

The seven newly admitted jobs have small inline metadata in all scenarios. The ordinary sequence writes **zero** blob bytes. Fresh IDs and formatted timestamp lengths account for small byte-count differences between trials.

### First transition and first new large payload

| Isolated operation | Backup stage, B | Blob stages, B | Queue stages, B | History stages, B | Total writes, B | Elapsed, ms |
|---|---:|---:|---:|---:|---:|---:|
| Migrate 350 at a standalone checkpoint | 259,738,007 | 259,038,187 | 541,155 | 0 | 519,317,349 | 4,995.66 |
| Run 350 → 357 directly from legacy input | 259,738,007 | 259,038,187 | 4,317,672 | 2,305,377 | 525,399,243 | 4,547.07 |
| Save one changed large payload after migration, 350 | 0 | 415,258 | 541,155 | 0 | 956,413 | 94.67 |
| Migrate 350 mixed at a standalone checkpoint | 87,582,255 | 86,701,042 | 872,351 | 0 | 175,155,648 | 1,893.60 |
| Run 350 mixed → 357 directly from legacy input | 87,582,255 | 86,701,042 | 6,636,044 | 2,305,377 | 183,224,718 | 1,856.04 |
| Save one changed large payload after migration, 350 mixed | 0 | 415,258 | 872,351 | 0 | 1,287,609 | 86.22 |

The first-payload runs measure the checkpoint after assigning one new generation. The previous generation remains available under the sweep policy. Standalone time includes loading the legacy file before the save. Sequence time starts after the initial load and includes seven checkpoints. The 8-row control continues to write one 19,681-byte legacy array in the standalone checkpoint, without a format transition.

### Persistent footprint

| Fixture | Startup canonical queue before → after, B | Blob bytes after | Legacy backup after, B | Startup store with History before → after, B | End store with History before → after, B |
|---|---:|---:|---:|---:|---:|
| 8 | 19,681 → 19,681 | 0 | 0 | 27,022 → 27,022 | 101,216 → 101,218 |
| 350 | 259,738,007 → 541,155 | 259,038,187 | 259,738,007 | 262,042,940 → 521,622,282 | 262,117,133 → 521,698,490 |
| 350 mixed | 87,582,255 → 872,351 | 86,701,042 | 87,582,255 | 89,887,188 → 177,460,581 | 89,961,382 → 177,536,790 |

The near doubling comes from the retained rollback copy. In the 350-row fixture the versioned queue, its blobs and History occupy 261,884,275 B before counting that copy. The change primarily reduces write amplification, eager allocation, and startup work. The measurements apply to the synthetic fixtures.

## Verification

The build completed with zero warnings and zero errors. The targeted Release run passed 152 cases covering the new format and its recovery, queue admission and storage latches, the Dashboard options path, Batch, Organizer, History, VOD diagnostics, and transfer durability. The process fixture held the child at each of the three metadata checkpoints until the controller terminated the acknowledged PID. Two fresh processes verified the queue IDs, workspace IDs, state, and hashes after each cut. The first two cuts retained the old canonical file. The cut after commitment exposed the new state and new metadata. Resuming from the old canonical file also exercised orphan cleanup after the retention window.

| Process run | Scope | Result |
|---|---|---|
| `process-06.trx` | yt-dlp 2026.12.06, publication, transfers, and replay with a missing queue metadata file | 19 passed |
| `process-12.trx` | yt-dlp 2026.12.12, replay with a missing queue metadata file | 1 passed |
| `process-joined-12.trx` | yt-dlp 2026.12.12, verified media and a second process cut at each metadata checkpoint | 4 passed |

The recovery case moved the metadata file aside following the termination at a verified media rename. The three joined variants first cut another process during a metadata update, checked the expected old or new payload against its SHA-256, then moved the referenced file aside. Each case recovered one History entry and the verified media SHA-256 across the subsequent opens. The loopback origin saw zero requests after termination. A final run of the ten Stage 3F.5 cases passed after adding these joined variants.

The evidence covers an actual Windows ACL denial, an injected low-space budget without filling the volume, same-length corruption, a missing file, directory redirection, publication recovery, old-array rollback, a whole-set restore, and rapid checkpoint revisions. The focused Dashboard case used the ModernFormsNext test host. Physical desktop UI, power-loss recovery, large sustained workloads, and live internet downloads were outside this qualification.

### Reproduction

The evidence folder is `%TEMP%\MTD-1.5.0-Stage3F5-20261215`. It holds the hashed fixture inputs, per-process JSON samples, benchmark medians, build output, and TRX results. The execution policy blocked recursive deletion of 81 reproducible benchmark copies totalling 18,196,366,066 logical bytes. They remain in the temporary evidence folder, with the candidate inventory in `cleanup-manifest.json`. The local process fixture uses the checksum-verified tools from [Stage 3F qualification](STAGE-3F-QUALIFICATION.md) and a loopback fixture server.

```powershell
dotnet build ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
$filter = 'Fixture=Stage3F5|Fixture=Stage3F4Queue|Fixture=Stage3F4Batch|Fixture=Stage3F4Vod|Fixture=Stage3EHttp|Fixture=Stage3EDurability|FullyQualifiedName~QueueRecoveryTests|FullyQualifiedName~QueueBatchTests|FullyQualifiedName~StorageSafetyTests|FullyQualifiedName~OrganizerPathRegressionTests|FullyQualifiedName~OrganizerRecoveryBatchTests|FullyQualifiedName~HistoryRecoveryTests|FullyQualifiedName~HistoryRelinkTests|FullyQualifiedName~InlineOptionsShareDraftValidateAndPersistWithoutEditingStartedItems'
dotnet test $project -c Release --no-build --filter $filter
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3FProcess'
dotnet test $project -c Release --no-build --filter 'Fixture=Stage3FProcess&DisplayName~lost-queue-metadata'

$dll = 'ModernTubeDownloader.Tests/bin/Release/net11.0-windows10.0.26100.0/ModernTubeDownloader.Tests.dll'
dotnet $dll --stage3f4-queue generate $newFixture mixed
dotnet $dll --stage3f4-queue startup $freshCopy startup-trial
dotnet $dll --stage3f4-queue checkpoint $legacyCopy migration-trial
dotnet $dll --stage3f4-queue writes $freshCopy write-trial
dotnet $dll --stage3f4-queue first-payload $migratedCopy first-payload-trial
```

Set `MTD_STAGE3F_EVIDENCE` and the four Stage 3F tool paths before the process run. Optional `MTD_STAGE3F4_EVIDENCE` captures the targeted VOD diagnostic receipts. For measurement, copy the fixture for each run. After migrating, use matching copies of the resulting queue, blob directory, backup, History, and fixture marker. To measure a direct transition, run `writes` on a fresh legacy copy.
