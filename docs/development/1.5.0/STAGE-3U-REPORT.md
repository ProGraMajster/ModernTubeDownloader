# Windows 3U · Verification routes and automatic XFF

## Decision

Classic and Modern Dashboard now expose two independent choices for one locally reviewed VOD job. See [how to use the controls](YTDLP-NETWORK-PROFILES.md#windows-3u--one-local-video) and the [qualification, route tables and reproduction steps](STAGE-3U-QUALIFICATION.md).

| Group | Approved behavior | Measured effect |
|---|---|---|
| `--xff` | Omit for the yt-dlp default or emit `--xff never`. No country, address block or manual header control. | The positive LeIE control had one XFF on each observed request. Disabling it removed the generated header across refresh and media requests with and without G. Clearing restored it. |
| `--geo-verification-proxy` | Omit or send one literal, credential-free HTTP proxy G, distinct from explicit M. | In the selected extractor, only the marked API went to G, twice per profiled job. Page, node, manifest and both segments stayed on M. The neutral control never used G. |

These are representative typed effects. An extractor can make optional checks, handle an error internally, mark other requests or follow redirects. An intermediary can add headers. Neither choice guarantees anonymity, geolocation, use of G, or a particular number of requests. A redirect from a marked API remained on G in the separate HTTP test. Account credentials and browser cookies are excluded. Both executables forwarded a synthetic session cookie set by the source to the matching API domain. The consent notice explicitly warns about this.

## Entry and ownership

The checkout was `work/1.5.0` at `5ca12ba08babf99602a69ec928c1364ea9976cee`, following the 3T qualification of `298efae`. Master and the peeled 1.4.1 release tag pointed to `adb46a5961c69d270e4ed872e0a6cd383981b493`. No worktree, hotfix base, earlier evidence, 3F.5 copies or user data needed modification. The two existing untracked maintenance and publication documents remained outside these commits.

The entry tests were committed before product editing. The old parser and composer admitted the two raw options, all four historical geo switches and user headers capable of overriding XFF or internal routing. The old profile conflict test detected the two public options and headers but missed the four hidden forms. The local Expert grammar denied the same instructions. The Remote integration test exercised the absent Expert run surface, and the named-preset suite exercised portable boundaries. A raw pass in the inventory was never proof of a first-class feature.

| Boundary | 3U behavior |
|---|---|
| Downloads | `DownloadsView` opens the shared `AdvancedDownloadOptionsForm` for an analyzed video. The catalog searches both CLI spellings. Review shows M, effective verification destination and XFF. The dialog edits the typed value in memory. An invalid destination is never repeated in the warning. |
| Timing | Initial analysis and playlist preview use the host discovery path before the per-job editor. Initial analysis can therefore use a different route and XFF state. Approval has no retroactive or global effect. After admission the two new choices are cleared from the editor, preserving the ordinary main route. |
| Admission | `YtDlpNetworkPolicy` validates both endpoints, IP and authentication scope. `LocalRouteApproval` restricts media combinations, binds the reviewed source and intent to the job and rejects incompatible changes. `DownloadPreparation` discards discovery metadata, thumbnail link and selected formats for reviewed jobs. |
| Persistence | [Schema 15](YTDLP-JOB-SNAPSHOT-MIGRATION.md#schema-15--windows-3u) is conditional. Older shapes remain unchanged. Literal endpoints live only in local job configuration. The proof covers normalized choices and identity. Changing a named preset cannot redirect a previously approved job. |
| Execution | `DownloadJobExecutor` analyzes again even for a native selector. It checks identity and availability. `YtDlpProcessRunner` retains existing reviewed leases, component checks, authentication ownership and argument boundaries. Both operations receive the same network values. No alternate proxy is selected on failure. Automatic queue attempts are limited to one and extractor retries to zero for these choices. User retry retains the snapshot. |
| Output | `LocalRouteOutput` checks the final suffix and conflicting route arguments, narrows structured metadata, restricts streaming callbacks to progress/file markers and replaces raw errors with coarse failure classes. Only the local queue needs endpoint values. Keep it private. Exact endpoint strings are redacted from argument diagnostics. The CLI must necessarily receive the proxy addresses. |
| Other surfaces | Expert 3T remains separate. No new legacy grants, named route preset, portable network preset, web endpoint, extension, PWA, Batch, LIVE, search or Android activation. Queue inspector edits and preset replacement are blocked for approved rows. Scheduling and manual retry remain available. No change to TLS checks or external dependencies. |

The opt-out applies to imported authentication. `YtDlpNetworkPolicy.UsesCredentials` prevents authentication session and cookie preparation. The emitted switches disable configured cookies. They cannot disable every HTTP session cookie. The old raw grammar remains independent, except for tighter header and conflict checks. Both header aliases reject manually supplied XFF and `Ytdl-Request-Proxy` case-insensitively. Historical geo aliases now also collide with typed profiles and source-header-sensitive native SponsorBlock operations. A 3U job rejects any active custom arguments.

## Format and transfer constraints

The local LeIE manifest reported one MP4 native HLS rendition with a height and neither codec name. Ordinary quality inference offered no eligible combined preset. For that narrow shape an explicit native `b` plus credential-free HTTP profile can select Best, subject to availability, DRM and source checks. The worker requires a positive duration and both streams before publication. There is no domain, port or video fixture condition in the application. This does not enable automatic selection for unknown codecs. The qualified job used native `b` and a local Skip Existing archive.

YouTube and direct manifest URLs stay on their established paths. No change was made to the 3R.1/3R.2 resolution, byte-range, segmentation or incomplete-media guards. The new path excludes subtitle downloads, SponsorBlock (native and isolated), slices, playlist joins, Original, alternate transfer controls, comments, custom processing and mixed jobs. Existing ordinary profile behavior, including subtitle routing, remains separate. See [network limits](YTDLP-NETWORK-PROFILES.md).

## Scope and next decision

Only the two groups above moved from pending to `typed-real-representative` in the [generated ledger](YTDLP-OPTION-PROGRESS.json). The 250 public groups retain 317 spellings. Integrations increased from 183 to 185, including the same 45 partial groups. Earlier workflows remain at 32, pending groups decreased from 18 to 16, and 17 remain unavailable.

This addresses a bounded part of [#117](https://github.com/ProGraMajster/ModernTubeDownloader/issues/117) under the [catalog](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110), [policy](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [editor](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [Expert](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) and [qualification](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) requirements. These issue scopes remain open. No version change, publication or remote modification was performed.

Before widening the matrix, qualify optional extractor behavior and HTTPS CONNECT with redirect and cookie boundaries using controlled certificates. Re-evaluate the header policy before permitting imported metadata or other authentication sources. Public services, native desktop and a complete release gate remain outside this evidence.
