# VOD retry and resume

## Managed transfer in 1.5.0, step 03

An explicit single-file desktop job may opt into 0–20 HTTP retries per file and 64 KiB–64 MiB chunks on the verified direct route. A single-object TS HLS playlist with contiguous byte ranges permits 0–20 retries per range. HTTP chunks and HLS ranges require consistent 206 responses and a strong ETag. HLS restarts from the beginning after interruption. The queue checks the saved policy identity and destination job settings again before use. Applying a preset or reopening an older job does not activate dormant values. See the [transfer evidence and exclusions](ytdlp-03/transfer.json).

## Earlier native transfer evidence

[3R.2 segment continuity](STAGE-3R2-REPORT.md) keeps interrupted HLS and DASH attempts separate. Retain the old attempt and start a manual retry at the first required object, including initialization. The saved Continue choice never authorizes reuse of native fragment files. The single-object HLS range path has no resume receipt. A range contradiction remains fatal with skip enabled. A native download that succeeds with explicit missing-fragment permission remains Partial and cannot confirm the archive.

The Windows worker starts native VOD in a fresh attempt and retains old partial files. [3E.1](YTDLP-TRANSFER-INTEGRITY.md) permits verified direct HTTP continuation under explicit conditions. [3R.1](STAGE-3R1-REPORT.md) covers an extractor default that could split a single native download even with retry and continuation disabled. The Stage 3C observations below describe the earlier behavior and saved schema.

Typed retry counts range from 0 to 20 for HTTP, fragments, and file access. One delay per scope is allowed using a fixed number of seconds, a bounded linear sequence, or a bounded exponential sequence. The accepted scopes are `http`, `fragment`, `file_access`, and `extractor`. For example, `http:2; fragment:linear=1:4:1; extractor:exp=1:8:2` uses seconds and a maximum delay of 60 seconds. Infinite counts, repeated scopes, and unbounded sequences are rejected. Cancellation continues through the existing process owner.

Setting any typed retry count or delay disables automatic whole-job retries for that job. Manual retry remains available through the existing queue entry. The authentication provider keeps its separately bounded consent and refresh behavior. Legacy jobs retain the existing queue retry policy. The legacy guard rejects explicit infinite retry counts on managed invocations while keeping saved argument text available for review.

A resumable typed workspace is selected by the job session, source identity, format selection, range, and frozen snapshot. The saved source and conditions contribute to an internal hash. Before launching the native downloader, the worker records the exact yt-dlp digest in that workspace and uses it to constrain later runtime selection. An unbound nonempty workspace, corrupt binding, or unavailable bound runtime fails closed and leaves partial bytes in place. By default, cookie-backed typed transfers use a fresh workspace for each attempt because current credentials may differ.

The workspace binding confirms job and tool compatibility. Native resume currently owns byte ranges and fragment state. MTD does not independently bind the partial bytes to a strong origin validator or hash every partial fragment. Qualification for origin mutation at the same URL or externally altered partial data remains open.

`--no-continue` and `--no-part` disable reuse. `--no-force-overwrites` has the stronger existing MTD equivalent `--no-overwrites` for the native workspace. Final destination conflicts are managed by the publication layer. LIVE has an independent workspace and recovery policy.

FFprobe verifies the artifact's format and streams. It does not prove that fragment delivery was complete. Even if the native process succeeds, allowing missing fragments marks the result as potentially incomplete and makes verified archive enrollment unavailable. Stage 3C journals persist partial status alongside the artifact receipt.
