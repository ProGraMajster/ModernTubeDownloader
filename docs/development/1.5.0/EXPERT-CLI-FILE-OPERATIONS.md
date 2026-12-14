# Expert CLI file operations

One local file-producing operation is available: `--print-to-file <field> mtd-result.txt` for one ordinary HTTP(S) source in simulation mode. The report uses the same fixed public metadata field allowlist as `--print`. Additional templates, writes at other stages, absolute paths and multiple appends are rejected. Each run creates a fresh app-owned session. The utility checks that the result is a regular non-reparse file and verifies its UTF-8 encoding and 32 KiB size bound before displaying it or accepting it for export. A failure retains the isolated directory for review.

The sensitive-data export action opens a local destination picker, creates a new file and fails on collisions. It snapshots stdout, stderr and the verified report. Changes to console or worker files cannot redirect the approved export. No operation publishes downloaded media, updates the queue, writes History or Archive, stops LIVE or clears a managed directory. A session directory is a file ownership boundary. It offers no OS-level process or network isolation by itself.

| Other operation | Contract required |
|---|---|
| `--load-info-json` | Verified sanitized metadata format, no implicit redirects or input URLs, version and content limits, and explicit source authorization. |
| `--cache-dir`, `--rm-cache-dir` | Ownership, manifest, collision controls and explicit deletion scope. Native recursive cache removal stays unavailable. |
| `--force-write-archive` | Keep archive writes on the queue's verified publication and completion path. |
| `--write-pages`, `--dump-pages` | A scoped diagnostic capture/redaction contract for responses that may include private tokens, paths, and content. |
| `--embed-info-json` | Verified sanitized schema, explicit container targets and no private metadata transfer. |
| Additional shortcut formats | Platform-specific URL launch handling and artifact format verification. |
| Standalone native media download | A separate admission, media verification and publication contract. The normal queue remains the supported downloader. |
