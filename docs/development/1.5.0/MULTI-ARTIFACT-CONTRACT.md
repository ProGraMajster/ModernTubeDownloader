# Windows VOD multi-artifact contract

Windows 3N.1 records the primary public suffix in `Format` and the observed packaging, codecs and duration in the existing optional `MediaProbe` for AAC, M4A and typed MP4/MKV remux or recode targets. A private filename can have a different suffix. Completed job details use the published primary matching the queue path. Older rows continue to expose their saved path and opening History starts no catalog-wide probe. [Packaging report](STAGE-3N1-REPORT.md)

The portable artifact model carries its job and artifact identity, kind, expected format, required flag, verification/publication state, final path, length and SHA-256. The Windows journal retains workspace, original staging path and destination grant. Queue and History still use the same job ID and primary filename. History and queue rows can also carry the verified artifact results. Legacy consumers continue to see the primary result and recognizable companion filenames.

The primary media is required and FFprobe-verified. Subtitle, safe JSON, description, thumbnail and shortcut sidecars are optional. Missing sidecars carry an explicit `OptionalMissing` state and a completion warning. A required file must be present, verified and published before completion. Unrelated files in a workspace are never treated as declared artifacts. The contract can represent additional media, audio tracks, chapter clips and intermediates. Each extra producer still needs its own path, validation and recovery policy.

The publisher does not use a raw yt-dlp marker as authority over a final destination. It accepts only files from the owned attempt workspace, matches the output name group and records the bytes before it creates a final result. [Publication and recovery](ARTIFACT-PUBLICATION-AND-RECOVERY.md)

The optional Windows playlist-join adoption identity is internal to the publication journal. It binds the verified workspace file to its staging path during a same-volume rename. The primary artifact and its public receipt keep the same format, size and digest as on verified-copy publication. [Stage 3J.1 qualification](STAGE-3J1-QUALIFICATION.md)

The managed working-audio route declares a required M4A primary and a required additional original MP4. The prepared files have separate private receipts and expected digests. Both use the journal's verified copy path. A single verified artifact set owns the resulting History row and any enabled archive receipt. [Stage 3K report](STAGE-3K-REPORT.md)
