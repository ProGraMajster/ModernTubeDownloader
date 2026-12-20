# VOD download controls

[3R.2](STAGE-3R2-REPORT.md) uses the existing fragment concurrency choice for eligible contiguous HLS TS byte ranges, bounded to 1–16 within a job. Placement follows the manifest offsets regardless of completion order. Unavailable-fragment handling cannot override range validation. No new transport, retry, chunk or external downloader switch is exposed. Native SponsorBlock actions run during transfer only when a private resolution phase is needed.

Advanced Download Options and the preset editor share a typed transfer intent. Queue admission freezes it in snapshot schema 6. The Windows worker resolves the arguments against a reviewed x64 runtime. LIVE continues through its own worker.

| Scope | Options | Managed values |
|---|---|---|
| Fragment concurrency | `-N`, `--concurrent-fragments` | 1–16 within a supported native fragmented download. Queue concurrency is configured separately. |
| Speed | `-r`, `--limit-rate`, `--throttled-rate` | 1 KiB/s–1 GiB/s per native transfer. A throttle threshold must be lower than an explicit speed limit. |
| HTTP transport | `--buffer-size`, `--resize-buffer`, `--no-resize-buffer`, `--http-chunk-size` | 1 KiB–16 MiB buffer with optional resize override. The 64 KiB–64 MiB chunk range describes the saved schema. The Windows VOD editor disables the field and the worker suppresses native chunking. See [3R.1](STAGE-3R1-REPORT.md). |
| Fragment handling | `--skip-unavailable-fragments`, `--abort-on-unavailable-fragments`, `--keep-fragments`, `--no-keep-fragments` | Abort by default. Allowing skipped fragments produces a potential-incompleteness warning in the queue and a partial History record. Retention keeps the job workspace after publication. |
| HLS container | `--hls-use-mpegts`, `--no-hls-use-mpegts` | Optional native override for compatible HLS downloads. Publication still inspects the final artifact. |

Size fields accept bytes and binary K/M/G suffixes. The resolver emits decimal byte counts. The legacy argument tokenizer resolves aliases before checking ownership and rejects collisions with a typed transfer policy. Unset values leave reviewed native defaults except for missing fragments and the workspace continuation policy.

There is no application-wide bandwidth coordinator. A native downloader's ability to honor a control depends on the selected protocol. Per-protocol throughput and concurrency qualification are tracked in [Stage 3C qualification](STAGE-3C-QUALIFICATION.md).
