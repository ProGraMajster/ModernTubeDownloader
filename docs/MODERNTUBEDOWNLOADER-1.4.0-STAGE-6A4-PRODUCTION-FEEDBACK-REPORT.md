# ModernTubeDownloader 1.4.0 — Stage 6A.4 production feedback

The development baseline was `10dd124090301bd1f0fa719904ccb407e349daa8`, with both Stage 6A.3 post-merge runs complete. The supported framework remains ModernFormsNext 1.12.1. Stage 6A.4 targets development `1.4.0-dev.1`. The production report concerns stable `v1.3.2`. [Development push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47178539001) · [Integration PR](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21)

| Issue | Production observation and confirmed implementation cause | Slice |
| --- | --- | --- |
| [#63](https://github.com/ProGraMajster/ModernTubeDownloader/issues/63) | Nearly 9 GB reported under Tools, including roughly three yt-dlp and ten FFmpeg versions. Installed versions have separate directories, with temporary staging cleanup and no historical retirement policy. | [A · Tool lifecycle](https://github.com/ProGraMajster/ModernTubeDownloader/pull/67) |
| [#64](https://github.com/ProGraMajster/ModernTubeDownloader/issues/64) | Editing a destination after analysis cleared results and selection. The destination change handler invalidated the entire Organizer plan. | [B · Destination revalidation](https://github.com/ProGraMajster/ModernTubeDownloader/pull/68) |
| [#65](https://github.com/ProGraMajster/ModernTubeDownloader/issues/65) | The previous result view selected at most the current 40 entries. Large verified lists required a repeated action on every page. | [C · Organizer workspace](https://github.com/ProGraMajster/ModernTubeDownloader/pull/69) |
| [#66](https://github.com/ProGraMajster/ModernTubeDownloader/issues/66) | The Organizer had a Missing status. Batch Import had parsing and durable admission. Their normal paths did not hand off a reviewed subset of missing variants. | [D · Missing media and Batch handoff](https://github.com/ProGraMajster/ModernTubeDownloader/pull/70) |

These issues extend #9, #12, #24 and #28. Their prior performance, History, path and recovery work retains its own acceptance scope.

## A — Tool ownership, retention and storage

The manager durably publishes active and pending state. Pending activation verifies the managed executables before switching the active reference. FFmpeg and FFprobe share package ownership. The active installation, previous verified active version, pending installation, installations of a leased tool, recovery and custom paths are protected. New managed versions record their actual staged payload names, directories, lengths and SHA-256 digests. Legacy directories without such proof are inventoried and kept.

Automatic maintenance runs after staging/activation at safe boundaries or in the background. It uses the same manager serialization as installations and a gate shared with lease admission. The Windows deletion path checks normalized ancestor and final handle paths, rejects reparse points, verifies owned bytes and removes empty directories only. A changed or unknown entry blocks removal of that installation. A locked package is skipped and can be retried. A failed or uncertain state checkpoint prevents cleanup. Settings shows the active, prior and pending reasons, version sizes and estimated recoverable bytes. Manual confirmation is limited to the reviewed candidate set.

The ten-version FFmpeg fixture used tiny payloads to model the reported version count. Eight obsolete pairs accounted for **200 logical bytes** and were cleaned after resolving the simulated lock. Active and prior pairs were preserved, an unproven legacy directory was retained and verified tool acquisition still succeeded. Separate tests exercised deferred activation under a lease, a blocked state checkpoint and a junction inserted after manual review. These measurements do not establish free-space savings on the production profile or ownership of its old packages. [Retention design](development/tool-retention.md)

## B — Source analysis and destination state

Source outcomes, stable row identities, candidates, explicit candidate choices and companion fingerprints survive destination edits. The existing Organizer gate validates drives and paths, reprojects file destinations and detects cross-list collisions and Already Organized state. Space checks account for required copies and cross-volume moves. The form only publishes the current edit and preserves the visible page, filter and still-eligible selection.

A target change revokes approval immediately. An invalid target leaves the verified source evidence available and the move disabled. Source changes still require analysis. Before a move the original service verifies selected IDs, paths, canonical records and file fingerprints and writes the normal Organizer journal. The isolated test injected a collision, an invalid target and an edited source file. Native volume interruption and accessibility remain release qualification. [Destination revalidation](development/organizer-destination-revalidation.md)

## C — Workspace and bulk review

The shared workspace groups list and path setup, analysis, summary filters, a paged result table, source/target locations and a technical inspector. It supports the current page, all verified entries, active filter, selected list and clearing the selection. Move All uses the same review as Move Selected. The review shows records, file count, logical bytes, target directories and exclusions with reasons. The same canonical journal owns moves, recovery and Undo.

The 100-item TestHost scenario showed 84 verified recordings and 168 files in one review, then cancelled without changes. Separate tests enumerated 100, 1,000 and 10,000 candidates and preserved the 40-row visual limit at 100%, 150% and 200% text scale. The screenshots use synthetic media in an isolated TestHost. [Bulk review details](development/organizer-bulk-workspace.md)

![Modern dark Organizer with synthetic results](stage-6a4/organizer-modern.png)

[Classic light Organizer](stage-6a4/organizer-classic.png)

## D — Scoped missing-media handoff

The Organizer action reviews absence within the chosen folder scope and checks known History and queue entries, including quality, container and time range. Missing and uncertain results remain distinct. A skipped relevant directory, unknown source identity or unreadable canonical records blocks claims of absence. Ambiguous matches and unavailable matching records are excluded. Explicit variants are evaluated using their evidence independently of the source ID.

The user sees the per-list destinations, effective option groups and existing preset names. Before preparation, the Organizer rechecks the source scope and the reviewed candidates. Batch receives only the eligible subset using its existing commit and recovery path. It preserves row order, per-list destinations, preset snapshots and source identity provenance. Derived Batch IDs are deterministic. Preparation saves paused sessions and leaves queue state unchanged. A retry reopens committed sessions without duplicating them.

The isolated regression covers multiple lists, distinct variants, a queued match, preservation of a selected time range and named preset after reopen, unresolved source identity and files appearing between review and preparation. The shared UI test prepares only the 16 missing rows from the 100-item fixture. Actual provider and offline volume acceptance remain separate. [Missing handoff design](development/organizer-missing-media.md)

## Verification and integration

| PR | Qualified source head or candidate | Hosted checks |
| --- | --- | --- |
| [#67](https://github.com/ProGraMajster/ModernTubeDownloader/pull/67) | `228863a` · merged as `429c549` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47191985508) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47191998775) |
| [#68](https://github.com/ProGraMajster/ModernTubeDownloader/pull/68) | `6a891d2` · merged as `5e68d5c` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47192970462) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47192989763) |
| [#69](https://github.com/ProGraMajster/ModernTubeDownloader/pull/69) | `0912063` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47193864035) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47193880073) |
| [#70](https://github.com/ProGraMajster/ModernTubeDownloader/pull/70) | `8c3eebc` functional source | [Current checks](https://github.com/ProGraMajster/ModernTubeDownloader/pull/70/checks) |

The local Release selections covered 27 tool/Settings/locale cases, the two destination-revalidation evidence cases, 18 workspace cases and 265 combined Organizer, Batch, History, queue, preset and locale cases. The final 16-case selection also exercised the inserted junction and the visible details panel. Test selections overlap. Hosted qualification and normal integration use the exact current candidate and require its resulting source tree to match.

The intermediate post-merge runs for A stopped at the repository hygiene check. The scanner read all available refs and found the two Organizer screenshots on the C branch before their reviewed hashes were present on development. The archived result is retained. The candidate for C contains the exact hashes. The scanner and tests stay enabled. [Intermediate failing check](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47195598976)

## Known limitations

The actual 9 GB production directory and physical free-space delta were unavailable. Real media, physical DPI, accessibility and native volume loss remain in the release checklist. The production user again reported the automatic taskbar hiding problem. Its native qualification remains open under #8. Stage 6A.4 introduces no framework or taskbar changes and publishes no release. [Taskbar follow-up](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8#issuecomment-7391190285) · [Release checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)
