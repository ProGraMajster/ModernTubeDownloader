# yt-dlp execution contract

Stage 2B connects the shared catalog, option resolver and operation contract to persisted Windows download intent. Subtitle execution uses the first typed policy. Existing builders share the managed invocation boundary across metadata, preview, VOD and LIVE.

## Catalog and capabilities

- `YtDlpOptionCatalog` reads a schema-1 parser fact set with commit, parser SHA-256, canonical registrations, aliases and arity. It validates duplicate and malformed registrations before use. The shipped guard still reads the same reviewed spelling/arity resource. Exact parsing in typed resolution is independent of the legacy guard's unique-prefix and short-cluster handling.
- `YtDlpCapabilityProfile` binds a policy to an exact catalog, target and runtime identity (version, variant, digest), tool availability and explicitly allowed option/context entries. Select a matching policy after platform tool validation. A spelling in the legacy syntax catalog by itself grants no typed capability. The Android packaged build must independently qualify each applicable mapping.
- Windows retains its existing blocklist and sensitive-header restrictions. The shared catalog reader reorganizes facts without adding allowed spellings. Runtime options security, auth grants and Remote authorization remain Windows-owned during this stage. [Capability matrix](YTDLP-CAPABILITY-MATRIX.md)

## Resolution and invocation

1. `YtDlpOptionResolver` applies app defaults → global preferences → named preset → job intent to approved spellings. It canonicalizes aliases, validates arity and types, preserves repeatable order and distinguishes clear from restore-default. The result carries provenance and rejects target/runtime mismatches, unsupported context, invalid arguments, conflicts, unmet dependencies or unavailable tool roles.
2. The resulting `YtDlpEffectiveOptions` is immutable and bound to the selected executor. Its preview shows canonical names and typed placeholders. It excludes argument values, source URLs, executable paths and credentials. It is an option preview; platform-owned flags and secrets are composed later at execution.
3. `YtDlpOperationContract` distinguishes single metadata, bounded source preview, playlist metadata, VOD, subtitle download, LIVE probe and LIVE capture. Metadata returns structured JSON. VOD and LIVE expect a verified media artifact or part, and subtitles return approved sidecar artifacts. Tool roles describe yt-dlp and JS plus conditional FFmpeg. Windows media verification owns FFprobe outside the yt-dlp call. Expert CLI is reserved for a separate local invocation boundary.
4. Production Windows builders pass the contract and source to the runner. It requires the final managed input boundary, uses the relevant bounded output mode and holds leases for requested tools. It emits `--js-runtimes` for the leased Deno path and `--ffmpeg-location` for the FFmpeg installation when required. Authentication remains scoped to the operation, and its own adapter supplies and redacts credentials.

Windows still owns output verification, LIVE recovery, Remote networking and authorization. The persisted job snapshot carries subtitle intent and survives queue reload and retry. The executable profile is checked against the actual lease before the subtitle composer can emit options. [Snapshot contract](YTDLP-JOB-SNAPSHOT-MIGRATION.md) · [Compatibility contract](YTDLP-RUNTIME-COMPATIBILITY.md)

Windows Stage 3A layers the media intent into the existing VOD context. The same guard, resolver, `ToolManager` and process boundary compose its invocation. A VOD job using the typed media plan requires the actual reviewed executable, its FFmpeg/FFprobe lease and one owned media result emitted after native postprocessing. Format, extraction and remux run separately from the Stage 2B sidecar collection. [Stage 3A report](STAGE-3A-REPORT.md)

Stage 3K adds an explicit single-video Windows Downloads choice for managed M4A preparation. In this branch the existing complete HTTP(S) MP4 selector runs in a fresh attempt, with mandatory `--no-overwrites` and a later `--no-continue`. The process returns the original MP4, followed by local FFmpeg stream copy under app control. The editor passes typed rebuild or verified reuse to the queue. The runner receives neither native post-overwrite flag. `--no-force-overwrites` remains pending because its related-file replacement conflicts with the guarded Windows route. Native Expert utility execution retains its separate admission and persistence rules. [Stage 3K qualification](STAGE-3K-QUALIFICATION.md)

Stage 3M resolves the Expert utility cache inside its local adapter. A supported source invocation receives either one `--no-cache-dir` or one fixed `--cache-dir` bound to a temporary Expert workspace. The exact tool digest selects the verified data partition. The option never enters a VOD snapshot, preset, Remote request or LIVE contract. [Stage 3M qualification](STAGE-3M-QUALIFICATION.md)

For Stage 3B, the native primary marker remains singular. Declared Windows producers add verified subtitle, thumbnail, metadata, chapter and companion results in the owned workspace. Required artifacts must pass verification and publication. Optional missing artifacts carry a warning. Finalization writes per-file checkpoints, then updates canonical History and queue state. [Result contract](MULTI-ARTIFACT-CONTRACT.md) · [Recovery](ARTIFACT-PUBLICATION-AND-RECOVERY.md)

## Adding a typed family

Review the option grammar and dependencies, including alias and repeat behavior. Give each context explicit ownership, tool roles and expected results. Compare legacy and typed argv and qualify outputs under the exact runtime. Keep semantic facts, app policies, platform support and qualification evidence separate. [Stage 2B engine](YTDLP-OPTION-ENGINE.md) · [First typed slice](YTDLP-FIRST-TYPED-SLICE.md)

[Core execution types](../../../ModernTubeDownloader.Core/YtDlp/YtDlpEffectiveOptions.cs) · [Windows runner](../../../ModernTubeDownloader/Services/YtDlpProcessRunner.cs) · [Platform adapters](PLATFORM-ADAPTER-CONTRACTS.md)

Stage 3N keeps `-t` and `--preset-alias` outside native process argv. The local utility emits fixed, reviewed selection and request pacing fields plus simulation and format ID output. Downloads supplies typed media and workflow values to the existing invocation composer. Its runtime evidence, FFmpeg checks, job object, file verification and publication journal remain authoritative. [Windows 3N qualification](STAGE-3N-QUALIFICATION.md)
