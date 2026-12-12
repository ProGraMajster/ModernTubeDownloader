# First typed slice: subtitles

The existing subtitle controls, named presets and queue editor drive Stage 2B. Batch uses the same accepted preference and preparation boundary. Web Remote can request its existing subtitle defaults or preset behavior. Raw options remain outside the Remote contract.

| Public option family | Production mapping and verified boundary |
| --- | --- |
| `--write-subs` / `--no-write-subs` | Select or suppress the manual subtitle source. Positive emission is supported in reviewed and eligible compatibility mode. Explicit native negation is emitted only in the reviewed mode during subtitle execution. |
| `--write-auto-subs` / `--no-write-auto-subs` | Select or suppress the automatic source. Both source switches can be enabled. Metadata must include an applicable source track. FakeTool covers automatic selection. |
| `--sub-langs` | Existing up-to-20 language selectors, including the app's suffix wildcard. Arbitrary native regular expressions, exclusions and full upstream language grammar remain work for a future slice. |
| `--sub-format` / `--convert-subs` | Existing Auto, SRT, VTT and ASS choices. An explicit format requests `format/best` then conversion with FFmpeg. Auto without embedding keeps an eligible source format. Auto with embedding resolves to VTT for WebM and SRT for other compatible containers. |
| `--embed-subs` / `--no-embed-subs` | Typed managed intent. The existing FFmpeg adapter embeds verified sidecars when the selected media/container is compatible. Sidecars remain on request or if embedding cannot complete. |

The download and subtitle contexts keep separate output contracts. Subtitle generation uses a scoped workspace and writes no media. Retries avoid collecting sidecars from earlier attempts. Media publication owns final filenames and collision handling. The real fixture uses a local HLS source with a generated video, audio and a manual WebVTT track. FFprobe verifies actual streams after the queue finishes. [Validation receipt](STAGE-2B-REPORT.md#validation) · [Opt-in reproduction](TEST-STRATEGY.md#stage-2b-focused-gates)

Source/site-specific automatic-caption generation, physical Android runtimes, the full language grammar, and a complete container/format cross-product need independent qualification. The closed-loop fixture verifies the pipeline without a public account or Internet media.
