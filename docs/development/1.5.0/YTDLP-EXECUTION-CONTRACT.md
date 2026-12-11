# yt-dlp execution contract

Stage 2A introduces shared catalog facts, operation shape and a tested in-memory option resolution contract. Windows currently executes using the established guarded argv builders. Stage 2B connects reviewed option policies and eligible typed plans to actual job snapshots and composers.

## Catalog and capabilities

- `YtDlpOptionCatalog` reads a schema-1 parser fact set with commit, parser SHA-256, canonical registrations, aliases and arity. It validates duplicate and malformed registrations before use. The shipped guard still reads the same reviewed spelling/arity resource. Exact parsing in typed resolution is independent of the legacy guard's unique-prefix and short-cluster handling.
- `YtDlpCapabilityProfile` binds a policy to an exact catalog, target and runtime identity (version, variant, digest), tool availability and explicitly allowed option/context entries. Select a matching policy after platform tool validation. A spelling in the legacy syntax catalog by itself grants no typed capability. The Android packaged build must independently qualify each applicable mapping.
- Windows retains its existing blocklist and sensitive-header restrictions. The shared catalog reader reorganizes facts without adding allowed spellings. Runtime options security, auth grants and Remote authorization remain Windows-owned during this stage. [Capability matrix](YTDLP-CAPABILITY-MATRIX.md)

## Resolution and invocation

1. `YtDlpOptionResolver` applies defaults → preset → job intent to exact approved spellings. It canonicalizes aliases, validates arity and text/integer/decimal types, preserves repeatable order, and honors explicit reset. The result carries provenance per option and rejects target/runtime mismatches, unsupported context, incompatible arguments, conflicts or unavailable tool roles.
2. The resulting `YtDlpEffectiveOptions` is immutable and bound to the selected executor. Its preview shows canonical names and typed placeholders. It excludes argument values, source URLs, executable paths and credentials. It is an option preview; platform-owned flags and secrets are composed later at execution.
3. `YtDlpOperationContract` distinguishes single metadata, bounded source preview, playlist metadata, VOD, LIVE and subtitle contexts. Metadata returns structured JSON. VOD and LIVE expect a verified media artifact or part, and subtitles return approved sidecar artifacts. Tool roles describe yt-dlp and JS plus conditional FFmpeg. Existing Windows media verification still owns FFprobe outside the yt-dlp call.
4. Production Windows builders pass the contract and source to the runner. It requires the final managed input boundary, uses the relevant bounded output mode and holds leases for requested tools. It emits `--js-runtimes` for the leased Deno path and `--ffmpeg-location` for the FFmpeg installation when required. Authentication remains scoped to the operation, and its own adapter supplies and redacts credentials.

Desktop VOD output verification, range/preset resolution, separate LIVE recovery and Remote networking/authorization still use their established paths. No accepted typed policy is active in Windows production in Stage 2A. Tests supply narrowly scoped policies to demonstrate validation and safe preview behavior.

## Stage 2B handoff

Begin with one reviewed format or subtitle slice and generate deterministic argv only from validated snapshots plus platform-owned flags. Persist configuration intent with backward-readable versioning, consume it on retries, revalidate the actually leased runtime on change, and keep explicit error/reason codes. Extend policy grammar and dependencies per reviewed option; preserve short/long alias, repeated order and context rules. Compare Windows legacy and typed paths with fake argv capture and real media outputs where relevant. Keep raw custom arguments within the existing guard and outside Remote payloads. The Windows release parser inventory already records broader option coverage for later slices.

[Core execution types](../../../ModernTubeDownloader.Core/YtDlp/YtDlpEffectiveOptions.cs) · [Windows runner](../../../ModernTubeDownloader/Services/YtDlpProcessRunner.cs) · [Platform adapters](PLATFORM-ADAPTER-CONTRACTS.md)
