# Windows 3Q · Choosing a SponsorBlock server

## Result and use

Windows Downloads can use a locally saved SponsorBlock origin for one approved public YouTube video. This is a partial managed implementation of `--sponsorblock-api`. [The qualification record](STAGE-3Q-QUALIFICATION.md) separates the unmodified yt-dlp experiments from the files published by the Windows application.

1. In Classic or Modern Dashboard, analyze the video. Open Downloads → Advanced → SponsorBlock, or search for `--sponsorblock-api`.
2. Leave the default entry for native processing. For a custom service, enter a local name and a public HTTPS origin and save it. Replacing a profile invalidates previous grants. The picker shows the selected origin. Review the disclosure before granting access.
3. Choose Mark or Remove and enter comma-separated categories, for example `sponsor`. For Mark, try `Test %(category)s`. For Remove, explicitly approve re-encoding. Approve access for this job and apply. Add the video to the queue. A second variant of the same ID still requires the existing duplicate review.
4. To keep full media on a failed lookup or rejected response, select the separate opt-in before approval. Otherwise the job stops with an error and can be retried manually. A retry may query the approved server again before publication. Delete the profile to revoke future requests. A changed or revoked profile requires a fresh approval and new job. No fallback to a different service is automatic.

Off wins over the selection. The selection applies to one admitted job. Opening the form, editing fields, saving a profile and choosing a different entry do not query SponsorBlock. No global setting changes. No second queue or resident service.

## Starting point and review

The existing `work/1.5.0` checkout started at `af2524d800fcc38a7195e26dfce293a9e46ae4ef`. Its local 3P history contained `187e955`, `e7d99e6`, `73f87bc`, `3920421`, `20d730e` and `af2524d`. The untracked AGENTS.md and 1.4.1 publication report were preserved. No new worktree. Both master and the peeled v1.4.1 tag pointed to `adb46a5961c69d270e4ed872e0a6cd383981b493` for the independent hotfix line. Reviewed open issues #108, #110–113, #116, #117 and #119 without changes. No Android, framework, tag, remote, PR or release changes.

The initial Windows tests covered defaults, preset resolution, explicit Off, categories, bounded title fields, ordinary Mark and Remove, raw arguments and Expert restrictions. `DownloadPresetLibrary.Resolve` applies job overrides over a named preset and global defaults. `YtDlpPostprocessPolicy.ResolveSponsorBlock` gives explicit disable priority. `YtDlpDownloadService` adds active categories to the combined media invocation and requests embedded chapters for Mark. The ordinary Mark path requires explicit MKV. Ordinary Remove keeps its experimental warning. Title and disable switches belong to the typed post-processing policy. The baseline was 17/17 before production edits.

The 3B.3 documentation described a default-only endpoint and left live SponsorBlock qualification open. That matched the checkout. The controlled experiments add important detail. Native lookup happens during after-filter processing even in a simulation with active categories. A failed operation may leave a full private media file. Neither presence nor duration alone proves a correct cut. No existing default-service regression was inferred from the historical scope. The 3J.1 publication checkpoints, 3N.1 verified streams, 3O comment repair and 3P archive provenance were retained.

## Execution and trust boundaries

- `SponsorServers` stores names, canonical origins and random revisions in a small atomic local file. `SponsorSelection` validates the narrow route. `SponsorGrant` binds it to the admitted media and user. See [schema 13](YTDLP-JOB-SNAPSHOT-MIGRATION.md). The native job has Off, no sponsor title and no custom URL.
- `DownloadJobExecutor` first completes any existing publication. Otherwise it validates the snapshot and public source identity, checks the active archive and resolves the approved revision. The media invocation uses a credential-free network intent and `b[ext=mp4][vcodec^=avc1][acodec^=mp4a]`. The complete source is probed before segment lookup. The server revision and route are checked again at lookup.
- Native forwarding could send a source header to the segment endpoint. The standalone experiment reproduced this with a synthetic header. MTD uses a separate, bounded HTTPS GET for skip actions only. The request sends a short hash prefix, service, categories and action type. Timing and IP are observable. The response is untrusted. [Network and privacy](YTDLP-NETWORK-PROFILES.md) lists the routing and size limits.
- Full case-sensitive ID selection tolerates a foreign record before the match. A nonempty response with no match or more than one matching record is rejected. Matching rows require the approved category, skip action, positive reference duration within 0.5 s of the source and a finite in-bounds interval of at least 0.1 s. Exact duplicates collapse. Overlaps and a remainder below 0.1 s are rejected. There is no native one-second edge extension. Server descriptions are never used as labels, paths or instructions.
- Mark uses the existing FFmetadata writer and verifies every chapter and title after remux. Remove calls the shared FFmpeg trim/concat pipeline with H.264 and AAC encoding. The source must have one H.264 video and one AAC audio stream, no embedded chapters and a measured duration within one second of the reviewed metadata. Result duration and individual stream lengths are checked within 150 ms, chapter boundaries within 2 ms. The offline qualification applies tighter independent sample checks.
- [Publication and recovery](ARTIFACT-PUBLICATION-AND-RECOVERY.md) preserve verified inputs and protect existing outputs. A confirmed terminal result is recorded only after publication. JSON repair and a completed publication replay have no segment lookup.

The origin is absent from imported presets, raw arguments, Expert config and aliases. The approval UI is available only in the single analyzed local video form. Existing Remote, browser, PWA, automated Batch, schedule, LIVE and playlist paths do not acquire a grant. No corresponding clients were added. Local approval cannot secure a Windows account already executing hostile code.

## Limits and accounting

Only public ASCII HTTPS DNS origins on port 443, one complete MP4 of at most two hours, skip categories, and at most eight matched rows are supported. No private services, proxy transport, POI, free-form chapters, arbitrary URL paths, audio-only outputs, ranges, simultaneous splits, joined playlists or embedded subtitles. The approved selector can yield lower resolution than a separate-stream download. Remove needs CPU time and workspace for a re-encoded file. No public deployment, real account or physical desktop was required.

The checked 3P ledger had 250 public groups and 317 spellings. The change moves only `--sponsorblock-api` from pending to `managed-partial`. The integrated total moves from 178 to 179, including 43 to 44 partial groups. Prior workflows remain at 32, pending moves from 23 to 22 and unavailable remains at 17. No second credit for modes, title or disable. See [capability status](YTDLP-CAPABILITY-COMPLETION.md).
