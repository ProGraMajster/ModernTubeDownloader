# ModernTubeDownloader 1.4.1 release qualification

- [x] Compare exact released git commits, check GitHub issues and assign the stabilization milestone.
- [x] Parse all ten support logs and correlate the updater handoff, startup, Batch analysis and Organizer operations.
- [x] Verify public source package hashes and qualify a clean 1.3.2 → 1.4.0 transition. Reproduce the 1.4.0 blocked startup with an incomplete test journal.
- [x] Qualify the pre-Diagnostics 2.0 stabilization payload from all four published source archives. Verify the bundled runtime and preserved synthetic stores after automatic restart by the released 1.3.2 updater.
- [ ] Exercise interrupted and repeated update, staged archive loss, target sharing/access denial, interrupted networking and removable/full storage. Verify rollback and preserve unknown journals.
- [ ] Validate that the clean directory procedure restores normal startup with the expected profile on the supported Windows matrix.
- [x] Exercise headless first-layout geometry at 100%, 125%, 150%, 175%, 200%, 225%, 250% and 300%. Cover keyboard, focus and both shell modes.
- [x] Verify the packaged Command Palette on native 96 and 216 DPI windows, with 5K virtual output, cross-monitor placement and no separate taskbar position.
- [ ] Confirm the remaining physical high DPI and mixed-monitor matrix across FHD, 1440p, 4K and 5K, size changes, taskbar auto-hide, accessibility and PL/EN native flows.
- [x] Run the Batch controlled 10/100/350/1000/5000/10000-row analysis matrix and report timing, reopen status, paging and memory.
- [ ] Complete the combined durable recovery and full-session behavior matrix after stop/reopen, including unavailable storage.
- [ ] Qualify Organizer on isolated local and removable drives, long Unicode paths, sharing and permission limits, and verified cross-volume recovery. Check all cross-page actions and explicit retry.
- [ ] Run retained memory profiling on the long-session sequence at comparable DPI. Confirm an idle plateau or identify the owner of the memory growth.
- [x] Run full Debug and Release C# tests and JavaScript tests on the stabilization build, then recheck the final candidate with targeted tests, native and package validation.
- [x] Recheck Schema v1 and v2, Support Mode and the defensive bundle reader with targeted tests. Record the six-mode synthetic logger benchmark and verify reported loss.
- [ ] Qualify the packaged Diagnostics 2.0 revision with an isolated upgrade, startup-recovery denial and native palette snapshot.
- [ ] Confirm the final draft PR's full checks against its exact head.
- [ ] Complete the final release-readiness review with all required evidence and owner authorization before tag, publication or merge.
