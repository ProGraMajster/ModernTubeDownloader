# Thumbnail retention on Windows

The [thumbnail service](../../../ModernTubeDownloader/Services/ThumbnailCacheService.cs) owns the cache for
[#82](https://github.com/ProGraMajster/ModernTubeDownloader/issues/82). The
[retention implementation](../../../ModernTubeDownloader/Services/ThumbnailRetention.cs) shares the same
inventory and deletion checks with [#126](https://github.com/ProGraMajster/ModernTubeDownloader/issues/126).
Maintenance clients should call the service instead of deleting paths themselves.

## Desktop maintenance

Open the command palette with its configured shortcut (Ctrl+K by default) in
Classic or Modern. Choose **Thumbnail storage**. Enter a limit in MiB and
choose **Save** to change the policy. The policy governs subsequent admissions.
Saving a limit does not execute a cleanup plan. The default is 256 MiB.

Choose **Review cleanup** to count cached originals and notification images,
other files, candidates, skips, logical byte totals and elapsed time. The
notification count is included in storage. Counts classify filenames for
inventory. Only revalidated ownership receipts authorize removal.
Check the result and use **Remove reviewed files** to confirm the bounded
batch. A partial result can require another review. Cancellation does not
undo already completed removals. The cache owner checks each target again
before marking the pinned file for deletion. A changed budget, cancelled
confirmation or used plan requires a new review. This page does not manage
downloads, History, tools or third-party files.

The `cache1.trx` Release selection passed 64 tests including command-palette
entry in both shells, a narrow 200% window, 0 and 4096 MiB, failed settings
save, delayed confirmation, protected notification images, readers, skipped
entries, restart and explicit confirmation. No user cache was tested.

## Policy

| Setting or resource | Behavior |
| --- | --- |
| `thumbnailDiskBudgetMiB` in the profile's `settings.json` | Defaults to 256 MiB for new and existing profiles. Loading and saving clamp integer values to 0–4096. The running service reads the current value for each admission and review. |
| Zero budget | Disables disk reads and new persistence. Memory display and explicit exports retain their own policies. A maintenance review can offer all eligible originals. Changing the setting alone does not erase the cache. |
| Original images | Admission reserves the complete size including a 128-byte receipt. The first write after startup or an inventory refresh checks for originals unused for 30 days. Under pressure it considers least-recently-used originals first. If safe eviction cannot make enough room, the decoded result remains usable without a new disk entry. |
| Windows notification PNGs | New PNGs fit both the aggregate budget and a 25% sublimit. Images remain pinned across shutdown, restart, original eviction and budget reductions because the application has no acknowledgement of the last Windows reader. On collision, congestion or capacity exhaustion a new notification can use text alone. Lookup never downloads an image. |
| UI and export | The existing default 32 MiB decoded LRU, four workers, caller-owned display copies, 12 MiB response limit, dimension and pixel checks still apply. The image-display setting remains independent of explicit export. Protected callers must omit the image URL before any automatic request. |

Memory hits update only an in-process recency index. A successful owned disk read also refreshes
the file timestamp when writable. A notification lookup leaves its source and PNG timestamps alone.
Inventory runs on initial publication, after six hours on a later publication, and during an explicit
review or execution. A memory or disk hit does not enumerate the cache. Original publication runs on
the existing background workers. A synchronous first notification publication can initialize the
bounded inventory and will skip publication if another writer holds the lock.

## Ownership and maintenance

Each original stores the format tag, directory and file identities, a digest of its expected name,
the payload length and a SHA-256 digest in the same file as the encoded bytes. The name uses the
URL digest. The receipt contains no URL, query string or authentication value. A private, exclusive
staging handle publishes by rename without replacement. Failed staging removes only its own handle.
A damaged entry can use one separate repair slot. Legacy `.img` files remain readable and are never
replaced or reclaimed. User exports, unknown names, temporary files, nested directories, reparse
points, hard links and files with mismatched receipts are ineligible for removal.

1. Await `InspectDiskAsync` for a dry run. The review reports budget, accounted storage, its pinned
   notification portion, unmanaged bytes, eligible count and bytes, oldest eligible use,
   skipped items, completeness and elapsed time.
   Matching names count conservatively against capacity even when their content cannot be verified.
   Only verified candidates count towards the proposed savings.
2. Pass the original review to `ApplyRetentionAsync` after confirmation. A review is bound to the
   service, directory identity and budget. The owner enumerates again, checks for continued need,
   pins the local path components and reopens candidates with exclusive access. It rechecks file
   identity, single-link status, current use, size and digest before marking that handle for deletion.
   A new occupant of the same name cannot inherit the original approval. A used plan cannot be replayed.
3. Use the resulting reclaimed file count, byte count and skipped item count. An incomplete result can require a
   fresh review. Each pass considers at most 16,384 top-level entries, approves at most 1,024 candidates
   and limits candidate validation to 128 MiB of sampled file data. Oversized inventories block writes
   and deletion. Locked, changed and denied items can leave the profile above a newly reduced budget.
   Disposing the service cancels ongoing maintenance and invalidates outstanding review requests.

## Evidence

The Windows .NET 11 Release run on 2026-12-24 used a working tree based on `6596f8b`. The initial
integrated report `%TEMP%/MTD-1.5.0-Stage3W-Q1/joint1.trx` contains 33 passing cases across
`ThumbnailRetentionTests`, `ThumbnailCacheServiceTests`, `ThumbnailToolTests` and
`HistoryRowLifetimeTests`. The wider report also records a separate Web Remote failure.

The [synthetic benchmark](../../../ModernTubeDownloader.Tests/ThumbnailRetentionTests.cs)
`LargeSyntheticMaintenanceRecordsMeasuredBytesAndElapsedWithoutRescanningHits` creates 2,048 unique
keys with a 68-byte PNG and the receipt per file in an isolated temporary profile. Thirty-two disk
hits leave the scan count at one. The benchmark halves the budget, evaluates a dry run, applies the
review, and independently sums file lengths before and after the operation.

| Run | Fill | Inspect | Apply | Before | Retained | Reclaimed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| joint1 | 2,947.38 ms | 183.42 ms | 250.65 ms | 401,408 B | 200,704 B | 200,704 B |

These are elapsed times and logical file lengths from a bounded synthetic workload. Allocation units,
free volume space, physical Windows notification display and a real user library were outside this
measurement. The fault fixtures inject a late disk-full error, exercise Windows ACL denial, hold an
active reader, create a hard link and a junction, and replace a reviewed path with the same bytes
under a different file identity. Separate tests reopen the service with network access denied after
eviction and repair. Network-route privacy qualification belongs to the [3U.1 matrix](STAGE-3U1-QUALIFICATION.md).
