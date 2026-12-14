# Versioned yt-dlp capability matrix

Scope is the Windows x64 `yt-dlp.exe` available through MTD 1.4.1’s managed stable release channel on 2026-12-11. That channel follows upstream releases and allows separately validated custom binaries. The captured binary is the reference for this review. A runtime compatibility decision requires the exact installed/leased variant. [Upstream release and checksums](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) · [Parser at release commit](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) · [Post-parse validation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/__init__.py)

## How to read the matrix

The generated table remains the parser reference. Stage 3C records current implementation and evidence independently in the [per-group progress registry](YTDLP-OPTION-PROGRESS.json). The two stable Windows binaries have identical help and parser captures. Evidence for automatic subtitles and all thumbnails is tracked separately from the manual subtitle and one-thumbnail media fixtures. Seventeen planned unavailable groups are counted separately from pending implementation. [Stage 3C qualification](STAGE-3C-QUALIFICATION.md)

Stage 3D uses the same parser reference. The progress registry distinguishes standalone local Expert utilities, the managed queue and bounded typed controls. The 17 unavailable groups were reviewed again with specific reasons and reconsideration gates. Newly supported option spellings still carry narrower source, tool, grammar or platform limits where applicable. [Remaining capabilities](YTDLP-REMAINING-CAPABILITIES.md) · [Stage 3D report](STAGE-3D-REPORT.md)

Stage 3E adds per-group spellings, parser shape, legacy observations, qualified support and test cards to the progress registry. Current support and target route are separate fields. A native Expert utility, a scoped native operation, a managed equivalent and an integrated typed choice carry different evidence. Pending groups can have historically accepted legacy spellings without a qualified app route. The signed runtime envelope can activate an already implemented policy for an independently reviewed build. It cannot change this parser inventory. [Stage 3E report](STAGE-3E-REPORT.md) · [Signed runtime profiles](YTDLP-SIGNED-RUNTIME-PROFILES.md)

Every public `--help` row joins exactly one public parser registration. Its full alias list includes the extra registered spellings the formatter omits. Each positive or negative registration has a row. Shared parser destinations identify related controls, including last-wins booleans and groups that accumulate by key or mutate sets. Conditional semantics, implications and cross-destination conflicts require the review column and upstream validation. Parser defaults describe the registration before source-specific behavior or contradictory flags. An em dash for the default means there was no explicit default in that registration. The JSON inventory includes option source line, action, callback, shared destination and 20 explicit upstream ignore/override relationships, including those involving hidden compatibility options.

The 1.4.1 column combines UI/service use observed in source and the legacy guard result for exact spellings. **Built-in** marks a spelling emitted by a production workflow. **MTD behavior** marks an equivalent or partial behavior in 1.4.1. **pass** means the legacy guard recognizes argv syntax subject to arity and parsing, with functional support still requiring evidence. **conditional** means additional checks apply, such as credential-header rejection. **blocked** means at least one spelling in the embedded parser group is forbidden. **absent** means the exact spelling is absent from the embedded table. The legacy resolver also handles unique long prefixes and known short clusters. New managed controls should use exact canonical spelling and reviewed types. [Existing audit](../../../YTDLP_FEATURE_GAP_AUDIT.md) · [Embedded resource](../../../ModernTubeDownloader/Resources/YtDlpOptions.json) · [Tokenizer](../../../ModernTubeDownloader/Utilities/CommandLineArgumentTokenizer.cs) · [Process and lease owner](../../../ModernTubeDownloader/Services/YtDlpProcessRunner.cs)

| Target route | Qualification required |
| --- | --- |
| Direct | Native or typed functionality already covered in a limited workflow, with that workflow’s semantic boundaries tested. |
| Managed | Equivalent through an app-owned operation, setting or output contract. Record limits of the equivalence. |
| Typed | Implement first-class inputs, constraints and outputs in the shared resolver and qualified contexts. |
| Scoped | Eligible for a reviewed local expert context with a typed policy and preserved managed invariants. |
| Local | Native utility or separately scoped explicit standalone desktop invocation under #118. Review local effects and use a separate result lifecycle. |
| Unavailable | Platform, upstream capability or application policy excludes this route. State the reason and test denial/availability as applicable. |

