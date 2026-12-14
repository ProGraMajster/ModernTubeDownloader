# Shared Core architecture

Stage 2A introduces `ModernTubeDownloader.Core` targeting plain `net11.0`. Windows remains on `net11.0-windows10.0.26100.0`. The current checkout uses SDK 11.0.100 and installed Android workload 37.2.29. The published ModernFormsNext 1.12.1 Android backend targets .NET 10 for Android. An isolated `net11.0-android` class-library probe restored that exact backend and compiled references to its `AndroidWindowKit` API and the new Core assembly. This establishes managed build compatibility for the tested references. Packaging, signed APK, native renderer and physical device behavior still require #124. [Microsoft TFM guidance](https://learn.microsoft.com/en-us/dotnet/standard/frameworks/) · [.NET 11 Android release](https://github.com/dotnet/android/releases/tag/37.2.31) · [Stable ModernFormsNext Android package](https://www.nuget.org/packages/ModernFormsNext.WindowKit.Backend.Android/1.12.1)

## Dependencies and extraction

Stage 3A adds a portable `YtDlpMediaIntent` and validated policy for a Windows VOD capability profile. The existing resolver applies the chosen option plan, the existing `FormatSelector` still supplies MTD automatic IDs, and a native expression leaves selection to the reviewed tool. Windows owns leases, FFmpeg capability inspection, actual output markers and publication. Android uses its independent runtime profile and evidence. [Stage 3A contracts](STAGE-3A-REPORT.md)

Stage 3B places output grammar, metadata rules, chapter selection and artifact states in Core. Windows resolves path grants, probes actual streams, writes the recovery journal and owns file promotion. The runtime registry describes verified binaries and compatible policies. A platform reuses the intent and result schemas and supplies its own process, filesystem, hardware and runtime qualification. [Stage 3B report](STAGE-3B-REPORT.md)

| Component | Stage 2A placement and use |
| --- | --- |
| Media models | Core holds video, format, playlist, range, quality/container, subtitle and SponsorBlock models and JSON extension-field copying. Windows serializes the same field names and retains queue/History DTO ownership. |
| Format and metadata | Core holds `FormatSelector`, availability and estimate rules, publish time resolution, and the shared yt-dlp JSON projection. Windows and LIVE use the same selection code through their existing entry points. |
| Presets and validation | Core resolves defaults, preset and job-level choices and checks compatibility. The Windows preset library still reads/writes schema 1 and validates/normalizes output directories and named preset input. |
| Diagnostics | Shared enums retain module, stage, outcome, level, reason and checkpoint identities. The updater compiles the same source through a link; it retains its separate standalone dependency graph. Windows retains collection, logs, redaction and diagnostic snapshots. |
| Execution target | Shared `ExecutionTarget` is local or explicit paired host by stable ID. Options snapshots are bound to their target and runtime. Existing Windows Remote handlers execute in the local Windows authority after transport validation. |
| Catalog and operation shape | Core reads the same embedded legacy syntax catalog. The Windows guard uses its spellings/arity and retains its denylist. Operation contracts describe output and required tool roles. The Windows runner maps those to bounded result framing and concrete tool leases. |

[Core project](../../../ModernTubeDownloader.Core/ModernTubeDownloader.Core.csproj) · [Windows preparation service](../../../ModernTubeDownloader/Services/DownloadPreparation.cs) · [Execution contract](YTDLP-EXECUTION-CONTRACT.md)

## Windows request preparation

Desktop manual add and quick queue, selected playlists, Batch admission and Web Remote now pass through a shared preparation service for candidate construction. It chooses formats for analyzed VOD and validates option compatibility. Flat playlist entries still select formats when individually analyzed. The service applies effective preset output preferences while Batch retains its explicitly approved destination and stable entry-derived job ID. Desktop maintains the History duplicate confirmation and scope selection. Remote retains HTTPS URL and host checks, authorization, named preset availability, state limits, LIVE rejection and per-request timeout.

Batch validates incompatible options before writing a durable admission intent. A rejected row records its existing `Batch.Error.Options` outcome and has no admission intent or queue ID. Successful rows retain the existing intent → queue checkpoint → linked Batch journal sequence. Queue validation still protects the authoritative service if a caller creates a candidate another way.

Core intentionally holds portable decision rules rather than moving the desktop queue scheduler, LIVE service, storage or UI. Android Local Mode will supply a separate execution host. Android Remote Mode delegates to the paired PC. Each execution authority retains its own durable job states and storage.

## Compatibility and boundary gates

Stage 3C adds portable workflow intent for ordered selection, archive identity, bounded retry/transfer and nonsecret network rules. Windows keeps connection availability checks, tool leasing, process cancellation, cookie consent and storage, workspace binding, History, archive serialization and publication. Android Local Mode can reuse the pure policy and snapshot rules after its own protocol and runtime qualification. Android Remote Mode consumes the host capability contract. [Stage 3C report](STAGE-3C-REPORT.md)

Stage 3D adds stream descriptors and bounded media intent to Core. Core also resolves the Expert utility allowlist over the common option facts. The Windows Expert adapter owns executable leases, argv process launch, deadlines, session paths, console capture and explicit export. The Expert route has no dependency on the managed queue or credential provider. [Expert CLI architecture](EXPERT-CLI-ARCHITECTURE.md)

Moved ordinary JSON types keep their namespaces, property names, enum values, serializers and extension fields. No assembly-qualified type names are part of these persistence schemas. Settings, queue, History, named presets, LIVE, Batch and Organizer stay on their existing Windows writers. Stage 2B can plan a backward-readable schema for immutable typed options once the execution adapter is ready. Stage 2A snapshots are in memory.

The portable test project verifies the target framework, assembly-reference allowlist and absence of native imports/platform attributes. Its contract tests and the normal Windows suites run through the build script. The desktop ZIP and diagnostics symbols gates require the new Core module. [Platform contracts](PLATFORM-ADAPTER-CONTRACTS.md) · [Stage 2A verification](STAGE-2A-REPORT.md)
