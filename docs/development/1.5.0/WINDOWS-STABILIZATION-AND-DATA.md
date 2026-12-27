# Windows 1.5.0 development notes

This branch is work in progress. The following changes build on the 1.5.0 architecture and tool integrations. No release, installer or update channel is produced here.

## Stabilization

1. VOD recovery can finish publishing an existing result after an interruption. Archive export stages a complete document before publication. Link analysis classifies failures without exposing provider diagnostics. Playlist selection, queue estimates, option search and Web Remote input gained regression coverage.
2. LIVE reconciles published parts with the session and History after restart. A pending Web Remote receipt can be reviewed without submitting the URL a second time. Playlist admission checks the source again before enqueueing. Queue persistence, disk reservations and command palette layout have additional controls.

## Tool options

The [option register](YTDLP-OPTION-IMPLEMENTATION.json) and [coverage matrix](ytdlp-03/COVERAGE.json) distinguish the supported subsets from unimplemented behavior. The 56 partially implemented groups and four pending groups remain open. Local test identifiers in the matrix refer to development qualification runs. Machine-specific evidence, browser profiles, tool distributions and raw output are kept out of the repository.

See the individual tables for [selection](ytdlp-03/selection.json), [transfer](ytdlp-03/transfer.json), [access](ytdlp-03/access.json) and [expert options](ytdlp-03/expert.json). The desktop support action opens Ko-fi above Help and follows the existing localization and DPI rules.

## User data

Both Windows shells expose three actions through **Settings → Data**.

* **Disk space** inventories known application stores. Review the categories and estimated logical bytes, then confirm the selection. Owners repeat the checks before deleting files. Locked, replaced, unrecognized and recovery files stay in place. Actual free space can change independently. The default disk budget for thumbnails is 256 MiB. The decoded memory limit remains 32 MiB. Notification PNGs stay protected when Windows cannot confirm they are no longer in use.
* **Saved lists** accepts public YouTube playlist IDs starting with PL and channel IDs starting with UC. Save the address and refresh to establish the first complete baseline. Refresh again to compare source changes and local evidence. A failed or partial scan keeps the previous complete snapshot. A removed source item never deletes a local file. Reviewed selections go through the existing paused Batch workflow.
* **Profile backup** lets you select categories and a directory. Automatic backup is off by default. When enabled it runs inside the application every 1–365 days, with configurable retention of 1–100 copies. The default is five. A newer verified backup must cover all categories of an older backup before retention can remove it.

### Watching a source

Enable monitoring explicitly for each source. It runs only while the application is open and initially sends notifications only. Automatic queue admission requires separate approval of the source, quality, preset, output location and limit. Only new, unambiguous public VOD entries are eligible. The first complete scan never downloads the existing list. The queue pause, storage latch and previous download evidence still apply. The monitor does not acquire credentials or start LIVE recordings.

Each scan defaults to 5,000 new items and 120 seconds. Pages hold up to 500 new rows. Sources over 50,000 rows stay incomplete. Boundary checks reduce the chance of mixing changes across pages. A change inside an earlier page may remain undetected until another full scan.

### Restoring a profile

Keep backups private. The versioned archive is **unencrypted** and may include local paths and titles. Checksums detect changes but do not prove who created the archive. Media, credentials, private headers, raw provider metadata and nonportable settings are excluded. Review excluded items and reconfigure local credentials, network and tool settings as necessary.

Open a trusted backup and review the selected categories, dependencies, conflicts, path differences and machine indicator. Restore replaces the approved scope at the next startup. Restoring lists without watches clears the old watch settings, including intervals and preset assignments. Imported downloads and watches stay stopped. Existing local tasks outside the restored scope still follow local startup policy.

A changed profile can invalidate a pending restore. If an interruption occurs during replacement, the next startup uses the local journal to roll back. Keep the profile and its recovery directory intact if recovery cannot verify file contents.

## Qualification limits

Automated Windows checks used isolated profiles, synthetic data, loopback services and ModernFormsNext TestHost. They include two reopens after interrupted transactions and a 50,000-row list. Live public provider behavior, physical desktop and monitor changes, unexpected power loss and long-running schedules still need qualification. Registry registration and a provider requiring an explicitly authorized Deno source were excluded from the automated run.