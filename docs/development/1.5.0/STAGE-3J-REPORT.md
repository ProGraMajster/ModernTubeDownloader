# Stage 3J — Windows playlist joining

## Workflow

In the Classic Downloads view or Modern Dashboard, open an ordinary playlist, select the desired positions, and choose **Join into one file** in the shared preview. Arrange the selected parts with **Move up** and **Move down**. The review shows each ordinal, title, source state, available verified variants, and the planned filename and destination. It shows the full source path for the selected local part. Choose **Check files**, then approve the plan using **Join into one file**. The normal **Add selected** path continues to create separate downloads.

To join existing results, open the actions menu on a completed playlist item in the queue, choose **Join into one file**, and include the desired positions from that import. Reopening the playlist can also offer verified matching History results. Use **Playlist join plan** on the queued join to inspect the saved order and current state. Only the approved source jobs may transfer media. The join runs locally with the application's FFmpeg and FFprobe.

## Queue and files

- The canonical queue writes the job and any newly admitted dependencies in one checkpoint. A small versioned manifest binds position, playlist identity, media ID, exact URL, source job identity, variant when available, and primary artifact size and SHA-256. A waiting join does not obtain a worker slot. Running, failed and interrupted jobs remain in the existing queue lifecycle.
- Existing verified primary files are reused after validation. If Organizer relocates a verified primary, the canonical History reference supplies its new path. A mismatched digest, missing file, archive-only match, cancelled dependency, rejected filter, exhausted limit, duplicate or known absence of formats blocks the affected part. The operation retains the whole selected sequence when retried.
- The worker copies verified inputs into a private operation directory using generated names. FFmpeg reads only those names from a generated local concat list. The service verifies the complete result before the journal publishes one additional file using collision-safe rename or failure. History keeps the source entries and one joined entry. The join creates no Download Archive entry.
- On recovery, the worker checks the publication journal before resolving inputs or running FFmpeg. A verified renamed output can be recovered as-is. A failed or interrupted attempt with no publication journal revalidates the original approved files. A cancelled join leaves the sources and independent downloads in the queue.

## Supported scope

The managed route accepts 2–20 parts from one complete ordinary playlist. The inputs are MP4 with one H.264 SDR yuv420p video stream followed by one AAC audio stream, with compatible properties. The workflow rejects chapters, extra streams, unsupported dispositions and stream side data. Source files keep their tags and chapters. The joined output uses stream copy without source tags or new chapters.

Inputs total at most 64 GiB and four hours. Local media processing has a 15-minute deadline. Copying verified inputs and staging the result requires free space of approximately three times the source bytes on a shared volume, or two times in the work area plus one time at the destination on separate volumes. Space is checked before work and at publication. The destination path is limited to 240 characters before collision suffixes. The completed-import picker accepts at most 200 positions for review.

Legacy History can reuse an existing verified primary receipt or an existing primary SHA-256 and length. Entries without comparable verification need a new verified result. An archive hit cannot stand in for that receipt. The managed route leaves native `multi_video` defaults, single-item rename behavior, transcoding and other containers to separate work.

## Capability register

| Inventory | After 3I | After 3J |
|---|---:|---:|
| Public groups | 250 | 250 |
| Public spellings | 317 | 317 |
| Integrated | 167 | 168 |
| Integrated with partial scope | 35 | 36 |
| Prior baseline routes | 32 | 32 |
| Pending implementation | 34 | 33 |
| Unavailable | 17 | 17 |

Only `--concat-playlist` changed. Its route remains **Scoped** and its status is **managed-partial**. [Qualification](STAGE-3J-QUALIFICATION.md) · [Capability register](YTDLP-OPTION-PROGRESS.json)
