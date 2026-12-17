# Stage 3K Windows working-file conflicts

The local single-video Downloads editor in Classic and Modern Dashboard now offers two explicit choices for retrying M4A extraction. It retains the original MP4 and passes verified files to the existing publication journal. The scope covers two partial integrations and leaves `--no-force-overwrites` pending.

| Group | Native Windows behavior on the reviewed builds | Windows app control and file effect | Status |
| --- | --- | --- | --- |
| `--no-force-overwrites` | Restores the default overwrite setting. Preserves complete source media, can replace an existing related JSON, and allows continuation under the default transfer settings. | No control. The whole-file invocation requires `--no-overwrites`. A fresh attempt owns each native output, and MTD publishes related files through its journal. The native replace-related-files effect would breach that ownership rule. | Pending |
| `--post-overwrites` | The default native postprocessor can replace the existing extraction result. An explicit positive flag after the negative flag restores that behavior. | **Advanced → Working audio retry → Rebuild the working M4A**. Start a new M4A from the verified MP4 and hold the previously verified generation until the replacement verifies. | Managed partial |
| `--no-post-overwrites` | Skips extraction when its output path already exists, including when those bytes are damaged. The skip leaves the MP4 in the tested native path and returns success. | **Advanced → Working audio retry → Reuse the verified working M4A**. Use only a receipted result with matching bytes. Prepare a new generation from the verified MP4 when the result is missing or incomplete. A changed receipted file produces a queue error. | Managed partial |

Use the local Downloads editor for one full-length ordinary video. Set the format to Native `b`, choose M4A and enable **Keep original MP4**. The media must be one complete HTTP(S) MP4 with one video track and one AAC track. MTD uses the established complete MP4 selector, with mandatory `--no-overwrites` followed by explicit `--no-continue` for the fresh attempt. FFmpeg stream-copies AAC under the private session folder. The default editor choice follows the existing VOD route. Named presets, Batch, Remote, LIVE, search approvals, playlist operations and automation cannot opt into this local choice. The canonical admission and execution guards also reject subtitles, range cuts, incompatible post-processing, segmented transfer options and legacy arguments when a job uses the choice. Local Expert operations retain their independent entry points.

The queue freezes the explicit choice in schema 11 with the destination and an internal local approval. Later preset changes and attempts to apply presets to that row cannot change it. A private receipt binds the job and session, approved source and options to the input length, SHA-256, MP4 topology and ordered AAC packet hashes. A new output gets its own generated filename. FFprobe verifies the audio-only M4A, duration and ordered packet identity after FFmpeg exits. The worker flushes and hashes both files under a read share that denies changes during inspection. Foreign and incomplete work files stay outside the receipt. Cleanup checks the verified bytes through the handle used to delete them.

Publication independently resolves the collision policy. The M4A is the required primary and the unmodified MP4 is a required companion. A competing destination file wins its name. MTD chooses an available numbered name or reports a conflict. The history link points to the verified M4A and the archive records that publication once. Once a durable publication journal exists, both choices replay it first, including after the final rename. Ordinary VOD stages and copies both files with verification. Stage 3J.1 retains same-volume adoption and file identity for verified playlist joins and takes the copy path across volumes.

The starting branch was `work/1.5.0` at `6bd991e33f09440f8e3758191d4a0bfa10569d0a`, with Stage 3J.1 commits `9e50866`, `789b549` and `6bd991e`. `master` and the peeled `v1.4.1` tag both pointed to `adb46a5961c69d270e4ed872e0a6cd383981b493`, the independent hotfix base. The audit covered roadmap #108 and issues #110–#113, #115, #116, #118 and #119, the Windows execution and publication contracts, the Stage 3F–3J reports and the runtime catalog overlay. The build used .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1.

| Registry | Before | After |
| --- | ---: | ---: |
| Groups / names | 250 / 317 | 250 / 317 |
| Integrated | 168 | 170 |
| Partial, included in integrated | 36 | 38 |
| Baseline | 32 | 32 |
| Pending | 33 | 31 |
| Unavailable | 17 | 17 |

Publication journal retention and cleanup of unreceipted incomplete workspace files remain governed by the existing queue and profile policy. The test scope and reproducible evidence are in the qualification report. [Stage 3K qualification](STAGE-3K-QUALIFICATION.md)
