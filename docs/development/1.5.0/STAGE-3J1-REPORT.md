# Stage 3J.1 — Windows playlist join storage

The shared Classic and Modern **Join into one file** dialog reviews an ordered selection of 2–53 parts. It shows the selected count, duration, input size, estimated bytes still to download, and free, required and committed space by volume. Verified local sizes come from the primary receipts. Pending sizes come from available playlist estimates. Unknown amounts remain visible. Review again after changing the destination. The selected positions, order and variants stay in the dialog.

The completed-import picker uses 50-position pages over the available canonical rows. It retains inclusion and variant choices when changing pages. Moving a selected row across a page boundary changes its position in the same list. Only approved parts enter the persisted queue job.

## Space and publication

Let `S` be the bytes in the approved primary files and `R` be the estimated joined size, with a mux overhead allowance of the larger of 1 MiB and 2% of `S`. These estimates are in addition to the originals. The worker requires approximately `S + R` on its work volume and an additional `R` on the destination when it must copy. A shared capacity pool combines allocations and applies the queue's 64 MiB free-space floor once. It accounts for outstanding join allocations, known active VOD transfer estimates and publication copies within the current application process. The preview also adds estimated final space for missing downloads to their volumes and reports those bytes separately. The downloads still run through their normal queue and storage checks.

The work and destination folders are bound to their Windows volume identities. Adoption requires a verified file identity and the same fixed NTFS volume. After output verification, the queue checkpoints the prepared filename, length, SHA-256 and duration. The publication journal records the file identity and staging name before adoption. A handle-based rename moves that file onto the journal's staging name without allowing replacement. The journal verifies file identity and digest on replay, and the final rename still refuses an existing filename.

When adoption is unavailable, the publisher checks the measured length against current destination space, copies to a journal-owned staging name, flushes it and verifies its bytes. The worker refreshes space before FFmpeg and publication. A transient commitment from another job permits explicit retry after that job releases its reservation. Actual insufficient free space uses the existing queue storage recovery. The worker cleans the current session's known scratch names after completion or before rebuilding an unfinished attempt. It keeps a prepared file or its journal-owned staging name when retry needs it.

## Effective limits

| Limit | Stage 3J | Stage 3J.1 |
|---|---|---|
| Approved parts in one join | 2–20, enforced in the model and UI after qualification | 2–53, enforced after testing 21 and 53 real compatible clips |
| Positions displayed for a completed import | Dialog refused more than 200 | 50 positions per page with access to later pages |
| Sum of verified input bytes | 64 GiB | 64 GiB, checked with overflow-safe arithmetic |
| Sum of source durations | 4 hours | 4 hours, verified from the actual media |
| Local work while preparing and publishing a new join | 15 minutes | 15 minutes |

These are separate from the 50,000-position flat preview and 20-entry format-check batches. Only ordinary playlists and compatible MP4 with H.264 SDR yuv420p and AAC remain in scope. Native multipart behavior, other containers, transcoding, chapters and extra streams remain outside the managed route. All 250 public option groups and 317 spellings remain accounted for. `--concat-playlist` remains the same single **Scoped**, **managed-partial** group. [Qualification](STAGE-3J1-QUALIFICATION.md) · [Capability register](YTDLP-OPTION-PROGRESS.json)
