# Expert CLI configuration and effects

The desktop utility accepts a separately selected UTF-8 `.conf` file. The editor displays the effective argv, a redacted media placeholder and each reviewed file's relative name and SHA-256. Importing or changing the textbox never runs yt-dlp. A separate Run action rechecks every recorded file and sends the already approved flattened arguments. Editing the textbox invalidates the plan until Review; a changed file blocks execution. Each runtime selection is rechecked through ToolManager before launch, including signed withdrawals and the exact binary identity.

| Input | Approved behavior |
|---|---|
| `--config-locations` | Read a named root `.conf` via the picker. Relative `.conf` includes stay in its directory tree and expand in place. Absolute paths, stdin, directory search, reparse points, parent traversal and duplicate/cyclic includes are rejected. |
| `--alias` | Four nested resolutions at most. A unique `--mtd-…` name binds to one approved zero-argument flag or to a previously defined fixed alias. Values and placeholders, forward definitions, redefinitions and cycles are rejected. |
| `--preset-alias` | Upstream's conversion and delay presets remain unavailable here. They request output-changing postprocessors or a separate wait policy. |
| `--compat-options` | Only `list-formats` with a reviewed `--list-formats` command. Broad compatibility bundles and options affecting security or files are unavailable. |
| Ordered overrides | Includes and aliases expand in declaration order. CLI arguments follow all imported arguments. Later occurrences of an approved toggle retain upstream last-value precedence. |
| Resource limits | 8 KiB per file, eight files, four include levels, twelve alias definitions and forty-eight flattened tokens. The final Expert policy rejects unknown options and unapproved values. |

The planner supports the app tokenizer's simple quoted values and full-line comments. Native config, alias directives and raw paths are never passed to yt-dlp. The approved token list and read-only file receipts are execution inputs. The raw input and console history are ephemeral. File-producing commands have an additional [artifact contract](EXPERT-CLI-FILE-OPERATIONS.md).

## JavaScript and authentication

Managed Deno is a per-run opt-in for source utilities. ToolManager verifies the installed executable against the recorded managed package SHA-256 and holds its lease through process exit. Custom, changed and unowned Deno binaries fail this route. The runner disables discovery of all JS engines first, then adds the absolute Deno path for an opted-in source. The reviewed official yt-dlp executable includes EJS. Remote components, plugin discovery and credential options stay disabled. Deno's cache is scoped to the session. [Bundled EJS documentation](https://github.com/yt-dlp/yt-dlp/wiki/EJS#step-2-install-ejs-challenge-solver-scripts-yt-dlp-ejs) · [Pinned Deno provider](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/youtube/jsc/_builtin/deno.py)

The queue authentication state is outside the Expert route. Username/password, two-factor codes, video password and AP credentials require an authenticated interaction channel that keeps secrets out of argv and commands. Netrc needs a safely provisioned scoped secret file and strict source binding. Client certificates need a platform secret/key adapter and destination-bound private key usage. No new native credential ingress is enabled. Code execution, plugin loading, custom external programs, credential extraction and weakened TLS remain blocked. Use [Stage 3E qualification](STAGE-3E-QUALIFICATION.md) for the distinction between local deterministic tests and real provider results.
