# ModernTubeDownloader 1.4.1 release qualification

- [x] Compare exact released git commits, check GitHub issues and assign the stabilization milestone.
- [x] Parse all ten support logs and correlate the updater handoff, startup, Batch analysis and Organizer operations.
- [x] Verify public source package hashes and qualify a clean 1.3.2 → 1.4.0 transition. Reproduce the 1.4.0 blocked startup with an incomplete test journal.
- [ ] Qualify the exact 1.4.1 candidate from all four published source packages. Verify profile stores, package files and bundled runtime after restart.
- [ ] Exercise interrupted and repeated update, staged archive loss, target sharing/access denial, interrupted networking and removable/full storage. Verify rollback and preserve unknown journals.
- [ ] Validate that the clean directory procedure restores normal startup with the expected profile on the supported Windows matrix.
- [x] Exercise headless first-layout geometry at 100%, 125%, 150%, 175%, 200%, 225%, 250% and 300%. Cover keyboard, focus and both shell modes.
- [ ] Confirm physical high DPI and mixed monitors across FHD, 1440p, 4K and 5K, size changes, taskbar auto-hide, accessibility and PL/EN native flows.
- [ ] Run the Batch controlled 10/100/350/1000/5000/10000-row analysis matrix and report timing and memory. Verify durable recovery and full-session behavior after stop/reopen.
- [ ] Qualify Organizer on isolated local and removable drives, long Unicode paths, sharing and permission limits, and verified cross-volume recovery. Check all cross-page actions and explicit retry.
- [ ] Run retained memory profiling on the long-session sequence at comparable DPI. Confirm an idle plateau or identify the owner of the memory growth.
- [ ] Run full Debug and Release C# tests, JavaScript tests and the release package validator against exact candidate source.
- [ ] Complete the final release-readiness review with all required evidence and owner authorization before tag, publication or merge.
