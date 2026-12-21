# Windows 3V · Page diagnostics in local Expert

[Qualification and reproduction](STAGE-3V-QUALIFICATION.md) · [File operations](EXPERT-CLI-FILE-OPERATIONS.md) · [Security](EXPERT-CLI-SECURITY.md)

## Using it in Classic and Modern Dashboard

1. Open **Ctrl+K → yt-dlp Expert CLI**. Choose a reviewed version. Search **Page diagnostics**, `--dump-pages` or `--write-pages` and choose **Use option**. Either flag opens a separate dialog. The editor, imported configuration and previous utility result stay in the ordinary window.
2. Enter one public HTTP(S) page that you may access without logging in. Read the simulation preview and privacy warning, approve this address once, then choose **Simulate**. No traffic is needed to edit or approve the draft.
3. Review the outcome, exit code if available, count, ordinal, byte length and SHA-256. **Reveal selected data** shows escaped text in windows of 512 bytes. Moving to another row or resizing hides it. There is no HTML rendering or link activation.
4. Check **Include this response in the export** on each desired row. Choose **Review destination** outside the profile. Check the directory and neutral names before **Save selected files**. Results are per file. A later collision can leave other successful files in place. No refetch, automatic save, open or copy to clipboard.
5. **Clear** detaches the current batch. A changed URL, closed window, cancellation or changed runtime cannot reuse prior consent. Enter a new source and approve a new simulation to obtain another batch. Ordinary Expert and Downloads keep their independent workflows.

## Entry findings

Work started at `b751a82` on `work/1.5.0` after 3U.1. The original host and argument checks committed in `af8388f` preceded product changes. Both flags were absent from Expert search and its reviewed grammar. The direct editor, imported config, alias expansion, legacy argument parser and invocation composer rejected them. The Remote regression exercised guarded canonical state. No Remote command supplies raw Expert argv. The unchanged historical queue still goes through the existing composer. These controls do not constitute a migration of every historical queue file.

The normal service selects a reviewed runtime and resolves the utility plan. Normal `--print` can imply quiet. The runner drains stdout and stderr separately. Line collections render with platform newlines between entries. Bounded capture returns one raw block per pipe and checks the cap while reading. Ordinary utility results feed console text, failure presentation and an optional export including both pipes and any verified report. Sending responses there would expose reversible Base64, unknown errors and URLs. Enabling arbitrary native file output could also expose the query in a filename, including after failure. The [native controls](STAGE-3V-QUALIFICATION.md#native-controls) reproduced silent success and same-name loss.

## Implementation and trust boundary

* The two search results open `ExpertPagesForm`. No change to the editor allowlist, config parser, automatic import, aliases, presets, standard queue, LIVE, Batch, Remote, browser, PWA, History, Archive or SponsorBlock. No access to `--print-traffic`.
* `CapturePagesAsync` uses a fixed preview and argument list, verified x64 release and executable lease, an empty checked working directory, a 45-second deadline and the existing process-tree runner. The private invocation uses a null diagnostic logger and no line callbacks. Version selection and tool changes invalidate the dialog. Only an owned, still-empty workspace can be removed. Unexpected files stop the operation and remain untrusted. There is no automatic replay.
* The command disables configuration loading, external plugins, remote components, JS runtimes, imported authentication, cache, format checks and normal playlist expansion. It uses `--simulate`, `--no-quiet` and real `--dump-pages`. It never forces Direct or weakens TLS. The application rejects credentials, obvious playlists and common direct media or manifest extensions. It does not import the 3T client, 3U profile or editor arguments.
* A session accepts only consecutive marker and payload pairs in stdout, independently of read boundaries. The marker contains a constrained bracketed extractor name and an HTTP(S) URL. LF and CRLF are accepted. Each payload must be a complete canonical Base64 line, validated by length, alphabet, decode size and exact re-encoding. An orphan encoded line, conflicting marker or payload on stderr, malformed pair or truncated stream invalidates the batch. Strings on either pipe never become error text. Exit 0 without records, ambiguity, incomplete capture, overflow, timeout and process failure have distinct outcomes. A returned process exit code is retained. A killed or timed-out operation without a returned code has none to display.
* The private reader caps each pipe at 524,288 UTF-16 code units during concurrent drain. A batch retains at most 16 responses, 196,608 bytes each and 327,680 bytes combined. At most 1,048,576 captured characters across both pipes, plus bounded decoding, validation, viewer and file buffers. These are data limits. No measurement of yt-dlp peak memory or guarantee of immediate erasure from system memory.
* A destination review binds the selected immutable records and the folder identity. A path lease covers publication, which uses an exclusive same-directory file, flush, exact readback, identity and link checks, then a no-replace handle rename. Existing names stay excluded even if removed after review. Owner-checked stage cleanup never targets foreign content. See the [file contract](EXPERT-CLI-FILE-OPERATIONS.md).

## Scope and accounting

The desktop workflow addresses a part of [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) and records execution evidence for [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). No issue disposition or release action. The source inventory remains pinned to 2026.12.06 with a separate 2026.12.12 check.

| Group | Accounted effect | Deliberate limit |
|---|---|---|
| `--dump-pages` | `expert-local-reviewed`, real ordered native records | Only extractor responses that use this output path and match the accepted framing |
| `--write-pages` | `managed-partial`, independent exact-byte export from the same run | No native name, automatic writes, replay or `--load-pages` compatibility |

| Ledger | Integrated | Of which partial | Earlier mechanisms | Pending | Unavailable | Groups / spellings |
|---|---:|---:|---:|---:|---:|---:|
| Entry | 185 | 45 | 32 | 16 | 17 | 250 / 317 |
| 3V | 187 | 46 | 32 | 14 | 17 | 250 / 317 |

A public page can still reveal credentials embedded in links, server-created session data and other private identifiers. No automatic transfer to another service is requested. One input can involve redirects and multiple extractor requests. The simulation makes no guarantee about arbitrary upstream probes, private destinations or media reads. A URL extension check cannot establish page type. No OS sandbox is claimed for production. The framing and digest establish consistency with captured bytes, without authenticating the source or reconstructing all traffic. The AppContainer tests used synthetic loopback traffic only. No public-site, physical desktop or release-package qualification.
