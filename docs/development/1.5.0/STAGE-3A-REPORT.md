# ModernTubeDownloader 1.5.0 Stage 3A

Stage 3A integrates 12 public groups in the reviewed Windows typed VOD route. The portable policy uses `YtDlpOptionCatalog`, `YtDlpCapabilityProfile` and `YtDlpOptionResolver`. The Windows adapter retains leases, authentication, process ownership and publication. Existing jobs and the separate LIVE route retain their execution contracts.

| Groups | Scope |
| --- | --- |
| `--format`, `--format-sort`, `--format-sort-reset`, `--format-sort-force`, `--no-format-sort-force`, `--prefer-free-formats`, `--no-prefer-free-formats` | Explicit MTD, ID and bounded native choice; ordered sort calls, resets and toggles. |
| `--merge-output-format`, `--remux-video` | One reviewed target container per option and one verified output. |
| `--extract-audio`, `--audio-format`, `--audio-quality` | One target, codec-aware quality values and preflight checks on the actual encoder/muxer and FFprobe path. |
| `--check-formats`, `--check-all-formats`, `--no-check-formats`, `--video-multistreams`, `--no-video-multistreams`, `--audio-multistreams`, `--no-audio-multistreams`, `--recode-video` | Inventoried and intentionally held for later output, cost and codec contract work. Some switches are accepted by the existing untyped compatibility path, where allowed by the legacy guard. |

Schema 2 adds an optional normalized media intent and its provenance to the existing snapshot. Schema 1 and pre-snapshot rows still read through their established paths. Classic and Modern share the media controls in Advanced Download Options. The queue inspector can edit the pending intent. Named preset media preferences flow through Batch Import and the existing explicit named-preset Remote route. Remote does not add a parameter accepting raw arguments or media expressions. Typed media blocks overlap with relevant legacy switches while preserving the original custom argument text.

The focused Windows build completed with zero warnings and errors. The portable suite passed 12/12 and the focused Windows filter passed 21/21, including both opt-in media fixtures with no FFmpeg on the test process PATH. The advanced editor was exercised through the ModernForms test host. The fixture set qualified one AAC copy-extraction path and several video/container outcomes. Other audio encoders, per-codec quality behavior, HDR formats, hardware encoding and native UI interaction still need their own evidence. [FFprobe and test receipts](YTDLP-MEDIA-QUALIFICATION.md)

## Issue acceptance

| Issue | Completed slice | Remaining evidence or work |
| --- | --- | --- |
| #111 | Shared resolver and invocation path for Windows VOD media, immutable snapshot and leased runtime identity. | Remaining option families, additional operation contexts and platform rules. |
| #112 | Shared advanced form with selection mode, validation, availability, conflicts and redacted preview. | Full Basic / Advanced / Expert design and standalone Expert CLI. |
| #113 | Selection modes, native sort route, merge/remux and audio intent, codec/muxer gates and real-payload test cases. | Full selector and sort grammar, multi-output and multistream jobs, costly format probes, recode, wider encoders/codecs and hardware paths. |
| #116 | Verified single finalized marker in its owned workspace, no typed failure cleanup that discards recovery assets, existing subtitle path. | User-facing template grammar, sidecar families, collision/overwrite variants and multi-artifact publication. |
| #130 | Platform-neutral intent, validation and resolver integration in Core. | Android requires a runtime-specific capability profile, adapters and physical qualification. |

Stage 3B should cover explicitly requested recode, container compatibility policies, scoped advanced postprocessing, typed template/path settings and verified sidecar or multi-output publication before enabling more format probes. [Format selection](YTDLP-FORMAT-SELECTION.md) · [Audio policy](YTDLP-AUDIO-POLICY.md) · [Containers](YTDLP-CONTAINER-AND-REMUX.md) · [Media qualification](YTDLP-MEDIA-QUALIFICATION.md)
