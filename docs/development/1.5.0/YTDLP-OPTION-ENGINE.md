# yt-dlp option engine

Stage 2B connects the existing portable resolver to new Windows VOD jobs. Subtitle Download is the first context with typed capture, runtime checks and native emission. Other contexts use the shared argument boundary and retain their existing managed builders.

## Data flow

1. Desktop, Batch and Web Remote resolve accepted choices through `DownloadPreparation`, the existing download preference resolver and named preset library. The winning subtitle preference and its source travel with the queue candidate. An explicit disabled value overrides inherited subtitle settings.
2. Queue admission freezes that decision in a schema-1 snapshot. The executor reads the snapshot before work, resolves the actual container and checks the metadata for matching manual or automatic tracks.
3. The Windows runner acquires the required tool roles from `ToolManager`. The subtitle composer uses the identity of the acquired yt-dlp, the reviewed subtitle policy and the applicable context to resolve and emit options. The process runner adds the leased tool paths and the authentication adapter supplies cookies at the existing boundary.
4. The subtitle service collects output from an invocation-owned directory. The VOD executor and FFmpeg adapter perform embedding, final publication and History updates.

The resolver accepts application defaults, global settings, named preset values and per-job values in ascending precedence. Aliases resolve to the same parser registration. Opposite flags occupy a shared choice group. A later layer replaces the earlier choice, while contradictory values within the same layer produce an error. Repeating an append-style option preserves its position. `Reset` clears the group and `RestoreDefaults` reinstates the app-default value and its provenance. Arguments can carry an explicit empty string where the specific policy allows it. Required option groups, simultaneous conflicts, tool roles, context, target and catalog identity are checked before a plan can be emitted.

The first slice freezes the whole existing subtitle preference at its winning layer. It does not merge an individual language selector or format from a lower layer once a higher layer supplies its own subtitle preference. The existing editor continues to scope overrides to the chosen job or preset. Future option families can use the four-layer resolver directly with their own repeat and reset semantics.

## Execution contexts

| Context | Output and boundary |
| --- | --- |
| Single Metadata | Structured JSON for a single source. The VOD executor can rerun it with the attempt's captured compatibility settings. |
| Playlist Metadata | Playlist JSON and playlist-owned options. |
| Source Preview | Bounded listing, flat playlist and source-preview limits. |
| VOD Download | Media path markers and progress. The Stage 3A scope resolves a typed media plan. Subtitle switches remain in the scoped subtitle invocation. |
| Subtitle Download | Scoped sidecar generation. This is the only context that accepts the Stage 2B typed plan. |
| LIVE Probe | Structured metadata for the LIVE scheduler. |
| LIVE Recording | Capture output, raw-part preservation and LIVE-owned FFmpeg behavior. |
| Future Expert CLI | Reserved context with a separate local boundary. The managed runner rejects it. |

`YtDlpInvocationComposer` places guarded legacy options between the context-owned prefix and suffix and terminates the option list before the URL. The runner validates that boundary, inserts typed tokens and credentials in their respective scopes, and preserves `AsyncProcessRunner`, Windows Job Objects and the existing diagnostic framing. Portable previews expose canonical names and argument kinds. Runtime probes and policy diagnostics omit user values and paths. Core remains on `net11.0` and does not launch a process.

The Stage 3A media policy binds to the same pinned parser catalog and exact executable. Repeated sort calls and reset tokens travel through the resolved array in order. The media path requires one postprocessing marker in its owned workspace. Overlapping legacy registrations are rejected only for a job using the typed media scope. [Format selection](YTDLP-FORMAT-SELECTION.md) · [Container and tool ownership](YTDLP-CONTAINER-AND-REMUX.md)

Stage 3B extends the same intent and assembler. Reviewed native recode, thumbnail, timestamp and SponsorBlock choices use the resolver. Managed naming, portable metadata edits and verified chapter artifacts use explicit application policies rather than duplicate flags. Additional artifact producers hand verified paths to the existing VOD executor. Legacy aliases, including split-track aliases, are checked against the selected typed scope before execution. [Stage 3B report](STAGE-3B-REPORT.md)

[Execution contract](YTDLP-EXECUTION-CONTRACT.md) · [Runtime evidence and refresh](YTDLP-RUNTIME-COMPATIBILITY.md) · [First typed slice](YTDLP-FIRST-TYPED-SLICE.md)

Stage 3C stores portable selection, archive, transfer and network intent under one workflow payload. Managed selection and archive reuse the queue and publication authorities. Transfer and network arguments use the guarded native boundary. The runtime resolver checks an exact approved executable before adding either policy, and the tokenizer checks canonical ownership including aliases. The network policy selects applicable arguments for metadata, VOD and subtitles. Authentication stays under the provider. [Stage 3C report](STAGE-3C-REPORT.md)

Stage 3D adds a schema 7 fence for stream and scoped media choices. The separately launched Expert utility resolves against the same parser facts using an exact-spelling allowlist, then leases the requested reviewed binary. Its result has no managed artifact or queue semantics. [Stage 3D report](STAGE-3D-REPORT.md)

## Windows built-in preset projection

`YtDlpBuiltInPresets` defines the reviewed values for the exact builds listed in [3N](STAGE-3N-REPORT.md). `YtDlpPresetPlan` retains ordered occurrences and computes winners per field. Sort calls remain ordered. Expert projects only analysis fields. In Downloads, the single-video editor compares the current intent with the typed candidate. Review and Apply both check local runtime identity. Conflicts invalidate the whole candidate. A second Apply in the editor accepts the draft. The named preset store still resolves through its existing precedence rules and never executes a built-in name.
