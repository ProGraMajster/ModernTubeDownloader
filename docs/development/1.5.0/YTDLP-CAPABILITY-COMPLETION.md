# Managed and typed capability completion

The [implementation overlay](YTDLP-OPTION-IMPLEMENTATION.json) and [generated per-group ledger](YTDLP-OPTION-PROGRESS.json) cover every option group in the 2026.12.06 catalog, including pending and unavailable groups. The [2026.12.12 upstream parser](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py) is the comparison point for the options below. Existing app behavior counts as coverage only when the normal entry point actually executes it and the value scope is stated.

| Group | Upstream contract and remaining work |
|---|---|
| `--default-search` | Adds a prefix for unqualified input. Requires an explicit bounded search action with preview, consent and verified ownership of returned URLs before queue admission. |
| `--break-per-input`, `--no-break-per-input` | Stage 3G supports explicitly approved two-playlist groups with durable order, a per-input or group stop, and planned numbering. Native autonumber and arbitrary multi-URL traversal remain outside this route. |
| `--write-playlist-metafiles`, `--no-write-playlist-metafiles` | Stage 3G publishes one journal-owned set for an approved playlist when the corresponding JSON, description or thumbnail writer is active. Item writers retain their separate settings. |
| `--write-comments`, `--no-write-comments` | Control fetching comments into info JSON. Some extractors still fetch fast results with the negative option. MTD's metadata schema excludes comments. Requires separate privacy, count, size, extractor and export decisions. |
| `--keep-video`, `--no-keep-video` | Govern the intermediate video after native postprocessing. MTD separates workspace retention from publication. A visible typed option needs an explicit Intermediate artifact with independent validation, naming and collision behavior. |
| `--post-overwrites`, `--no-post-overwrites`, `--no-force-overwrites` | Select different collision domains for native intermediates and related files. The Publication Journal uses stronger no-clobber semantics for typed artifacts, with rename or fail on a conflict. The flags remain pending until supported independently of that existing behavior. |
| `--concat-playlist` | Values are `never`, `always`, `multi_video`. A separate job must use an immutable ordered manifest of explicitly approved inputs, reject incomplete inputs, verify codec compatibility, and publish one verified output. |
| `--ignore-no-formats-error`, `--no-ignore-no-formats-error` | Stage 3G adds a strict or metadata-only local analysis choice, with bounded full playlist inspection and a queue admission guard. |
| `--extractor-args` | The parser accepts extractor-specific mappings. Expose a catalog of reviewed keys and values only after binding each to the extractor, runtime and credential boundary. |
| `--impersonate` | Requires a verified runtime variant carrying a supported impersonation provider. The local Expert listing command can inspect targets; it does not select a target for media downloads. |
| `--geo-verification-proxy`, `--xff` | Geo preflight proxy and optional generated source address differ from general proxy selection. Need separate source and routing policies with tests against unintended credential routing. |
| `--sponsorblock-api` | Overrides a network service URL. The current service policy restricts the route. An alternative needs explicit user authorization, verified transport, redirect rules and credential isolation. |

Use the existing media resolver for bounded format selection/sort, subtitle and automatic-subtitle preferences and single-container remux/recode. Output templates cover an explicit list of fields, metadata mappings cover reviewed tags, and chapter handling covers the ranges already qualified. Arbitrary template expressions, concatenated time ranges, unrestricted extractor arguments and complete upstream filter syntax remain out of scope of those contracts. Multiple thumbnails remain bounded at 32 verified sidecars. Stage 3D multi-stream evidence covers reviewed MKV fixtures. Other combinations of stream metadata, attachment ordering, dispositions, non-MKV packaging and interrupted muxing need separate verification. Keep format checking opt-in, especially all-format probing without workload measurements.

See the [Stage 3G qualification](STAGE-3G-QUALIFICATION.md) for positive and negative parser behavior, native effects and Windows recovery evidence.

The thumbnail conversion setting adds fixed PNG and WebP to the typed output editor. yt-dlp and leased FFmpeg convert the image inside the job workspace. MTD checks the actual codec, pixel count and file length before Journal publication. The preference is frozen in snapshot 8 so an older reader cannot silently execute a job with the default JPEG policy. Existing snapshots retain the default JPEG flow. Cover embedding retains its separate single-JPEG requirement. The regression fixture checks the encoded data in the published file for each target.

## Unavailable groups after Stage 3E

| Groups | Effect review |
|---|---|
| `--plugin-dirs`, `--remote-components`, `--exec`, `--use-postprocessor`, `--downloader-args`, `--postprocessor-args` | Allowlisted config expansion, bundled scripts and a leased Deno still grant no user-controlled process or code-loading path. |
| `--netrc-cmd`, `--mark-watched`, `--print-traffic`, `--no-clean-info-json` | New private reports use approved public fields. These forms can invoke credential retrieval, mutate source accounts, disclose transport data or retain raw metadata. They remain unavailable. |
| `--enable-file-urls`, `--no-windows-filenames`, `--force-overwrites`, `--xattrs` | Local config receipts and report paths confer only the reviewed file contracts. Arbitrary file sources, unsafe names, clobbering and filesystem attributes are outside them. |
| `--legacy-server-connect`, `--no-check-certificates`, `--prefer-insecure` | Signed runtime profiles and verified-byte continuation retain existing transport policy. None of these switches is exposed. |
