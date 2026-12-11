# ModernTubeDownloader 1.5.0 implementation roadmap

The release line starts at `v1.4.1`. Implement in small slices on `work/1.5.0`. Keep `master` and `v1.4.1` available as an independent hotfix base. A critical fix can branch from the released tag, qualify against 1.4.x and enter 1.5.0 through a reviewed merge or cherry-pick with the original regression test. Keep ModernFormsNext 1.12.1 pinned during foundation. Re-evaluate only a qualified stable dependency when there is a specific benefit. [Roadmap #108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108)

## Delivery sequence

| Stage | Work items | Implementation and exit evidence |
| --- | --- | --- |
| 1. Baseline, audit and inventory | #109, #110 | Establish version, store and workflow ownership. Reconcile all public option groups and aliases to an exact executable/parser pair. Record current and target routes separately, and verify generator accounting and the review workflow. External tests for v1.4.1 continue through the existing stabilization issues. |
| 2. Foundation and contract | #109, then #111 | Compare request preparation in desktop, Batch and Remote with equivalent fixtures. Extract shared deterministic preparation, preserve authoritative storage and teardown. Add an exact-version capability lookup, structured options, immutable job snapshot, per-invocation composer and protocol/lease tests before expanding any surface. |
| 3. First typed vertical slice | #112, #113, #116 | Start with format choice, one audio/remux case, existing subtitle choices and output preview. Run both shells against the same editor and validator. Verify actual streams and file ownership. Extend to advanced postprocessing, media verification and multi-output only after actual output evidence. |
| 4. Remaining CLI categories and local utility | #114, #115, #117, #118, then #119 | Add ordered scope and archive semantics before watchers. Add bounded transport and source/auth/runtime profiles after per-context validation. Implement the desktop-only utility workspace once its effect review, grant boundaries and native exit/output contracts are designed. #119 reconciles every public route with the tests and qualifications it requires. |
| 5. Remote contract and security | #120 + #121, then #122 and #123 | Work can begin once #109 service seams are stable. Define capabilities, authentication, bounded paging and retry semantics. Agree on a stable trusted LAN origin and revocable pairing before PWA/mobile UI. Require installed-device and reconnect evidence before making a support claim. |
| 6. Workflow and storage extensions | #82 → #126, #103 after resolver evidence, #19 → #128 after #114, #127 after #109 | Start persistent thumbnail policy early with owner-approved retention. Keep watchers opt-in, notify-only by default and backed by reviewed selection. Finalize backup payload types once persisted feature schemas are stable. Keep diagnostics and maintenance within authoritative services. |
| 7. Android decision and integrated release | #124, optional #125, #129 | #124 records a platform/security ADR and go/no-go after API and TLS designs. A go decision makes #125 a separately qualified companion candidate. Complete approved desktop scope and physical-device/security/migration gates under #129. Release and optional APK publication require separate owner approval. |

Stage labels describe delivery increments. Remote and thumbnail work can proceed alongside the option slices once their real prerequisites are satisfied. #119 requires editor, category and Expert evidence. [Dependency graph](DEPENDENCY-GRAPH.md)

## Typed options and invocation contract (#111)

Use a capability entry keyed by stable option identity, with public spellings, argument schema, version and build constraints, sensitivity, relation rules and qualified invocation contexts. Keep protocol defaults under the composer’s control. Let `DownloadPresetLibrary` retain the preset lifecycle and extend its resolver behind the shared preparation operation. Keep `FormatSelector` and existing compatibility rules as the first selection/validation implementation.

1. Normalize and validate an input envelope from its channel. Resolve source identity and available formats or declare the unsupported state.
2. Resolve app defaults → named preset → explicit job values. Distinguish inherit, explicit off/reset and explicit empty. Preserve order and keyed repeatability for options that depend on them.
3. Validate context, source availability, conflicts, storage ownership, required tools and approved capabilities. An owned-flag collision or incompatible explicit choice returns a localized reason before admission.
4. Save the effective option values, schema revision, provenance, reviewed capability ID and resolved artifact contract with the canonical job. Keep auth, filesystem grants and runtime executable paths in their existing owners. Preserve the job ID and intent on retry; revalidate the current tool and grants before launching.
5. Compose argv from typed validated values plus mandatory flags. Separate URL/input terminator, output/framing, progress, auth, runtime paths and typed user overrides. Run with `ProcessStartInfo.ArgumentList` through existing process and tool owners. Use resilient structured decoder/result types for single metadata, playlist, files, subtitle artifacts, LIVE parts and utility results.
6. Carry a redacted preview and stable diagnostics keys using the same semantic snapshot that execution consumes. Reports can include option identities, source support and outcome without storing credentials or signed URLs.

The first slice should compare existing emitted argv and app results against fake-tool fixtures for both shells, Batch, Remote and LIVE. Preserve existing behavior when no new typed value is present. Add optional flags to eligible contexts only after the wrapper contracts pass.

## Basic, Advanced and Expert (#112, #118)

| Surface | Presentation and execution |
| --- | --- |
| Basic | Keep URL, quality, output location, playlist/scope confirmation and existing subtitle choices in the normal flow. Save effective intent through the typed resolver and preserve the existing one-click/default route. |
| Advanced | Extend `AdvancedDownloadOptionsForm` and the preset editor with a searchable, virtualized category browser and typed editors for eligible options. Show aliases, defaults, provenance, constraints, source/version availability, reset and redacted preview. Apply changes to Batch/playlist scope through explicit review. Export portable safe settings and quarantine unknown or mismatched values during import. |
| Scoped expert | Use a reviewed, catalog-backed selector for context-specific options with explicit effects and typed values. Provide the same validation, command preview and owning service policy. Keep it local to the desktop and require compatibility with the expected output contract. |
| Standalone Expert CLI | A separate, explicitly launched desktop workspace with isolated working and output directories. Utility actions use typed argv and a bounded console result with native exit status. Resolve configuration/aliases before execution or reject unresolved effects. Use managed leases when compatible, with no inherited MTD auth and no queue/History writers. Explicit local grants and effect review precede any supported filesystem mutation. The process runs with the desktop user's permissions. |
| Remote and extension | Keep the stable typed subset and existing admission authorization. Remote advances through version and capability negotiation and per-command validation. The extension URL handoff and cookie native bridge stay separate. |

For local utility behavior, prioritize listing, help/version, simulation and read-only JSON with controlled fixtures. The capability matrix records unavailable operations where native execution would exceed the proposed application boundary. Revisit routes only with a reviewed policy, tests and a safety owner.

## Version-aware tooling (#110, #119)

Capture the actual stable release artifact with its SHA-256, map its release tag to immutable parser/validation source and review inventory changes statically. Publish the release tuple, catalog schema revision, reviewed constraints and per-context route metadata as build-time JSON. Keep the existing guarded resource until runtime integration under #111. No Python dependency is needed in production.

On update, `ToolManager` validates the binary and the resolver maps its version, variant and digest to a known catalog. Known compatible built-in operations can continue with the reviewed core contract. An unknown or changed version keeps optional arguments unavailable by default, marks compatibility status in Settings and Diagnostics, and uses the prior verified tool only when still available and explicitly compatible with the job. A version with a core-contract mismatch remains staged for review. Review custom builds separately and measure actual help/argv/result behavior before certifying compatibility. Keep fallback and activated versions visible and hold the appropriate lease for every invocation.

The refresh path separates machine facts from policy and includes a version diff without modifying the runtime guard. Keep a catalog signature or trusted application distribution path for the approved runtime resource. Use explicit review for upstream help changes, dependencies, effects and callbacks that static AST extraction cannot determine. [Capability matrix and refresh instructions](YTDLP-CAPABILITY-MATRIX.md)

## Data migration and rollback

1. **Inventory first.** On isolated 1.4.1 profiles, read settings, download presets, queue, History, LIVE, Batch and Organizer via their current owners. Record versions, IDs, non-secret counts, referenced paths, incomplete transactions, unknown fields and hashes. Report inaccessible or corrupt originals and preserve byte-for-byte evidence.
2. **Add compatible fields.** Store additive schema metadata and the new typed snapshot on confirmed writes. Keep legacy readers and unknown fields. Decode legacy `CustomYtDlpArguments` with the existing tokenizer in review mode. Map recognized safe values to scoped typed settings. Quarantine ambiguous, blocked, obsolete and out-of-scope values for local review. Preserve legacy text as original local recovery evidence with the same access protections, and exclude it from portable presets or support exports until sanitized.
3. **Preserve active jobs.** Quiesce admissions before a cross-store migration or backup. Keep job/session/part IDs, due times, priorities, statuses, paths, output facts and durable checkpoint links. Existing queued work reopens in its original compatible behavior or presents a clear blocked reason for review. Preserve the original scope of unresolved Batch/Organizer journals and LIVE partials.
4. **Stage and validate.** A restore plan checks schema, size, paths, store hashes and cross-store references before writing. Capture an app-owned pre-restore snapshot, write staged data through existing owners and record operation/generation state. Promote only after validation. Recover or roll back an interrupted commit using the recorded originals and hash checks. Reopen services after outcomes are durable.
5. **Protect secrets and physical media.** Portable backups exclude cookie jars, passwords, bearer tokens, private keys, native bridge credentials and media by default. Local destinations and grants are reviewed again on the target host. Update rollback can restore application binaries independently; rollback to a version that cannot read newer data requires the compatible pre-migration snapshot and an explicit restore decision.

Use [persistence map](ARCHITECTURE-AUDIT.md#persistence-contracts-at-141) for current owners, [test strategy](TEST-STRATEGY.md) for gates, and [risk register](RISK-REGISTER.md) for stop criteria.
