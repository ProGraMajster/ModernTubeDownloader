# Windows 3Q.2 · Localization and editor layout

All 16 Windows dictionaries now supply the same 2,380 keys. The global Release test passes. The work added 3,136 translations for 224 distinct keys and corrected two existing examples. The [qualification record](STAGE-3Q2-QUALIFICATION.md) separates resource checks, control measurements and media quality.

## Scope and baseline

The existing work/1.5.0 checkout started this step at ed89bcebf5678f0392b2bd4dc1eeeb1e26bc4aea after [3Q.1](STAGE-3Q1-REPORT.md). The audit used the 3P and [3Q](STAGE-3Q-REPORT.md) snapshots through Git object reads. The locale registry, service, validator and registry tests at entry matched the v1.4.1 versions. This work covers Windows localization and the option editor under [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). No issue changes.

| Snapshot | English keys | Missing in en / pl | Missing per other locale | Distinct missing keys | Missing locale-key pairs |
|---|---:|---:|---:|---:|---:|
| 3P af2524d | 2,359 | 0 / 0 | 228 | 228 | 3,192 |
| 3Q 7da1b13 | 2,379 | 0 / 0 | 224 | 224 | 3,136 |
| 3Q.1 ed89bce | 2,380 | 0 / 0 | 224 | 224 | 3,136 |
| 3Q.2 823f909 | 2,380 | 0 / 0 | 0 | 0 | 0 |

All 14 affected files had identical missing sets at each starting point. The 20 new 3Q keys and the 3Q.1 header conflict text were already present everywhere. Four earlier post-processing fields had been filled in 3Q. Each affected dictionary grew from 2,156 to 2,380 entries. The counts below compare 3Q.1 to the qualified 3Q.2 source. Validation includes the embedded resources and declared culture.

| ID | Culture | Missing before | Added | Existing entries corrected | Missing after | Validation |
|---|---|---:|---:|---:|---:|---|
| en | en-US | 0 | 0 | 0 | 0 | PASS |
| pl | pl-PL | 0 | 0 | 1 | 0 | PASS |
| de-DE | de-DE | 224 | 224 | 1 | 0 | PASS |
| fr-FR | fr-FR | 224 | 224 | 0 | 0 | PASS |
| es-ES | es-ES | 224 | 224 | 0 | 0 | PASS |
| it-IT | it-IT | 224 | 224 | 0 | 0 | PASS |
| pt-BR | pt-BR | 224 | 224 | 0 | 0 | PASS |
| nl-NL | nl-NL | 224 | 224 | 0 | 0 | PASS |
| cs-CZ | cs-CZ | 224 | 224 | 0 | 0 | PASS |
| sk-SK | sk-SK | 224 | 224 | 0 | 0 | PASS |
| ru-RU | ru-RU | 224 | 224 | 0 | 0 | PASS |
| hu-HU | hu-HU | 224 | 224 | 0 | 0 | PASS |
| tr-TR | tr-TR | 224 | 224 | 0 | 0 | PASS |
| ja-JP | ja-JP | 224 | 224 | 0 | 0 | PASS |
| ko-KR | ko-KR | 224 | 224 | 0 | 0 | PASS |
| zh-CN | zh-CN | 224 | 224 | 0 | 0 | PASS |
| **Total** | **16** | **3,136** | **3,136** | **2** | **0** | **PASS** |

## Where the backlog arose

Reading revisions of Resources/Languages/en.json and tracing the first appearance of the 224 surviving gaps identified the following additions. Counts refer to keys still absent at ed89bce. They exclude terms translated in later changes.

| Introduction | Group | Keys |
|---|---|---:|
| 17a8e92 | MediaOptions and YtDlp | 26 |
| 3582b40 | MediaOptions | 2 |
| 42ebb28 | OutputOptions | 16 |
| dc1307d | PostOptions | 21 |
| dce9574 | Tools | 1 |
| 38412d1 | Selection | 28 |
| 96d4ae4 | Archive | 22 |
| 2c5c8e2 | Transfer | 20 |
| 098f1bd | Advanced and Network | 32 |
| ea92677 and 75d6f64 | MediaOptions | 7 each |
| 50aed89 | Advanced and Preset | 8 |
| ae8d6a6 | Expert | 28 |
| 759e0e3 | Diagnostics | 4 |
| db036b8 | Queue | 2 |

## Text and behavior

- Queue.MetadataUnavailable directs the user to restore the queue and matching metadata together. Queue.MetadataLoading describes an in-progress read. Diagnostics.Center.Counters labels a view. An unconfirmed end remains distinct from a confirmed completion.
- Archive removal retains the media and History. An imported ID has different provenance from a verified publication. Retrying an optional export does not schedule another media transfer. The SponsorBlock messages distinguish no matching segments, rejection, service failure and consent to keep the full file.
- The translation pass used the English call contract, Polish context and each existing dictionary. No external translation service was used. Of the 3,136 additions, 44 equal the English text. IPv4, IPv6 and YouTube occur in all 14, and Extractor is shared terminology in Spanish and Dutch. Existing key order was preserved.
- A literal check exposed Polish `%(pole)s` in template guidance. A cross-file comparison also found German `urls-/items` in batch help. The examples now use `%(field)s` and `urls/items`. Tests protect those examples, `url,quality,container,start,end`, `--classic-ui`, `.%(ext)s`, `%(category)s` and `%(name)s`.
- The advanced editor measures action labels, wraps field captions, moves following rows from their original coordinates and reserves a full-width warning area above the action buttons. The [host measurements](STAGE-3Q2-QUALIFICATION.md#control-coverage) motivated this change. No framework change.

## Maintenance

LocaleRegistry.Supported remains authoritative. The Windows project embeds the JSON files directly. There is no dictionary generation step. LocalizationService.GetResources exposes the individual dictionary before key fallback. The existing display fallback and persisted en/pl aliases remain unchanged. The validator now compares the complete set of format occurrences, including repeated uses, specifiers, alignment and escaped braces. Argument reordering remains legal. The global test reports issue counts and up to five examples per issue kind for every affected locale in one run.

Run this after any Windows resource edit from the checkout root.

```powershell
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false --filter "FullyQualifiedName~LocaleResourceTests"
```

A native-speaker review remains useful for technical terms such as extractor, remux, playlist scope, proxy pacing and publication provenance, especially compact labels and inflection around counters. Automated completeness cannot establish idiom or natural line breaks. Native font fallback and visual review beyond the sampled editor are outstanding.