The Required tests column maps to the [test cards](TEST-STRATEGY.md#capability-matrix-test-cards). Validate a representative accepted value and an invalid value for each grammar where it takes an argument. Cover each alias, reset/negation, stage, key and repetition mode. For available features, verify effects and outputs after argv tests. Functional parity remains tracked under #111–#119.

### Stage 2B Windows activation

The generated inventory preserves the captured 1.4.1 behavior and planned routes. New job snapshots in 1.5.0 activate nine groups for scoped subtitles: manual and automatic write/negate, languages, format, conversion and managed embed/negate. The known Windows x64 binary enables the reviewed route. Fallback retains the advertised historical subset. Supported value grammars, artifacts and qualification limits are recorded separately. [Typed subtitle mapping](YTDLP-FIRST-TYPED-SLICE.md) · [Runtime evidence and catalog refresh](YTDLP-RUNTIME-COMPATIBILITY.md)

### Stage 3A Windows activation

Stage 3A activates 12 public groups on the reviewed Windows VOD target. Exact aliases use the existing pinned catalog. One-option group counts describe policy integration; qualification is per behavior and media case. [Stage 3A report](STAGE-3A-REPORT.md)

| Policy | Groups | Evidence route |
| --- | --- | --- |
| Choice and repeated sort | `--format`, `--format-sort`, `--format-sort-reset` | MTD automatic remains an app-owned route. Native sorting selected one of two HLS variants after a fallback and reset. Exact ID selection ran on the MP4-to-MKV fixture. |
| Format preference flags | `--format-sort-force`, `--no-format-sort-force`, `--prefer-free-formats`, `--no-prefer-free-formats` | Explicit typed opposing choices. The real sort fixture supplies force and no-free; the other directions are bounded by the same profile. A full container preference differential suite remains open. |
| Container operations | `--merge-output-format`, `--remux-video` | One reviewed target each. Qualification probes a merged MKV, checks individual encoded stream hashes for MP4-to-MKV remux and verifies original stream retention after an incompatible WebM remux. |
| Audio | `--extract-audio`, `--audio-format`, `--audio-quality` | One target and reviewed quality input. The real M4A case exercises extraction and source-stream preservation; additional audio outputs, bitrates, and VBR settings require per-codec media fixtures. |
| Inventoried, pending managed activation | `--check-formats`, `--check-all-formats`, `--no-check-formats`, `--video-multistreams`, `--no-video-multistreams`, `--audio-multistreams`, `--no-audio-multistreams`, `--recode-video` | Advanced processing and output contracts remain open. No Windows Stage 3A route implies Android support. |

### Stage 3B implementation accounting

The generated [per-group progress registry](YTDLP-OPTION-PROGRESS.json) joins all 250 public groups to the implementation scope tracked in [the evidence overlay](YTDLP-OPTION-IMPLEMENTATION.json). It distinguishes representative file evidence, integration checks, managed equivalents, baseline behavior and inventory. Regenerate it with `py -3 scripts/Update-YtDlpOptionProgress.py --output docs/development/1.5.0/YTDLP-OPTION-PROGRESS.json`, then run the same script with `--check`. The pinned parser facts remain below. [Stage 3B qualification](STAGE-3B-QUALIFICATION.md)

### Android Local and Remote capability profiles

The generated rows below retain their Windows capture and route evidence. Reuse the canonical option identities and typed constraints on Android through Core. Add a separate build-qualified Android profile keyed by the packaged yt-dlp, CPython, FFmpeg/FFprobe, JS/EJS and optional dependencies, plus ABI, Android API, source and invocation context. Expose pending/unavailable reasons until #131 and #134 verify effects on a physical device. Auth, workspaces, public outputs and logs remain owned by the executing platform. A Remote Mode query uses the paired PC's published capabilities. When a chosen option is unavailable on the phone, keep the target and report the reason before admission. [Android runtime assessment](ANDROID-PLATFORM-ASSESSMENT.md#self-contained-runtime-feasibility-131)

## Dependency and conflict interpretation

- **Argument ownership.** Auth, progress/JSON output, tool installation, workspace and publication are owned by managed services. Current syntactic acceptance cannot certify that an option preserves those contracts.
- **Relationships.** Repeated keyed options can replace or append values; they differ from simple last-wins options. Positive/negative flags may share a destination and may reset earlier values. Time-range bounds, supported formats, archive/filters, native Type conditions and provider dependencies are reviewed at the data/consumer layer.
- **FFmpeg and runtime.** Merge, conversion, subtitle/metadata embedding, chapter operations and LIVE decisions depend on actual stream/container capabilities, tool version and platform. Available runtime/extractor combinations are determined per build and source.
- **Compatibility surface.** Parser-only entries include hidden legacy aliases/options and deprecated no-op registrations. User-defined dynamic aliases are deliberately excluded from the fixed public option count. A built-in preset value remains discoverable under its single public option identity.
- **Source conditions.** Plugin and extractor internals, OS associations, credential access, streaming manifests, account state and upstream errors can affect results. Version-qualified syntax does not imply per-source success.

## Reproduce and refresh

Run from the repository root with PowerShell 7, GitHub CLI and Python 3.10 or later. Use a disposable output directory. Review the upstream source and compare supplied hashes before capture. The collector calls only the verified executable for version/help with config disabled and fetches exact parser files by release commit. The analyzer reads source with Python AST and never imports those files.

```powershell
$tag = '2026.12.06'
$root = Join-Path ([IO.Path]::GetTempPath()) "mtd-ytdlp-$tag-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $root
gh release download $tag -R yt-dlp/yt-dlp -p 'yt-dlp.exe' -p 'SHA2-256SUMS' --dir $root
$expected = (Select-String -LiteralPath (Join-Path $root 'SHA2-256SUMS') -Pattern '^([0-9a-f]{64})\s+\*?yt-dlp\.exe$').Matches.Groups[1].Value
$inventory = Join-Path $root 'capture'
./scripts/Get-YtDlpInventory.ps1 -YtDlpPath (Join-Path $root 'yt-dlp.exe') -ReleaseTag $tag -ExpectedBinarySha256 $expected -OutputDirectory $inventory
$policy = 'docs/development/1.5.0/YTDLP-CAPABILITY-POLICY.json'
py -3.10 scripts/Update-YtDlpOptionCatalog.py $inventory --policy $policy --output (Join-Path $root 'reviewed.json')
py -3.10 scripts/Update-YtDlpOptionCatalog.py $inventory --policy $policy --format markdown --output (Join-Path $root 'matrix.md')
py -3.10 scripts/Test-YtDlpOptionCatalog.py $inventory $policy
```

For a new release, run the analyzer without `--policy`, passing `--compare <prior-reviewed.json>`. It reports added/removed options, changes to spellings, shapes, defaults, help and extracted explicit conflicts, plus preset expansion drift. If parser discovery or help validation fails, review the new registration or formatting and extend the extractor with a targeted fixture. Review post-parse validation and the release diff even when shape counts are identical. Update the version-bound [policy](YTDLP-CAPABILITY-POLICY.json) and rerun the gates before replacing the generated section. The tooling is read-only with respect to the runtime resource. [Runtime catalog activation plan](IMPLEMENTATION-ROADMAP.md#version-aware-tooling-110-119)

## Generated inventory

<!-- BEGIN GENERATED INVENTORY -->

Captured `yt-dlp.exe` version **2026.12.06**.
- Binary SHA-256 `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5`
- Upstream commit `8e2116f51251506f0f041f089695a375b528ed4b`
- help.txt SHA-256 `39309844b3fab7ab6b1a4140055e08d9f6f8dd366c3b802dbbb6c2a6794bcbdd`
- options.py SHA-256 `a50a078d5ce8d59e9814783559a83442de15d8cc43dfb8da2cd6648ba1839672`
- __init__.py SHA-256 `17a973557d2add12472b1b2b045d9d29db8ead6b16908c3f2888df04515790df`
- **250 public groups**, **317 public spellings** (280 displayed), **73 parser-only groups**, **5 named preset values**.
- Planned routes Direct 16, Local 48, Managed 44, Scoped 29, Typed 96, Unavailable 17.

Embedded guard reference `897341241f2bfb2439fe0367f4c7c9ccd29a3828` (292 groups, 363 spellings).

- Added parser spellings (31) `--call-home`, `--cn-verification-proxy`, `--dump-user-agent`, `--include-ads`, `--no-call-home`, `--no-include-ads`, `--no-prefer-avconv`, `--no-prefer-ffmpeg`, `--no-sponskrub`, `--no-sponskrub-cut`, `--no-sponskrub-force`, `--no-write-annotations`, `--no-youtube-include-dash-manifest`, `--no-youtube-include-hls-manifest`, `--no-youtube-skip-dash-manifest`, `--no-youtube-skip-hls-manifest`, `--prefer-avconv`, `--prefer-ffmpeg`, `--sponskrub`, `--sponskrub-args`, `--sponskrub-cut`, `--sponskrub-force`, `--sponskrub-location`, `--write-annotations`, `--xattr-set-filesize`, `--youtube-include-dash-manifest`, `--youtube-include-hls-manifest`, `--youtube-print-sig-code`, `--youtube-skip-dash-manifest`, `--youtube-skip-hls-manifest`, `-C`
- Removed parser spellings (0) —
- Changed arity (0) —
- Changed alias-group membership (0) —

### General Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-h`, `--help` | switch · last value | — | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `--version` | switch · last value | — | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `-U`, `--update` | switch · last value | — | MTD behavior · blocked | Managed · Owning workflow | Tools settings own installation, activation and cancellation. The native switch never modifies a leased managed binary. Shared parser setting with `--no-update`, `--update-to`. | B1 updater and lease |
| `--no-update` | switch · last value | — | MTD behavior · pass | Managed · Owning workflow | Tools settings own installation, activation and cancellation. The native switch never modifies a leased managed binary. Shared parser setting with `--update`, `--update-to`. | B1 updater and lease |
| `--update-to` | 1 × string `[CHANNEL]@[TAG]` · last value | — | MTD behavior · blocked | Managed · Owning workflow | MTD can check/activate a managed release. Arbitrary native channel, version downgrade and self-update of the leased executable have no managed route. Shared parser setting with `--update`, `--no-update`. | B1 updater and lease |
| `-i`, `--ignore-errors` | switch · last value | — | Built-in · blocked | Managed · Owning workflow | Playlist metadata builder uses this flag. In media execution it can mask failed postprocessing, so final media completion retains an independent validation policy. Shared parser setting with `--no-abort-on-error`, `--abort-on-error`. | A1 protocol and authentication |
| `--no-abort-on-error` | switch · last value | — | pass | Typed · VOD/Batch | Native download-error default. Managed queue continues other jobs independently, with explicit per-item outcomes. Shared parser setting with `--ignore-errors`, `--abort-on-error`. | S1 ordered bounded playlist |
| `--abort-on-error`, `--no-ignore-errors` | switch · last value | — | blocked | Typed · VOD/Batch | Explicit fail-fast policy for playlist scope. A failed transfer must still persist its result under its original job identity. Shared parser setting with `--ignore-errors`, `--no-abort-on-error`. | S1 ordered bounded playlist |
| `--list-extractors` | switch · last value | `False` | Built-in · pass | Managed · Owning workflow | Supported Sources uses leased native list/description discovery with bounded output and display cache. Local listing also belongs to #118. | B2 source list and refresh |
| `--extractor-descriptions` | switch · last value | `False` | Built-in · pass | Managed · Owning workflow | Supported Sources uses leased native list/description discovery with bounded output and display cache. Local listing also belongs to #118. | B2 source list and refresh |
| `--use-extractors`, `--ies` | 1 × str `NAMES` · append | `[]` | pass | Scoped · Local named context | Extractor filter syntax includes names, exclusions and matching rules. Evaluate against advertised/available extractors and keep disabled extractors out of supported-source claims. | N1 supported client and source |
| `--default-search` | 1 × string `PREFIX` · last value | — | pass | Typed · VOD/Batch | Expands unqualified input and can create multiple matches. Preview candidates and cap scope before admission. Remote keeps the typed URL subset. | S1 ordered bounded playlist |
| `--ignore-config`, `--no-config` | switch · last value | — | Built-in · pass | Managed · Owning workflow | Managed jobs start with config ignored. Standalone configuration is subject to independent review. | A1 protocol and config isolation |
| `--no-config-locations` | switch · last value | — | MTD behavior · pass | Managed · Owning workflow | Clears custom native configuration paths. Managed config isolation is mandatory across metadata, subtitles, VOD and LIVE. Shared parser setting with `--config-locations`. | A1 protocol and config isolation |
| `--config-locations` | 1 × string `PATH` · append | — | blocked | Local · Standalone desktop | Expert reviews a flattened local configuration, approved relative includes, and fixed aliases. Native preset expansion remains pending. Compatibility values require individual approval. Shared parser setting with `--no-config-locations`. | L2 config effects and ordered expansion |
| `--plugin-dirs` | 1 × str `DIR` · append | `['default']` | blocked | Unavailable · None in MTD | Implicit executable code or remote code loading is outside the proposed MTD execution boundary. External upstream use remains an independent choice. Shared parser setting with `--no-plugin-dirs`. | L3 deny before execution |
| `--no-plugin-dirs` | switch · last value | — | pass | Managed · Owning workflow | Proposed managed plugin isolation policy. The 1.4.1 builders do not explicitly emit this spelling; verify default plugin discoverability in #111. Shared parser setting with `--plugin-dirs`. | A1 protocol and config isolation |
| `--js-runtimes` | 1 × str `RUNTIME[:PATH]` · append | `['deno']` | Built-in · blocked | Managed · Owning workflow | Native ordered runtime list accepts runtime-specific paths. MTD currently leases Deno with a minimum 2.3.0 check in 1.4.1. A custom runtime must be validated before selection. Shared parser setting with `--no-js-runtimes`. | B1 tool version and lease |
| `--no-js-runtimes` | switch · last value | — | blocked | Managed · Owning workflow | Clears configured runtimes. Managed YouTube readiness requires Deno, so absence can only be reported as a capability decision. Shared parser setting with `--js-runtimes`. | B1 tool version and lease |
| `--remote-components` | 1 × str `COMPONENT` · append | `[]` | blocked | Unavailable · None in MTD | Downloads upstream JS challenge components. Requires compatible JS runtime and approved component provenance before any future exposure. Shared parser setting with `--no-remote-components`. | L3 deny before execution |
| `--no-remote-components` | switch · last value | — | pass | Managed · Owning workflow | Native reset is a proposed managed default policy. The 1.4.1 builders do not explicitly emit this spelling. Shared parser setting with `--remote-components`. | A1 protocol and config isolation |
| `--flat-playlist` | switch · last value | `False` | Built-in · blocked | Managed · Owning workflow | Managed metadata/playlist owns error and result handling. The search/analysis route has different semantics from single-media success. Shared parser setting with `--no-flat-playlist`. | A1 protocol and authentication |
| `--no-flat-playlist` | switch · last value | — | MTD behavior · blocked | Managed · Owning workflow | Managed metadata/playlist owns error and result handling. The search/analysis route has different semantics from single-media success. Shared parser setting with `--flat-playlist`. | A1 protocol and authentication |
| `--live-from-start` | switch · last value | — | Built-in · pass | Direct · LIVE and explicit capture | Existing from-start capture option. Availability and DVR window come from the source. Shared parser setting with `--no-live-from-start`. | LIV1 scheduled recording and fallback |
| `--no-live-from-start` | switch · last value | — | MTD behavior · pass | Direct · LIVE and explicit capture | From-now capture is an existing typed policy implemented by omitting the positive flag, not by emitting this spelling. Shared parser setting with `--live-from-start`. | LIV1 scheduled recording and fallback |
| `--wait-for-video` | 1 × string `MIN[-MAX]` · last value | `None` | MTD behavior · pass | Managed · LIVE only | Ordered duration range. LIVE scheduler equivalent uses cancellable scheduling independent of the VOD process slots. Shared parser setting with `--no-wait-for-video`. | LIV1 clock, cancel, expiry |
| `--no-wait-for-video` | switch · last value | — | MTD behavior · pass | Managed · LIVE only | LIVE scheduler owns waiting, backoff and cancellation, independently of native process wait flags. Shared parser setting with `--wait-for-video`. | LIV1 clock, cancel, expiry |
| `--mark-watched` | switch · last value | `False` | blocked | Unavailable · None in MTD | No managed/download context may change account watch state. A standalone opt-in would need separate account and source review. Shared parser setting with `--no-mark-watched`. | L3 deny account mutation |
| `--no-mark-watched` | switch · last value | — | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. Shared parser setting with `--mark-watched`. | L1 console and no side effects |
| `--color` | 1 × str `[STREAM:]POLICY` · replace per key | `{}` | pass | Local · Standalone desktop | Set policy per stream, including plain output. Managed progress parsers keep stable framing. Shared parser setting with `--no-colors`. | L1 console and no side effects |
| `--compat-options` | 1 × str `OPTS` · ordered set mutation | `set()` | pass | Local · Standalone desktop | Expert allows list-formats with explicit format listing. Other values and compatibility bundles remain outside the approved context. | L2 config effects and ordered expansion |
| `--alias` | 2 × str `ALIASES OPTIONS` · define repeatedly | — | blocked | Local · Standalone desktop | Expert can resolve bounded local aliases for single approved switches. Executable aliases and dynamic placeholders stay unavailable. | L2 config effects and ordered expansion |
| `-t`, `--preset-alias` | 1 × str `PRESET` · expand in argument order | — | blocked | Local · Standalone desktop | One of five versioned parser presets. Expands in order, and later arguments can supersede inherited fields. | L2 config effects and ordered expansion |

### Network Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--proxy` | 1 × string `URL` · last value | `None` | pass | Typed · Local network profile | HTTP/HTTPS/SOCKS URL; empty direct mode is meaningful. Redact user information and verify local scope. | N1 proxy, timeout and validation |
| `--socket-timeout` | 1 × float `SECONDS` · last value | `None` | Built-in · pass | Typed · Local network profile | AnalyzeSource inserts its fixed timeout after custom arguments. Normal metadata and VOD use the existing global argument surface; keep per-context time budgets explicit. | N1 proxy, timeout and validation |
| `--source-address` | 1 × string `IP` · last value | `None` | pass | Typed · Local network profile | Requires an available local interface/address consistent with the IP family. Test a stale address and incompatible family. Shared parser setting with `--force-ipv4`, `--force-ipv6`. | N1 proxy, timeout and validation |
| `--impersonate` | 1 × string `CLIENT[:OS]` · last value | `None` | pass | Scoped · Local named context | Requires a compiled-in or optional impersonation backend and a target supported by the exact build. Listing determines availability. | N1 supported client and source |
| `--list-impersonate-targets` | switch · last value | `False` | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `-4`, `--force-ipv4` | switch · last value | — | pass | Typed · Local network profile | Same parser destination as IPv6/source address. Require an explicit selection and confirm the interface. Shared parser setting with `--source-address`, `--force-ipv6`. | N1 proxy, timeout and validation |
| `-6`, `--force-ipv6` | switch · last value | — | pass | Typed · Local network profile | Same parser destination as IPv4/source address. Require an available IPv6 interface and clear failure reporting. Shared parser setting with `--source-address`, `--force-ipv4`. | N1 proxy, timeout and validation |
| `--enable-file-urls` | switch · last value | `False` | blocked | Unavailable · None in MTD | Credential-bearing raw traffic, local URL access and transport trust weakening are excluded from MTD invocation contexts. | L3 no secrets or trust downgrade |

### Geo-restriction

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--geo-verification-proxy` | 1 × string `URL` · last value | `None` | pass | Typed · Local network profile | Proxy used for geo verification; transfer routing remains independently configured. Extractor support varies. | N1 proxy, timeout and validation |
| `--xff` | 1 × string `VALUE` · last value | `'default'` | pass | Typed · Local network profile | Accepts upstream default/never, a country code or IPv4 CIDR. Effect depends on extractor and endpoint policy. Shared parser setting with `--geo-bypass`, `--no-geo-bypass`, `--geo-bypass-country`, `--geo-bypass-ip-block`. | N1 proxy, timeout and validation |

### Video Selection

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-I`, `--playlist-items` | 1 × string `ITEM_SPEC` · last value | `None` | pass | Typed · VOD/Batch | Ordered item/range grammar with steps and negative positions. Negative indexes can require a complete playlist; reject incompatible bounded/lazy resolution. | S1 ordered bounded playlist |
| `--min-filesize` | 1 × string `SIZE` · last value | `None` | pass | Typed · VOD/Batch | Upstream byte expression. Some sources lack a reliable estimate; keep unknown size distinct from zero. | S2 inclusive filters and unknown metadata |
| `--max-filesize` | 1 × string `SIZE` · last value | `None` | pass | Typed · VOD/Batch | Upstream byte expression. Limit applies to the relevant native transfer, not all sidecars or total disk usage. | S2 inclusive filters and unknown metadata |
| `--date` | 1 × string `DATE` · last value | `None` | pass | Typed · VOD/Batch | Exact upload day or relative date grammar. Upstream suppresses date-before and date-after when exact date is set. | S2 inclusive filters and unknown metadata |
| `--datebefore` | 1 × string `DATE` · last value | `None` | pass | Typed · VOD/Batch | Inclusive end of upload range. Exact date takes precedence upstream; validate boundary order and unknown dates. | S2 inclusive filters and unknown metadata |
| `--dateafter` | 1 × string `DATE` · last value | `None` | pass | Typed · VOD/Batch | Inclusive start of upload range. Exact date takes precedence upstream; validate boundary order and unknown dates. | S2 inclusive filters and unknown metadata |
| `--match-filters` | 1 × string `FILTER` · append | — | pass | Typed · VOD/Batch | Repeated expressions use native OR between filters and conjunction inside an expression. Keep unknown fields and break policy explicit. Shared parser setting with `--no-match-filters`. | S2 inclusive filters and unknown metadata |
| `--no-match-filters` | switch · last value | — | pass | Typed · VOD/Batch | Evaluate selection, unknown metadata and break versus skip in reviewed preview. Persist the selected IDs and filter intent. Shared parser setting with `--match-filters`. | S2 inclusive filters and unknown metadata |
| `--break-match-filters` | 1 × string `FILTER` · append | — | pass | Typed · VOD/Batch | A mismatch can stop source iteration. Verify it interacts with the regular filter and per-input scope. Shared parser setting with `--no-break-match-filters`. | S2 inclusive filters and unknown metadata |
| `--no-break-match-filters` | switch · last value | — | pass | Typed · VOD/Batch | Evaluate selection, unknown metadata and break versus skip in reviewed preview. Persist the selected IDs and filter intent. Shared parser setting with `--break-match-filters`. | S2 inclusive filters and unknown metadata |
| `--no-playlist` | switch · last value | `False` | Built-in · blocked | Managed · Owning workflow | Managed metadata/playlist owns error and result handling. The search/analysis route has different semantics from single-media success. Shared parser setting with `--yes-playlist`. | A1 protocol and authentication |
| `--yes-playlist` | switch · last value | — | Built-in · blocked | Managed · Owning workflow | Managed metadata/playlist owns error and result handling. The search/analysis route has different semantics from single-media success. Shared parser setting with `--no-playlist`. | A1 protocol and authentication |
| `--age-limit` | 1 × int `YEARS` · last value | `None` | pass | Typed · VOD/Batch | Nonnegative age preference whose result depends on source metadata. Preserve the unknown-age state. | S2 inclusive filters and unknown metadata |
| `--download-archive` | 1 × string `FILE` · last value | — | pass | Typed · VOD/Batch | Native path format requires explicit import/export care. Managed owner records provider/media IDs after successful publication. Shared parser setting with `--no-download-archive`. | S3 durable archive/restart |
| `--no-download-archive` | switch · last value | — | pass | Typed · VOD/Batch | Resolve archive scopes, successful commit, repeat detection, cancellation and reset through a single app owner. Native file paths and stdin require local review. Shared parser setting with `--download-archive`. | S3 durable archive/restart |
| `--max-downloads` | 1 × int `NUMBER` · last value | `None` | pass | Typed · VOD/Batch | Global native success limit can span inputs. Expose bounded job expansion with explicit scope and stable IDs. | S1 ordered bounded playlist |
| `--break-on-existing` | switch · last value | `False` | pass | Typed · VOD/Batch | Requires archive evidence. Break can apply to the current input or wider traversal according to break-per-input. Shared parser setting with `--no-break-on-existing`. | S3 durable archive/restart |
| `--no-break-on-existing` | switch · last value | — | pass | Typed · VOD/Batch | Resolve archive scopes, successful commit, repeat detection, cancellation and reset through a single app owner. Native file paths and stdin require local review. Shared parser setting with `--break-on-existing`. | S3 durable archive/restart |
| `--break-per-input` | switch · last value | `False` | pass | Typed · VOD/Batch | Changes the reach of archive/filter termination across multiple input URLs. Validate independence between Batch entries. Shared parser setting with `--no-break-per-input`. | S3 durable archive/restart |
| `--no-break-per-input` | switch · last value | — | pass | Typed · VOD/Batch | Resolve archive scopes, successful commit, repeat detection, cancellation and reset through a single app owner. Native file paths and stdin require local review. Shared parser setting with `--break-per-input`. | S3 durable archive/restart |
| `--skip-playlist-after-errors` | 1 × int `N` · last value | `None` | pass | Typed · VOD/Batch | Requires playlist iteration and an explicit failure count budget. Verify unavailable entries and per-input reset. | S1 ordered bounded playlist |

### Authentication Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-u`, `--username` | 1 × string `USERNAME` · last value | — | blocked | Local · Standalone desktop | Conflicts with netrc/netrc-cmd. Upstream can prompt if a password is absent; avoid hidden interactive waits. | N2 masked auth, process exposure and consent |
| `-p`, `--password` | 1 × string `PASSWORD` · last value | — | blocked | Local · Standalone desktop | Requires username upstream. Secure local input design must account for native process argv visibility. | N2 masked auth, process exposure and consent |
| `-2`, `--twofactor` | 1 × string `TWOFACTOR` · last value | — | blocked | Local · Standalone desktop | Requires source support and a credential session. Never persist one-time codes. | N2 masked auth, process exposure and consent |
| `-n`, `--netrc` | switch · last value | `False` | blocked | Local · Standalone desktop | Conflicts with username and netrc-cmd. Native credential file stays local and out of shared profiles. | N2 masked auth, process exposure and consent |
| `--netrc-location` | 1 × string `PATH` · last value | — | blocked | Local · Standalone desktop | Netrc path matters when netrc authentication is enabled. Resolve filesystem scope before use. | N2 masked auth, process exposure and consent |
| `--netrc-cmd` | 1 × string `NETRC_CMD` · last value | — | blocked | Unavailable · None in MTD | Implicit executable code or remote code loading is outside the proposed MTD execution boundary. External upstream use remains an independent choice. | L3 deny before execution |
| `--video-password` | 1 × string `PASSWORD` · last value | — | blocked | Local · Standalone desktop | Source-specific native authentication requires explicit local session and reviewed credential input. Exclude from persistent presets, logs, history and Remote. | N2 masked auth, process exposure and consent |
| `--ap-mso` | 1 × string `MSO` · last value | — | pass | Local · Standalone desktop | Provider identifier must exist in the upstream operator list; extractor support varies. | N2 masked auth, process exposure and consent |
| `--ap-username` | 1 × string `USERNAME` · last value | — | blocked | Local · Standalone desktop | Source-specific native authentication requires explicit local session and reviewed credential input. Exclude from persistent presets, logs, history and Remote. | N2 masked auth, process exposure and consent |
| `--ap-password` | 1 × string `PASSWORD` · last value | — | blocked | Local · Standalone desktop | Requires ap-username upstream. Never persist or export values. | N2 masked auth, process exposure and consent |
| `--ap-list-mso` | switch · last value | `False` | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `--client-certificate` | 1 × string `CERTFILE` · last value | — | blocked | Local · Standalone desktop | PEM certificate and compatible handler/server. Test wrong path, expired cert and missing key. | N2 masked auth, process exposure and consent |
| `--client-certificate-key` | 1 × string `KEYFILE` · last value | — | blocked | Local · Standalone desktop | Depends on the certificate and compatible PEM key. Has no effect without certificate setup. | N2 masked auth, process exposure and consent |
| `--client-certificate-password` | 1 × string `PASSWORD` · last value | — | blocked | Local · Standalone desktop | Depends on encrypted certificate/key material and request backend. Keep the secret outside persistent argv presentation. | N2 masked auth, process exposure and consent |

### Video Format Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-f`, `--format` | 1 × string `FORMAT` · last value | `None` | Built-in · blocked | Managed · Owning workflow | Typed app quality selection uses a subset of native grammar. Validate format ID, multistream constraints and fallback before publishing a choice. Shared parser setting with `--all-formats`. | F1 selection and argv provenance |
| `-S`, `--format-sort` | 1 × str `SORTORDER` · prepend | `[]` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--format-sort-reset`. | F1 format precedence and stream mapping |
| `--format-sort-reset` | switch · last value | — | pass | Typed · VOD/Batch | Resets the earlier accumulated native sort order. Test inherited/preset/explicit order. Shared parser setting with `--format-sort`. | F1 format precedence and stream mapping |
| `--format-sort-force`, `--S-force` | switch · last value | `False` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--no-format-sort-force`. | F1 format precedence and stream mapping |
| `--no-format-sort-force` | switch · last value | `False` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--format-sort-force`. | F1 format precedence and stream mapping |
| `--video-multistreams` | switch · last value | `None` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--no-video-multistreams`. | F1 format precedence and stream mapping |
| `--no-video-multistreams` | switch · last value | — | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--video-multistreams`. | F1 format precedence and stream mapping |
| `--audio-multistreams` | switch · last value | `None` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--no-audio-multistreams`. | F1 format precedence and stream mapping |
| `--no-audio-multistreams` | switch · last value | — | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--audio-multistreams`. | F1 format precedence and stream mapping |
| `--prefer-free-formats` | switch · last value | `False` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--no-prefer-free-formats`. | F1 format precedence and stream mapping |
| `--no-prefer-free-formats` | switch · last value | `False` | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--prefer-free-formats`. | F1 format precedence and stream mapping |
| `--check-formats` | switch · last value | `None` | pass | Typed · VOD/Batch | Native requests can probe format URLs. Check the actual selection and cap network impact. Shared parser setting with `--check-all-formats`, `--no-check-formats`. | F1 format precedence and stream mapping |
| `--check-all-formats` | switch · last value | — | pass | Typed · VOD/Batch | Probes a broader set than check-formats. Bound time and verify cancellation. Shared parser setting with `--check-formats`, `--no-check-formats`. | F1 format precedence and stream mapping |
| `--no-check-formats` | switch · last value | — | pass | Typed · VOD/Batch | Resolve against available source formats. Validate produced streams and preserve safe fallback explanations. Shared parser setting with `--check-formats`, `--check-all-formats`. | F1 format precedence and stream mapping |
| `-F`, `--list-formats` | switch · last value | — | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `--merge-output-format` | 1 × string `FORMAT` · last value | `None` | Built-in · pass | Direct · VOD/Batch | Applies to merging and may have no effect when no merge is needed. Native slash-separated fallback containers exceed the existing single app value. | F1 media container and cut outputs |

### Subtitle Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--write-subs`, `--write-srt` | switch · last value | `False` | Built-in · blocked | Direct · Subtitles and eligible VOD | Manual subtitles workflow; verify language availability, conversion and artifact ownership independently of automatic subtitles. Shared parser setting with `--no-write-subs`. | O2 languages, conversion and embedding |
| `--no-write-subs`, `--no-write-srt` | switch · last value | — | MTD behavior · blocked | Direct · Subtitles and eligible VOD | A typed disabled manual-subtitle choice is represented by omission. Validate manual and automatic sources independently. Shared parser setting with `--write-subs`. | O2 languages, conversion and embedding |
| `--write-auto-subs`, `--write-automatic-subs` | switch · last value | `False` | Built-in · blocked | Direct · Subtitles and eligible VOD | Source must publish automatic subtitles. Test combined source preference and overlapping languages. Shared parser setting with `--no-write-auto-subs`. | O2 languages, conversion and embedding |
| `--no-write-auto-subs`, `--no-write-automatic-subs` | switch · last value | `False` | MTD behavior · blocked | Direct · Subtitles and eligible VOD | A typed disabled automatic-subtitle choice is represented by omission. Preserve enabled manual subtitles. Shared parser setting with `--write-auto-subs`. | O2 languages, conversion and embedding |
| `--list-subs` | switch · last value | `False` | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |
| `--sub-format` | 1 × string `FORMAT` · last value | `'best'` | Built-in · blocked | Direct · Subtitles and eligible VOD | Native fallback chain. The subtitle-only form supplies format preference for conversion; verify artifact format and fallback. | O2 languages, conversion and embedding |
| `--sub-langs`, `--srt-langs` | 1 × str `LANGS` · append | `[]` | Built-in · blocked | Direct · Subtitles and eligible VOD | Comma-separated language/regex inclusion and exclusion. Current MTD values are structured selections, a subset of native expression syntax. | O2 languages, conversion and embedding |

### Download Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-N`, `--concurrent-fragments` | 1 × int `N` · last value | `1` | pass | Typed · VOD/Batch | Positive integer meaningful for native fragmented downloaders. Separate per-process fragment concurrency from global admission. | D1 retry clock and bounded transfers |
| `-r`, `--limit-rate`, `--rate-limit` | 1 × string `RATE` · last value | — | pass | Typed · VOD/Batch | Positive byte rate per process/downloader. Multiple jobs do not share an aggregate cap. | D1 retry clock and bounded transfers |
| `--throttled-rate` | 1 × string `RATE` · last value | — | pass | Typed · VOD/Batch | Native below-threshold behavior can trigger re-extraction. Bound retry amplification in a managed profile. | D1 retry clock and bounded transfers |
| `-R`, `--retries` | 1 × string `RETRIES` · last value | `10` | pass | Typed · VOD/Batch | Count or infinite upstream. Bound managed attempts and distinguish yt-dlp retries from job retries. | D1 retry clock and bounded transfers |
| `--file-access-retries` | 1 × string `RETRIES` · last value | `3` | pass | Typed · VOD/Batch | Upstream file-access retries apply to its files. Managed store locks and app-owned publication have their own policy. | D1 retry clock and bounded transfers |
| `--fragment-retries` | 1 × string `RETRIES` · last value | `10` | pass | Typed · VOD/Batch | Count or infinite upstream for fragmented downloads. Qualify incomplete output under fragment skip/abort policy. | D1 retry clock and bounded transfers |
| `--retry-sleep` | 1 × str `[TYPE:]EXPR` · replace per key | `{}` | pass | Typed · VOD/Batch | Keyed retry scope and fixed/linear/exponential expression. Validate syntax and cap managed delay and total time. | D1 retry clock and bounded transfers |
| `--skip-unavailable-fragments`, `--no-abort-on-unavailable-fragments` | switch · last value | `True` | pass | Typed · VOD/Batch | Native can create partial media. Managed success needs a compatible integrity policy and explicit warning or failure. Shared parser setting with `--abort-on-unavailable-fragments`. | D1 retry clock and bounded transfers |
| `--abort-on-unavailable-fragments`, `--no-skip-unavailable-fragments` | switch · last value | — | pass | Typed · VOD/Batch | Opposite fragment decision. Verify error propagation, canceled retry and retained partial files. Shared parser setting with `--skip-unavailable-fragments`. | D1 retry clock and bounded transfers |
| `--keep-fragments` | switch · last value | `False` | pass | Scoped · Local named context | Fragment-capable transfer only. Keep owned paths and account for retained disk usage. Shared parser setting with `--no-keep-fragments`. | D2 local process workspace and protocols |
| `--no-keep-fragments` | switch · last value | — | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--keep-fragments`. | D2 local process workspace and protocols |
| `--buffer-size` | 1 × string `SIZE` · last value | `'1024'` | pass | Typed · VOD/Batch | Positive byte expression. Test resize interaction and aggregate memory under bounded parallelism. | D1 retry clock and bounded transfers |
| `--resize-buffer` | switch · last value | — | pass | Typed · VOD/Batch | Use bounded per-process transfer profiles. Require manual meaning for upstream infinite counts and preserve application retry ceilings. Shared parser setting with `--no-resize-buffer`. | D1 retry clock and bounded transfers |
| `--no-resize-buffer` | switch · last value | `False` | pass | Typed · VOD/Batch | Use bounded per-process transfer profiles. Require manual meaning for upstream infinite counts and preserve application retry ceilings. Shared parser setting with `--resize-buffer`. | D1 retry clock and bounded transfers |
| `--http-chunk-size` | 1 × string `SIZE` · last value | `None` | pass | Typed · VOD/Batch | Byte count for native HTTP chunking. Behavior depends on range support and selected downloader. | D1 retry clock and bounded transfers |
| `--playlist-random` | switch · last value | — | pass | Typed · VOD/Batch | Upstream lazy playlist disables shuffle. Preserve a deterministic reviewed selection and record ordering explicitly. | S1 ordered bounded playlist |
| `--lazy-playlist` | switch · last value | — | pass | Typed · VOD/Batch | Streaming playlist behavior disables upstream shuffle and reverse. Avoid end-relative selection without a complete list. Shared parser setting with `--no-lazy-playlist`. | S1 ordered bounded playlist |
| `--no-lazy-playlist` | switch · last value | — | pass | Typed · VOD/Batch | Bound scope and preserve media identity before canonical queue admission. Keep end-of-input and failure behavior explicit. Shared parser setting with `--lazy-playlist`. | S1 ordered bounded playlist |
| `--hls-use-mpegts` | switch · last value | `None` | pass | Scoped · Local named context | HLS-specific. Test live and VOD defaults, container detection and interrupted playback. Shared parser setting with `--no-hls-use-mpegts`. | D2 local process workspace and protocols |
| `--no-hls-use-mpegts` | switch · last value | — | pass | Scoped · Local named context | Disables TS selection for HLS. Verify partial-file behavior and correct container probing. Shared parser setting with `--hls-use-mpegts`. | D2 local process workspace and protocols |
| `--download-sections` | 1 × string `REGEX` · append | — | Built-in · pass | Direct · VOD/Batch | Requires FFmpeg for managed trimming. Existing single range is a subset of native repeated chapter regex, time range and source URL range semantics. | F1 media container and cut outputs |
| `--downloader`, `--external-downloader` | 1 × str `[PROTO:]NAME` · replace per key | `{}` | Built-in · blocked | Scoped · Local named context | Keyed protocol-to-downloader mapping. Existing managed FFmpeg route is limited to eligible capture. Tool availability and leases apply. | D2 managed downloader/containment |
| `--downloader-args`, `--external-downloader-args` | 1 × str `NAME:ARGS` · replace per key | `{}` | blocked | Unavailable · None in MTD | Arbitrary downloader parameters may alter executable behavior and output ownership. Even an approved downloader needs a typed profile. | L3 deny before execution |

### Workarounds

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--encoding` | 1 × string `ENCODING` · last value | — | Built-in · pass | Scoped · Local named context | Metadata builders already fix UTF-8. Native non-UTF-8 requires explicit framing and decoding policy. | A1 metadata parser and missing-format failure |
| `--legacy-server-connect` | switch · last value | `False` | pass | Unavailable · None in MTD | Upstream legacy TLS handshake option has no MTD route while secure connection policy is required. | L3 no secrets or trust downgrade |
| `--no-check-certificates` | switch · last value | `False` | pass | Unavailable · None in MTD | Credential-bearing raw traffic, local URL access and transport trust weakening are excluded from MTD invocation contexts. | L3 no secrets or trust downgrade |
| `--prefer-insecure`, `--prefer-unsecure` | switch · last value | — | pass | Unavailable · None in MTD | Native preference for unencrypted transfer has no MTD route. Keep managed transport policy scoped to supported secure behavior. | L3 no secrets or trust downgrade |
| `--add-headers` | 1 × str `FIELD:VALUE` · replace per key | `{}` | conditional | Typed · Local network profile | Repeated header field/value; credential headers are blocked by the current guard. Use scoped non-secret headers and independent credential ownership. | N1 proxy, timeout and validation |
| `--bidi-workaround` | switch · last value | — | pass | Local · Standalone desktop | Console option depends on external rendering tools and platform availability. Do not promise Windows playback or managed output support. | L1 console and no side effects |
| `--sleep-requests` | 1 × float `SECONDS` · last value | — | pass | Typed · VOD/Batch | Use bounded per-process transfer profiles. Require manual meaning for upstream infinite counts and preserve application retry ceilings. | D1 retry clock and bounded transfers |
| `--sleep-interval`, `--min-sleep-interval` | 1 × float `SECONDS` · last value | — | pass | Typed · VOD/Batch | Use bounded per-process transfer profiles. Require manual meaning for upstream infinite counts and preserve application retry ceilings. | D1 retry clock and bounded transfers |
| `--max-sleep-interval` | 1 × float `SECONDS` · last value | — | pass | Typed · VOD/Batch | Requires sleep-interval and must be greater than or equal to it. Verify the range with a deterministic clock. | D1 retry clock and bounded transfers |
| `--sleep-subtitles` | 1 × float `SECONDS` · last value | `0` | pass | Typed · VOD/Batch | Use bounded per-process transfer profiles. Require manual meaning for upstream infinite counts and preserve application retry ceilings. | D1 retry clock and bounded transfers |

### Verbosity and Simulation Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-q`, `--quiet` | switch · last value | `None` | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. Shared parser setting with `--no-quiet`. | L1 console and no side effects |
| `--no-quiet` | switch · last value | — | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. Shared parser setting with `--quiet`. | L1 console and no side effects |
| `--no-warnings` | switch · last value | `False` | Built-in · pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. | L1 console and no side effects |
| `-s`, `--simulate` | switch · last value | `None` | blocked | Local · Standalone desktop | Suppresses media download and writes in normal native simulation. Review combinations with explicit native output/update actions. Shared parser setting with `--no-simulate`. | L1 output and L2 file review |
| `--no-simulate` | switch · last value | — | Built-in · blocked | Managed · Owning workflow | Progress, line framing and final file marker are owned by app invocation. Custom protocols belong to local utility mode after review. Shared parser setting with `--simulate`. | A1 progress and final path |
| `--ignore-no-formats-error` | switch · last value | `False` | pass | Scoped · Local named context | Scope the switch by invocation. Record partial or format-unavailable outcomes explicitly and preserve queue failure semantics. Shared parser setting with `--no-ignore-no-formats-error`. | A1 metadata parser and missing-format failure |
| `--no-ignore-no-formats-error` | switch · last value | — | pass | Scoped · Local named context | Scope the switch by invocation. Record partial or format-unavailable outcomes explicitly and preserve queue failure semantics. Shared parser setting with `--ignore-no-formats-error`. | A1 metadata parser and missing-format failure |
| `--skip-download`, `--no-download` | switch · last value | `False` | Built-in · pass | Managed · Owning workflow | Metadata/subtitle builders use this flag for targeted contracts. Native skip-download can still emit sidecars. | A1 protocol and authentication |
| `-O`, `--print` | 1 × str `[WHEN:]TEMPLATE` · append per stage (video by default) | `{}` | Built-in · blocked | Local · Standalone desktop | Native stage and template affect output and implied simulation. Managed VOD owns its separate after-move file marker. | L1 output and L2 file review |
| `--print-to-file` | 2 × str `[WHEN:]TEMPLATE FILE` · append per stage (video by default) | `{}` | blocked | Local · Standalone desktop | Expert accepts one approved public field and a fixed private report filename. Explicit export creates a new file without overwriting an existing file. | L1 output and L2 file review |
| `-j`, `--dump-json` | switch · last value | `False` | blocked | Local · Standalone desktop | Native per-entry JSON and implied simulation. Validate one-row-per-item semantics and redact any product-managed evidence. | L1 output and L2 file review |
| `-J`, `--dump-single-json` | switch · last value | `False` | Built-in · blocked | Managed · Owning workflow | Managed metadata runner selects structured mode and sanitizes retained output. Native result can contain playlist JSON and source-sensitive fields. | A1 protocol and authentication |
| `--force-write-archive`, `--force-write-download-archive`, `--force-download-archive` | switch · last value | `False` | pass | Local · Standalone desktop | Requires an archive; native execution can update it during simulation. Keep outside MTD success-only archive semantics. | L2 and S3 archive side effects |
| `--newline` | switch · last value | `False` | Built-in · pass | Managed · Owning workflow | Progress, line framing and final file marker are owned by app invocation. Custom protocols belong to local utility mode after review. | A1 progress and final path |
| `--no-progress` | switch · last value | `None` | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. Shared parser setting with `--progress`. | L1 console and no side effects |
| `--progress` | switch · last value | — | Built-in · pass | Managed · Owning workflow | The VOD/LIVE builder uses an owned progress protocol. Keep user logging preferences independent of parser markers. Shared parser setting with `--no-progress`. | A1 progress and final path |
| `--console-title` | switch · last value | `False` | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. | L1 console and no side effects |
| `--progress-template` | 1 × str `[TYPES:]TEMPLATE` · replace per key | `{}` | Built-in · blocked | Managed · Owning workflow | Output type and format are owned by the managed parser contract. Keep its markers stable under other options. | A1 progress and final path |
| `--progress-delta` | 1 × float `SECONDS` · last value | `0` | Built-in · pass | Managed · Owning workflow | Progress, line framing and final file marker are owned by app invocation. Custom protocols belong to local utility mode after review. | A1 progress and final path |
| `-v`, `--verbose` | switch · last value | `False` | blocked | Local · Standalone desktop | Can expose config, source URLs and paths. Keep local-only with a reviewed redaction/retention policy. | L1 output and L2 file review |
| `--dump-pages` | switch · last value | `False` | blocked | Local · Standalone desktop | Page content can contain secrets. Local use depends on an isolated non-secret run, bounded output and explicit review. | L1 output and L2 file review |
| `--write-pages` | switch · last value | `False` | blocked | Local · Standalone desktop | Can persist private response bodies. Local fixture and destination review are required; never export through Diagnostics automatically. | L1 output and L2 file review |
| `--print-traffic` | switch · last value | `False` | blocked | Unavailable · None in MTD | Credential-bearing raw traffic, local URL access and transport trust weakening are excluded from MTD invocation contexts. | L3 no secrets or trust downgrade |

### Filesystem Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-a`, `--batch-file` | 1 × string `FILE` · last value | — | MTD behavior · blocked | Managed · Batch preview and canonical admission | MTD import parses finite reviewed inputs. Native filename or stdin does not belong to Remote or scheduled jobs. Shared parser setting with `--no-batch-file`. | S1 input size, consent and duplicate identity |
| `--no-batch-file` | switch · last value | — | MTD behavior · pass | Managed · Batch preview and canonical admission | Batch Import supplies bounded read, validation, review and durable admission. Native stdin or native archive integration is a standalone case. Shared parser setting with `--batch-file`. | S1 input size, consent and duplicate identity |
| `-P`, `--paths` | 1 × str `[TYPES:]PATH` · replace per key | `{}` | Built-in · blocked | Managed · Owning workflow | Keyed home/temp/output-type root. Absolute output templates can override upstream path choice. MTD composes owned workspace paths. | O1 staging collision and atomic publish |
| `-o`, `--output` | 1 × str `[TYPES:]TEMPLATE` · replace per key | `{}` | Built-in · blocked | Managed · Owning workflow | Keyed template by output type. Empty/absolute templates and multi-output semantics can invalidate the app file contract; typed template subset needs preview. | O1 staging collision and atomic publish |
| `--output-na-placeholder` | 1 × string `TEXT` · last value | `'NA'` | pass | Typed · VOD/Batch | Template substitution for unavailable metadata. Sanitize reserved names and test collisions after expansion. | O1 Windows names, templates and volumes |
| `--restrict-filenames` | switch · last value | `False` | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--no-restrict-filenames`. | O1 Windows names, templates and volumes |
| `--no-restrict-filenames` | switch · last value | — | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--restrict-filenames`. | O1 Windows names, templates and volumes |
| `--windows-filenames` | switch · last value | `None` | Built-in · pass | Managed · Owning workflow | Application owns workspace and final output, including collision guard and sanitized file names. Shared parser setting with `--no-windows-filenames`. | O1 staging collision and atomic publish |
| `--no-windows-filenames` | switch · last value | — | pass | Unavailable · None in MTD | Managed output cannot disable mandatory Windows naming guarantees or overwrite originals. Independent native execution requires separate ownership policy and is outside this route. Shared parser setting with `--windows-filenames`. | O1 path containment and collision denial |
| `--trim-filenames`, `--trim-file-names` | 1 × int `LENGTH` · last value | `0` | Built-in · pass | Managed · Owning workflow | Current builder caps length at 180 before extension. Validate actual Windows path length when folders and sidecars are included. | O1 staging collision and atomic publish |
| `-w`, `--no-overwrites` | switch · last value | `None` | Built-in · pass | Managed · Owning workflow | The VOD builder emits this first, and final placement has app-owned path policy. Additional arguments must never reassess an owned destination. Shared parser setting with `--force-overwrites`, `--no-force-overwrites`. | O1 staging collision and atomic publish |
| `--force-overwrites`, `--yes-overwrites` | switch · last value | — | pass | Unavailable · None in MTD | Upstream implies no continuation. MTD prevents unauthorized replacement and retains original files on failed publication. Shared parser setting with `--no-overwrites`, `--no-force-overwrites`. | O1 path containment and collision denial |
| `--no-force-overwrites` | switch · last value | — | pass | Scoped · Local named context | Upstream differs from no-overwrites. Validate initial/intermediate/file-specific replacement policy and resume. Shared parser setting with `--no-overwrites`, `--force-overwrites`. | D2 interrupted fragments and cleanup |
| `-c`, `--continue` | switch · last value | `True` | pass | Scoped · Local named context | MTD permits partial append only for qualified direct media with verified prefix, strong ETag and exact HTTP range. Other VOD starts fresh. Shared parser setting with `--no-continue`. | D2 interrupted fragments and cleanup |
| `--no-continue` | switch · last value | — | pass | Scoped · Local named context | Resolve against workspace ownership and publication contract. Require isolated resume/restart evidence before enabling for jobs. Shared parser setting with `--continue`. | D2 interrupted fragments and cleanup |
| `--part` | switch · last value | `False` | pass | Scoped · Local named context | Resolve against workspace ownership and publication contract. Require isolated resume/restart evidence before enabling for jobs. Shared parser setting with `--no-part`. | D2 interrupted fragments and cleanup |
| `--no-part` | switch · last value | — | pass | Scoped · Local named context | Direct writes can be interpreted as final files after interruption. Require an isolated output contract. Shared parser setting with `--part`. | D2 interrupted fragments and cleanup |
| `--mtime` | switch · last value | `None` | pass | Typed · VOD/Batch | Native Last-Modified timestamp differs from MTD creation time derived from publication metadata. Test both independently. Shared parser setting with `--no-mtime`. | O1 Windows names, templates and volumes |
| `--no-mtime` | switch · last value | — | Built-in · pass | Managed · Owning workflow | Existing VOD builder disables native mtime. MTD can assign creation time separately. Shared parser setting with `--mtime`. | O1 staging collision and atomic publish |
| `--write-description` | switch · last value | `False` | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--no-write-description`. | O1 Windows names, templates and volumes |
| `--no-write-description` | switch · last value | — | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--write-description`. | O1 Windows names, templates and volumes |
| `--write-info-json` | switch · last value | `None` | MTD behavior · blocked | Managed · Owning workflow | Native metadata can contain sensitive nested fields. MTD emits sanitized JSON through its own writer and covers a subset of the native file layout. Shared parser setting with `--no-write-info-json`. | O2 sanitized sidecar and redaction |
| `--no-write-info-json` | switch · last value | — | MTD behavior · pass | Managed · Owning workflow | Explicit MTD option can disable sidecar output; central metadata policy remains a separate setting. Shared parser setting with `--write-info-json`. | O2 sanitized sidecar and redaction |
| `--write-playlist-metafiles` | switch · last value | `None` | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--no-write-playlist-metafiles`. | O1 Windows names, templates and volumes |
| `--no-write-playlist-metafiles` | switch · last value | — | pass | Typed · VOD/Batch | Windows-safe name policy remains enforced. Preview the sanitized output and reject ambiguous multi-output or unowned destinations. Shared parser setting with `--write-playlist-metafiles`. | O1 Windows names, templates and volumes |
| `--clean-info-json`, `--clean-infojson` | switch · last value | `None` | MTD behavior · pass | Managed · Owning workflow | DownloadPostProcessor owns the sanitized metadata export and per-job sidecar preference. Native metadata dumps/embedding require independent review. Shared parser setting with `--no-clean-info-json`. | O2 sanitized sidecar and redaction |
| `--no-clean-info-json`, `--no-clean-infojson` | switch · last value | — | blocked | Unavailable · None in MTD | Credential-bearing raw traffic, local URL access and transport trust weakening are excluded from MTD invocation contexts. Shared parser setting with `--clean-info-json`. | L3 no secrets or trust downgrade |
| `--write-comments`, `--get-comments` | switch · last value | `False` | pass | Typed · VOD/Batch | Extractor-dependent. Upstream may imply writing info JSON; enforce sanitization and independent size limits. Shared parser setting with `--no-write-comments`. | O2 sanitized comments and sidecars |
| `--no-write-comments`, `--no-get-comments` | switch · last value | — | pass | Typed · VOD/Batch | Source capability and content sizes vary. Own and sanitize output before either final publication or persistence. Shared parser setting with `--write-comments`. | O2 sanitized comments and sidecars |
| `--load-info-json` | 1 × string `FILE` · last value | — | blocked | Local · Standalone desktop | Local approved JSON input only. Reject incompatible native execution claims if the file, credentials or URLs cannot be safely reviewed. | L1 output and L2 file review |
| `--cookies` | 1 × string `FILE` · last value | — | Built-in · blocked | Managed · Local auth owner | Native jar may be read and written. Managed auth prepares a temporary scoped copy and redacts paths and secrets. Shared parser setting with `--no-cookies`. | N2 cookie consent, revocation and cleanup |
| `--no-cookies` | switch · last value | — | MTD behavior · blocked | Managed · Local auth owner | YtDlpAuthenticationProvider owns consent, scoped cookie sources and temporary leases. Browser sync uses the existing bridge. Shared parser setting with `--cookies`. | N2 cookie consent, revocation and cleanup |
| `--cookies-from-browser` | 1 × string `BROWSER[+KEYRING][:PROFILE][::CONTAINER]` · last value | — | MTD behavior · blocked | Managed · Local auth owner | Native values depend on browser, keyring, profile and container. MTD uses its own supported local consent/import or bridge flow. Shared parser setting with `--no-cookies-from-browser`. | N2 cookie consent, revocation and cleanup |
| `--no-cookies-from-browser` | switch · last value | — | MTD behavior · blocked | Managed · Local auth owner | YtDlpAuthenticationProvider owns consent, scoped cookie sources and temporary leases. Browser sync uses the existing bridge. Shared parser setting with `--cookies-from-browser`. | N2 cookie consent, revocation and cleanup |
| `--cache-dir` | 1 × string `DIR` · last value | `None` | pass | Local · Standalone desktop | Native cache has a separate owner and directory. Confirm local path scope and examine behavior with a populated disposable cache. Shared parser setting with `--no-cache-dir`. | L2 bounded local paths and deletion review |
| `--no-cache-dir` | switch · last value | — | pass | Local · Standalone desktop | Native cache has a separate owner and directory. Confirm local path scope and examine behavior with a populated disposable cache. Shared parser setting with `--cache-dir`. | L2 bounded local paths and deletion review |
| `--rm-cache-dir` | switch · last value | — | pass | Local · Standalone desktop | Native directory deletion is distinct from MTD tool or thumbnail maintenance. Requires isolated app-owned CLI cache. | L2 bounded local paths and deletion review |

### Thumbnail Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--write-thumbnail` | switch · last value | `False` | MTD behavior · pass | Managed · Owning workflow | MTD covers a bounded single preview or explicit thumbnail tool. Exact native output filenames and timing differ. Shared parser setting with `--no-write-thumbnail`, `--write-all-thumbnails`. | O2 thumbnail availability and retention |
| `--no-write-thumbnail` | switch · last value | — | MTD behavior · pass | Managed · Owning workflow | Existing MTD thumbnail preference/cache/download path covers a bounded single preview. Qualify explicit native file output separately. Shared parser setting with `--write-thumbnail`, `--write-all-thumbnails`. | O2 thumbnail availability and retention |
| `--write-all-thumbnails` | switch · last value | — | pass | Typed · VOD/Batch | Multiple potential outputs per media. Bound candidate count, dimensions and final artifact discovery. Shared parser setting with `--write-thumbnail`, `--no-write-thumbnail`. | O2 sidecar naming and multiplicity |
| `--list-thumbnails` | switch · last value | `False` | pass | Local · Standalone desktop | Native utility, with normal exit status and no queue record. | L1 utility exit/output |

### Internet Shortcut Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--write-link` | switch · last value | `False` | pass | Typed · VOD/Batch | Account for outputs without creating a false media result. Require explicit directory ownership and Windows-safe naming. | O2 sidecar naming and multiplicity |
| `--write-url-link` | switch · last value | `False` | pass | Typed · VOD/Batch | Account for outputs without creating a false media result. Require explicit directory ownership and Windows-safe naming. | O2 sidecar naming and multiplicity |
| `--write-webloc-link` | switch · last value | `False` | pass | Local · Standalone desktop | Native can create a webloc artifact; handling as an Internet shortcut depends on the macOS association. | O2 artifact with platform-specific open |
| `--write-desktop-link` | switch · last value | `False` | pass | Local · Standalone desktop | Native can create a desktop-entry artifact; handling the entry depends on the desktop environment. | O2 artifact with platform-specific open |

### Post-Processing Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `-x`, `--extract-audio` | switch · last value | `False` | MTD behavior · pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. | F2 probe actual postprocess output |
| `--audio-format` | 1 × string `FORMAT` · last value | `'best'` | MTD behavior · pass | Typed · VOD/Batch | Requires extract-audio and compatible FFmpeg encoder. Native format grammar includes mappings. | F2 probe actual postprocess output |
| `--audio-quality` | 1 × string `QUALITY` · last value | `'5'` | pass | Typed · VOD/Batch | Requires extraction/transcoding. Upstream accepts quality or bitrate syntax; selected encoder determines actual effect. | F2 probe actual postprocess output |
| `--remux-video` | 1 × string `FORMAT` · last value | `None` | MTD behavior · pass | Typed · VOD/Batch | Changes container without encoding if compatible. Upstream recode-video wins when both are set. | F2 probe actual postprocess output |
| `--recode-video` | 1 × string `FORMAT` · last value | `None` | MTD behavior · pass | Typed · VOD/Batch | Re-encodes using FFmpeg; requires explicit user intent, disk reserve and stream verification. | F2 probe actual postprocess output |
| `--postprocessor-args`, `--ppa` | 1 × str `NAME:ARGS` · replace per key | `{}` | blocked | Unavailable · None in MTD | Arbitrary arguments alter FFmpeg or postprocessor behavior. Expose bounded typed codecs and transforms only. | L3 deny before execution |
| `-k`, `--keep-video` | switch · last value | `False` | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--no-keep-video`. | D2 local process workspace and protocols |
| `--no-keep-video` | switch · last value | — | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--keep-video`. | D2 local process workspace and protocols |
| `--post-overwrites` | switch · last value | — | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--no-post-overwrites`. | D2 local process workspace and protocols |
| `--no-post-overwrites` | switch · last value | `False` | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--post-overwrites`. | D2 local process workspace and protocols |
| `--embed-subs` | switch · last value | `False` | MTD behavior · blocked | Direct · Subtitles and eligible VOD | Requires supported subtitle source, FFmpeg and output container. Existing MTD validation limits supported combinations. Shared parser setting with `--no-embed-subs`. | O2 languages, conversion and embedding |
| `--no-embed-subs` | switch · last value | — | MTD behavior · blocked | Direct · Subtitles and eligible VOD | A sidecar or disabled mode omits the native embed option. Verify independent FFmpeg placement with the selected container. Shared parser setting with `--embed-subs`. | O2 languages, conversion and embedding |
| `--embed-thumbnail` | switch · last value | `False` | pass | Typed · VOD/Batch | Requires supported image and container; tool support varies. Test fallback and source preservation. Shared parser setting with `--no-embed-thumbnail`. | F2 probe actual postprocess output |
| `--no-embed-thumbnail` | switch · last value | — | pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. Shared parser setting with `--embed-thumbnail`. | F2 probe actual postprocess output |
| `--embed-metadata`, `--add-metadata` | switch · last value | `False` | pass | Typed · VOD/Batch | May imply chapter embedding and conditional info-json attachment upstream. Keep metadata sanitization explicit. Shared parser setting with `--no-embed-metadata`. | F2 probe actual postprocess output |
| `--no-embed-metadata`, `--no-add-metadata` | switch · last value | — | pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. Shared parser setting with `--embed-metadata`. | F2 probe actual postprocess output |
| `--embed-chapters`, `--add-chapters` | switch · last value | `None` | Built-in · blocked | Scoped · Local named context | Can be implied by metadata or SponsorBlock marking. Validate container support and true negative override. Shared parser setting with `--no-embed-chapters`. | F2 chapter and multi-output ownership |
| `--no-embed-chapters`, `--no-add-chapters` | switch · last value | — | pass | Scoped · Local named context | Only qualified file shapes and explicit playlist context. Confirm outputs and canonical identity before admitting a multi-output job. Shared parser setting with `--embed-chapters`. | F2 chapter and multi-output ownership |
| `--embed-info-json` | switch · last value | `None` | blocked | Local · Standalone desktop | Native attachment may contain credentials, URLs or local paths. Inspect a fixture against sanitized product expectations and actual MKV support. Shared parser setting with `--no-embed-info-json`. | O2 metadata sensitivity and container |
| `--no-embed-info-json` | switch · last value | — | pass | Local · Standalone desktop | Native attachment may expose unsanitized fields. Review destination and privacy, and verify actual container support. Shared parser setting with `--embed-info-json`. | O2 metadata sensitivity and container |
| `--parse-metadata` | 1 × str `[WHEN:]FROM:TO` · append per stage (pre_process by default) | `{}` | pass | Typed · VOD/Batch | Repeated by stage, validates field mapping upstream. Protect app-owned final paths and scrub sensitive values before storing. Shared parser setting with `--replace-in-metadata`. | F2 probe actual postprocess output |
| `--replace-in-metadata` | 3 × str `[WHEN:]FIELDS REGEX REPLACE` · append per stage (pre_process by default) | `{}` | pass | Typed · VOD/Batch | Three ordered values per occurrence, including regex and replacement. Bound regex and preserve escaping/Unicode. Shared parser setting with `--parse-metadata`. | F2 probe actual postprocess output |
| `--xattrs`, `--xattr` | switch · last value | `False` | pass | Unavailable · Windows managed installation | Native xattr support depends on OS/filesystem facilities. Windows x64 managed workflows offer no compatible xattr writer. | O2 platform evidence |
| `--concat-playlist` | 1 × string `POLICY` · last value | `'multi_video'` | pass | Scoped · Local named context | Requires consistent compatible playlist streams and verified result identity. Conflicts with one-job/one-media assumptions. | F2 chapter and multi-output ownership |
| `--fixup` | 1 × string `POLICY` · last value | `None` | pass | Typed · VOD/Batch | Native repair policies depend on media and FFmpeg. Verify which policy runs and what it changes. | F2 probe actual postprocess output |
| `--ffmpeg-location` | 1 × string `PATH` · last value | — | Built-in · blocked | Managed · Owning workflow | The Windows adapter binds the leased FFmpeg installation directory for invocations that require FFmpeg. ffmpeg-location selects FFmpeg or its containing directory; FFprobe is validated with the tool set. Deno uses js-runtimes independently. | B1 tool version and lease |
| `--exec` | 1 × str `[WHEN:]CMD` · append per stage (after_move by default) | `{}` | blocked | Unavailable · None in MTD | Implicit executable code or remote code loading is outside the proposed MTD execution boundary. External upstream use remains an independent choice. Shared parser setting with `--no-exec`. | L3 deny before execution |
| `--no-exec` | switch · last value | — | pass | Local · Standalone desktop | Console presentation or explicit upstream session control, without an MTD progress/History contract. Shared parser setting with `--exec`. | L1 console and no side effects |
| `--convert-subs`, `--convert-sub`, `--convert-subtitles` | 1 × string `FORMAT` · last value | `None` | Built-in · blocked | Direct · Subtitles and eligible VOD | Requires compatible subtitle input and converter; native 'none' disables conversion. Existing pickers cover supported formats. | O2 languages, conversion and embedding |
| `--convert-thumbnails` | 1 × string `FORMAT` · last value | `None` | pass | Typed · VOD/Batch | Typed sidecars use JPEG by default, PNG or WebP. The FFmpeg route checks encoded format, dimensions and output size. Native conversion maps are pending. | F2 probe actual postprocess output |
| `--split-chapters`, `--split-tracks` | switch · last value | `False` | pass | Typed · VOD/Batch | Produces multiple output files; require chapter metadata, FFmpeg and a multi-output commit contract. Shared parser setting with `--no-split-chapters`. | F2 probe actual postprocess output |
| `--no-split-chapters`, `--no-split-tracks` | switch · last value | — | pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. Shared parser setting with `--split-chapters`. | F2 probe actual postprocess output |
| `--remove-chapters` | 1 × string `REGEX` · append | — | pass | Typed · VOD/Batch | Repeated regex/timestamp selections require FFmpeg and verified output timing. Test invalid timestamps and interactions with SponsorBlock. Shared parser setting with `--no-remove-chapters`. | F2 probe actual postprocess output |
| `--no-remove-chapters` | switch · last value | — | pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. Shared parser setting with `--remove-chapters`. | F2 probe actual postprocess output |
| `--force-keyframes-at-cuts` | switch · last value | `False` | pass | Typed · VOD/Batch | Meaningful when cutting; can require re-encoding and more CPU/time. Compare stream fidelity and duration. Shared parser setting with `--no-force-keyframes-at-cuts`. | F2 probe actual postprocess output |
| `--no-force-keyframes-at-cuts` | switch · last value | — | pass | Typed · VOD/Batch | Require supported FFmpeg and output formats where applicable. Compare streams and keep originals on failure. Shared parser setting with `--force-keyframes-at-cuts`. | F2 probe actual postprocess output |
| `--use-postprocessor` | 1 × str `NAME[:ARGS]` · append | `[]` | blocked | Unavailable · None in MTD | Implicit executable code or remote code loading is outside the proposed MTD execution boundary. External upstream use remains an independent choice. | L3 deny before execution |

### SponsorBlock Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--sponsorblock-mark` | 1 × str `CATS` · ordered set mutation | `set()` | Built-in · blocked | Direct · VOD/Batch | Existing Mark mode creates chapters when supported. Verify no matches, disabled categories and offline API. | F3 SponsorBlock Mark/Remove and offline |
| `--sponsorblock-remove` | 1 × str `CATS` · ordered set mutation | `set()` | Built-in · blocked | Direct · VOD/Batch | Existing Remove mode requires FFmpeg and a compatible range/subtitle policy. Validate duration and media integrity. | F3 SponsorBlock Mark/Remove and offline |
| `--sponsorblock-chapter-title` | 1 × string `TEMPLATE` · last value | `DEFAULT_SPONSORBLOCK_CHAPTER_TITLE` | blocked | Scoped · Local named context | Allow only a reviewed template or endpoint profile. SponsorBlock must be enabled and provider availability determines results. | F3 template endpoint and privacy |
| `--no-sponsorblock` | switch · last value | `False` | MTD behavior · blocked | Direct · VOD/Batch | Clears native mark/remove sets. MTD explicit Off remains authoritative. | F3 SponsorBlock Mark/Remove and offline |
| `--sponsorblock-api` | 1 × string `URL` · last value | `'https://sponsor.ajay.app'` | blocked | Scoped · Local named context | Endpoint matters only when marks or removals are enabled. Require typed local endpoint policy and review source-ID disclosure. | F3 template endpoint and privacy |

### Extractor Options

| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |
| --- | --- | --- | --- | --- | --- | --- |
| `--extractor-retries` | 1 × string `RETRIES` · last value | `3` | pass | Typed · Local network profile | Use per-source typed settings with bounded retries and secret references. Network/protocol availability depends on the extractor and installation. | N1 proxy, timeout and validation |
| `--allow-dynamic-mpd`, `--no-ignore-dynamic-mpd` | switch · last value | `True` | pass | Scoped · Local named context | Only DASH dynamic manifests. Verify timing, cancellation and extractor/downloader capability. Shared parser setting with `--ignore-dynamic-mpd`. | D2 local process workspace and protocols |
| `--ignore-dynamic-mpd`, `--no-allow-dynamic-mpd` | switch · last value | — | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--allow-dynamic-mpd`. | D2 local process workspace and protocols |
| `--hls-split-discontinuity` | switch · last value | `False` | pass | Scoped · Local named context | HLS-specific format splitting can change available formats/results. Test live manifests with discontinuities. Shared parser setting with `--no-hls-split-discontinuity`. | D2 local process workspace and protocols |
| `--no-hls-split-discontinuity` | switch · last value | — | pass | Scoped · Local named context | Only contexts with proven intermediate ownership and protocol compatibility. Keep recovery and final publication authoritative. Shared parser setting with `--hls-split-discontinuity`. | D2 local process workspace and protocols |
| `--extractor-args` | 1 × str `IE_KEY:ARGS` · replace per key | `{}` | blocked | Scoped · Local named context | Keyed backend-specific grammar and availability. Version the allowlist and exclude executable, unsupported and secret-bearing values from portable presets. | N1 supported client and source |

### Preset alias values

These values expand at their position in argv. Each needs order, reset/override and unknown-value tests in local mode.

| Value | Parser expansion |
| --- | --- |
| `mp3` | `-f`, `ba[acodec^=mp3]/ba/b`, `-x`, `--audio-format`, `mp3` |
| `aac` | `-f`, `ba[acodec^=aac]/ba[acodec^=mp4a.40.]/ba/b`, `-x`, `--audio-format`, `aac` |
| `mp4` | `--merge-output-format`, `mp4`, `--remux-video`, `mp4`, `-S`, `vcodec:h264,lang,quality,res,fps,hdr:12,acodec:aac` |
| `mkv` | `--merge-output-format`, `mkv`, `--remux-video`, `mkv` |
| `sleep` | `--sleep-subtitles`, `5`, `--sleep-requests`, `0.75`, `--sleep-interval`, `10`, `--max-sleep-interval`, `20` |

### Parser-only groups

These spellings are hidden upstream. Existing guard recognition is compatibility evidence only.

| Spellings | Arity | Upstream disposition |
| --- | --- | --- |
| `--force-generic-extractor` | 0 | Hidden compatibility/internal option |
| `--no-colors`, `--no-colours` | 0 | Hidden compatibility/internal option |
| `--geo-bypass` | 0 | Hidden compatibility/internal option |
| `--no-geo-bypass` | 0 | Hidden compatibility/internal option |
| `--geo-bypass-country` | 1 | Hidden compatibility/internal option |
| `--geo-bypass-ip-block` | 1 | Hidden compatibility/internal option |
| `--playlist-start` | 1 | Hidden compatibility/internal option |
| `--playlist-end` | 1 | Hidden compatibility/internal option |
| `--match-title` | 1 | Hidden compatibility/internal option |
| `--reject-title` | 1 | Hidden compatibility/internal option |
| `--min-views` | 1 | Hidden compatibility/internal option |
| `--max-views` | 1 | Hidden compatibility/internal option |
| `--break-on-reject` | 0 | Hidden compatibility/internal option |
| `--all-formats` | 0 | Hidden compatibility/internal option |
| `--list-formats-as-table` | 0 | Hidden compatibility/internal option |
| `--list-formats-old`, `--no-list-formats-as-table` | 0 | Hidden compatibility/internal option |
| `--allow-unplayable-formats` | 0 | Hidden compatibility/internal option |
| `--no-allow-unplayable-formats` | 0 | Hidden compatibility/internal option |
| `--all-subs` | 0 | Hidden compatibility/internal option |
| `--test` | 0 | Hidden compatibility/internal option |
| `--playlist-reverse` | 0 | Hidden compatibility/internal option |
| `--no-playlist-reverse` | 0 | Hidden compatibility/internal option |
| `--hls-prefer-native` | 0 | Hidden compatibility/internal option |
| `--hls-prefer-ffmpeg` | 0 | Hidden compatibility/internal option |
| `--user-agent` | 1 | Hidden compatibility/internal option |
| `--referer` | 1 | Hidden compatibility/internal option |
| `-g`, `--get-url` | 0 | Hidden compatibility/internal option |
| `-e`, `--get-title` | 0 | Hidden compatibility/internal option |
| `--get-id` | 0 | Hidden compatibility/internal option |
| `--get-thumbnail` | 0 | Hidden compatibility/internal option |
| `--get-description` | 0 | Hidden compatibility/internal option |
| `--get-duration` | 0 | Hidden compatibility/internal option |
| `--get-filename` | 0 | Hidden compatibility/internal option |
| `--get-format` | 0 | Hidden compatibility/internal option |
| `--print-json` | 0 | Hidden compatibility/internal option |
| `--load-pages` | 0 | Hidden compatibility/internal option |
| `--id` | 0 | Hidden compatibility/internal option |
| `--autonumber-size` | 1 | Hidden compatibility/internal option |
| `--autonumber-start` | 1 | Hidden compatibility/internal option |
| `--metadata-from-title` | 1 | Hidden compatibility/internal option |
| `--exec-before-download` | 1 | Hidden compatibility/internal option |
| `--no-exec-before-download` | 0 | Hidden compatibility/internal option |
| `--xattr-set-filesize` | 0 | Deprecated notice, no option effect |
| `--dump-user-agent` | 0 | Deprecated notice, no option effect |
| `--youtube-include-dash-manifest` | 0 | Deprecated notice, no option effect |
| `--no-youtube-skip-dash-manifest` | 0 | Deprecated notice, no option effect |
| `--youtube-skip-dash-manifest` | 0 | Deprecated notice, no option effect |
| `--no-youtube-include-dash-manifest` | 0 | Deprecated notice, no option effect |
| `--youtube-include-hls-manifest` | 0 | Deprecated notice, no option effect |
| `--no-youtube-skip-hls-manifest` | 0 | Deprecated notice, no option effect |
| `--youtube-skip-hls-manifest` | 0 | Deprecated notice, no option effect |
| `--no-youtube-include-hls-manifest` | 0 | Deprecated notice, no option effect |
| `--youtube-print-sig-code` | 0 | Deprecated notice, no option effect |
| `--sponskrub` | 0 | Deprecated notice, no option effect |
| `--no-sponskrub` | 0 | Deprecated notice, no option effect |
| `--sponskrub-cut` | 0 | Deprecated notice, no option effect |
| `--no-sponskrub-cut` | 0 | Deprecated notice, no option effect |
| `--sponskrub-force` | 0 | Deprecated notice, no option effect |
| `--no-sponskrub-force` | 0 | Deprecated notice, no option effect |
| `--prefer-avconv` | 0 | Deprecated notice, no option effect |
| `--no-prefer-ffmpeg` | 0 | Deprecated notice, no option effect |
| `--prefer-ffmpeg` | 0 | Deprecated notice, no option effect |
| `--no-prefer-avconv` | 0 | Deprecated notice, no option effect |
| `-C` | 0 | Deprecated notice, no option effect |
| `--call-home` | 0 | Deprecated notice, no option effect |
| `--no-call-home` | 0 | Deprecated notice, no option effect |
| `--include-ads` | 0 | Deprecated notice, no option effect |
| `--no-include-ads` | 0 | Deprecated notice, no option effect |
| `--write-annotations` | 0 | Deprecated notice, no option effect |
| `--no-write-annotations` | 0 | Deprecated notice, no option effect |
| `--sponskrub-location` | 1 | Deprecated notice, no option effect |
| `--sponskrub-args` | 1 | Deprecated notice, no option effect |
| `--cn-verification-proxy` | 1 | Deprecated notice, no option effect |

<!-- END GENERATED INVENTORY -->
