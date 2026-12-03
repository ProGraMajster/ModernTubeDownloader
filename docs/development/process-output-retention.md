# Stage 6A.3-C — Process output retention

The existing runner and Windows Job Object continue to own process lifetime. Both redirected streams drain independently. The reader uses fixed-size character blocks so even a record without a newline cannot grow without a limit. Complete records still reach incremental callbacks, including a final record without a newline. An oversized line is discarded through the next separator, and the runner records discarded counts without copying the line into the logs.

| Consumer | Standard output | Standard error |
| --- | --- | --- |
| VOD, playlist child transfers, LIVE and subtitles | Incremental callbacks where required. No stdout retention. VOD receives the output path through the existing callback. | Latest 256 complete lines within 32 Ki characters. |
| FFmpeg merge, remux and subtitle embedding | Existing progress callbacks or drain only. No stdout retention. | The same diagnostic tail feeds the existing classifiers. |
| yt-dlp video and playlist metadata | Complete output within 32 Mi characters and 16,384 records. Over-limit successful output fails explicitly. | Bounded diagnostic tail. |
| Extractor catalog, versions and short media probes | Complete output within 4 Mi characters, 16,384 records and 64 Ki characters per line. | Bounded diagnostic tail. |
| FFprobe verification | Existing explicit per-stream text cap and independent timeout. | Existing explicit per-stream text cap. |
| Tool updates | HTTP/package operations stay with their existing owners. Tool validation uses the short version-probe contract. | Bounded diagnostic tail. |

## Synthetic measurements

Windows x64 and .NET 11.0.0. Three fresh Release harness processes per version used the same FakeTool executable source and fixture command with one million short records plus one 8,000,000-character record and one unterminated terminal record on **each** stream. The baseline uses the runner at `a282d8e`. A short version probe ran before each sample. Process counters and managed heap were sampled every 20 ms while the runner owned the streams and retained the result. Values are medians, rounded. LOH is the last-GC-reported size sampled during the run, not the instantaneous size of every allocation.

| Runner metric | Baseline | Bounded |
| --- | ---: | ---: |
| Sampled peak private bytes | 258.6 MiB | 28.8 MiB |
| Sampled peak working set | 276.1 MiB | 49.6 MiB |
| Sampled peak managed heap | 230.3 MiB | 15.0 MiB |
| Sampled LOH | 139.3 MiB | 0 MiB |
| Managed allocations during run | 370.2 MiB | 93.4 MiB |
| Approximate allocation rate | 867 MiB/s | 469 MiB/s |
| Peak handle increase from warm baseline | 14 | 12 |
| Median elapsed time | 427 ms | 199 ms |
| Median runner CPU time | 953 ms | 531 ms |
| Retained records, stdout / stderr | 1,000,002 / 1,000,002 | 0 / 256 |
| Retained characters, stdout / stderr | 17,888,909 / 17,888,911 | 0 / 2,571 |

Every run returned exit code 7 and delivered the output-path record. The diagnostic tail contained the terminal HTTP 429 error. The fixture delivered the million short progress records on each stream and discarded the two oversized records before callback dispatch.

176 targeted Release tests passed. Coverage includes simultaneous streams, parallel and repeated processes, cancellation during a burst, a descendant retaining the pipe, terminal failure classification, intact structured output, explicit overflow, and existing LIVE, VOD, playlist, tool, FFprobe, authentication and redaction paths. The shortened synthetic bursts exercise retention, not the historical 7.5 GB incident or a real long-running provider session.
