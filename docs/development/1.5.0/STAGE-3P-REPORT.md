# Windows 3P — Create a YouTube skip list

## Result and usage

In Classic or Modern Dashboard, open the command palette with Ctrl+K, select **yt-dlp Expert CLI**, choose a reviewed runtime and select **Create skip list**. Searching for any of the three force-write spellings and activating the result opens the same operation. The editor cannot execute those switches. Enter a public HTTPS YouTube watch URL with only the exact video ID or an equivalent youtu.be URL. Choose **Simulate and add** for each source. Metadata requests can reach the provider. A successful simulation says nothing about local file ownership.

Review the exact line and optional title, uncheck unwanted entries and choose a new local `.txt` destination outside the profile. The window holds up to 20 unique records in first-acceptance order. Closing it clears that selection. Text entry, selection changes, config review and export launch no media utility. A repeated ID still undergoes a fresh explicit simulation. A failed result cannot replace earlier entries. The status area retains recent results.

| Operation | Effect |
|---|---|
| Expert simulation | yt-dlp appends to a private per-run archive. Only validated results enter window memory. |
| Expert export | Creates one UTF-8 text file. It contains selected `youtube ID` lines only. No queue, History or MTD archive writes. |
| Advanced Download Options → Download Archive → import | The existing importer inserts new identities as `Imported` in the named store. Existing verified records remain verified. The 20-entry window limit does not apply to the importer. |
| Normal verified publication | A deliberate **Download a new variant anyway** job can promote the matching identity to `VerifiedPublication`. Cancellation and failure leave imported provenance intact. |

A/B/A/C produced two rows in both shells on both builds with the [local replay](STAGE-3P-QUALIFICATION.md). Fresh yt-dlp processes skipped A and B before extraction and still analyzed D. An independent MTD profile admitted D alone in B/D/A with ordinary skipping enabled. Reimport and reopening retained A's verified job ID and B's imported origin.

## Implementation and limits

- The operation reuses the Expert defaults, signed release lookup, exact-digest lease, cache exclusion gate, process tree and 45-second bound. The child receives a controlled session directory for FFmpeg discovery. No Deno, user config, account, cookies, external plugins, comment extraction, cache reuse, user scripts or arbitrary archive paths enter this command. Both captured streams have a 512 Ki character limit with termination on overflow. A redacted preview replaces the URL and private directory.
- The service canonicalizes a single YouTube identity and requires a successful, untruncated response. The public VOD checks cover the player ID, provider, availability, live state, type and returned watch URL. Each selected format ID must occur in the reported format IDs. Simulation never verifies playback. The app declines flat rows, playlists, searches, channels and active or upcoming live streams. Public sites can withhold usable formats in the absence of a JavaScript runtime.
- A fresh reservation allows the native append while blocking deletion. The reader verifies regular file attributes, final path, single link, same file identity, length and the exact expected bytes before accepting the decoded row. Missing, empty, malformed, oversized, changed or additional records fail closed. No URL-only fallback exists. An edit cancels the in-flight selection before the UI commits the response.
- Export uses checked indices into immutable values. A single operation gate prevents overlapping execution and publication. A held directory chain, fresh adjacent stage, flush, exclusive identity and content recheck, and no-replace handle rename protect the visible destination. No recursive cleanup or automatic restart operation is registered. See [file operations](EXPERT-CLI-FILE-OPERATIONS.md) and [recovery](DOWNLOAD-ARCHIVE-RECOVERY.md).
- Ordinary playlist previews previously looked up archive badges only for search. The bounded change applies the active named skip policy to canonical YouTube positions in the regular preview. Switching to download again clears exclusions. With a stop active the hit stays in the queue for the existing ordered barrier. No archive schema, job schema, completion rule, Batch, Remote, LIVE, extension, PWA or automation permission changed.

## Baseline and accounting

The local changes are split into characterization (`187e955`), native qualification (`e7d99e6`), private file handling and argument policy (`73f87bc`), localized controls and replay (`3920421`), and playlist preview and provenance (`20d730e`).

The existing checkout was clean apart from the pre-existing untracked maintenance instructions and 1.4.1 publication report. Starting HEAD on `work/1.5.0` was `d9df89177e063fd9324a51ba10ac738f80e03561`. Local 3O history includes `dc778c4`, `3461ab4`, `24d081f`, `1b241ae` and `d9df891`. Both `master` and peeled `v1.4.1` remain at `adb46a5961c69d270e4ed872e0a6cd383981b493`. Issues #108, #110–112, #114, #118 and #119 were reviewed read-only. No publication or framework, Android or other checkout work was involved.

The pre-change tests in `187e955` demonstrated an important distinction. Expert rejected all three spellings and archive-path controls directly and through config review. The legacy tokenizer accepted them, despite the intended separation of managed archive paths. Ordinary Expert simulation wrote nothing. The raw tokenizer now rejects these canonical groups including aliases and resolved abbreviations. Existing managed settings and import semantics stay intact.

| Registry measure | After 3O | After 3P |
|---|---:|---:|
| Public groups / spellings | 250 / 317 | 250 / 317 |
| Integrated, including partial | 177 | 178 |
| Managed partial subset | 43 | 43 |
| Earlier scoped behavior | 32 | 32 |
| Pending | 24 | 23 |
| Unavailable | 17 | 17 |

Only `--force-write-archive` moves to `expert-local-reviewed`. Both alternate names share that group. The fixed native effect, complete export, fresh-process skip controls and MTD import are the basis for this scoped classification. No additional credit for simulation, archive enablement or disablement. [Implementation overlay](YTDLP-OPTION-IMPLEMENTATION.json) · [Generated ledger](YTDLP-OPTION-PROGRESS.json)
