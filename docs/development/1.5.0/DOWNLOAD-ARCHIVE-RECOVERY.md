# Verified archive publication and recovery

The [Stage 3P skip list](STAGE-3P-QUALIFICATION.md) is outside the publication journal. Its private simulation file and pre-rename export stage have no recovery receipt. After a process cut, reopening never resumes, promotes or imports them. Review orphaned files separately. Only an explicit import of completed text creates imported identities. A failed or cancelled variant leaves the imported identity unchanged.

The executor resolves the extractor and media identity from the admitted metadata and holds a per-archive/per-media claim. A waiting sibling rechecks the archive after acquiring that claim. Other identities and archives stay independent. The existing artifact publisher journals the archive receipt alongside the required file hashes and destination paths before promotion.

1. Verify and publish required artifacts using the Windows publication journal.
2. Record the canonical History row for this queue identity.
3. Add or idempotently reuse the verified archive entry.
4. Mark the existing queue row completed.

These are separate durable operations. If History or archive persistence fails, the job retains the journal and can retry from verified final artifacts before running yt-dlp again. This ordering also handles interruption between the archive write and the queue checkpoint. Archive import, cancellation or a failed media attempt cannot create a verified-publication receipt. The protected store rejects unsupported schema and duplicate identities rather than replacing them.

The focused test reopens the publisher between artifact and archive operations, writes the recovered receipt twice, verifies import provenance, exports the compatible archive and removes an entry while preserving its media. Broader offline backup, real storage interruption, multi-list policies and Android storage adapters remain follow-up qualification.
