# Expert CLI configuration and effects

The desktop utility accepts a separately selected UTF-8 `.conf` file. The editor displays the effective argv, a redacted media placeholder and each reviewed file's relative name and SHA-256. Importing or changing the textbox never runs yt-dlp. A separate Run action rechecks every recorded file and sends the already approved flattened arguments. Editing the textbox invalidates the plan until Review; a changed file blocks execution. Each runtime selection is rechecked through ToolManager before launch, including signed withdrawals and the exact binary identity.

| Input | Approved behavior |
|---|---|
| `--no-mark-watched` | Explicitly disable the yt-dlp watched callback for this analysis. This is normally the default. Account history is not erased, MTD History is unchanged and requests are not anonymous. |
| `--no-exec` | Reset earlier `--exec` entries in the native parser. Expert already rejects command definitions. yt-dlp and authorized helpers can still run. |
| `--force-write-archive`, `--force-write-download-archive`, `--force-download-archive` | Search opens **Create skip list**. Direct commands, config entries and aliases cannot set these switches or select or disable an archive. Only **Simulate and add** runs the [private writer](STAGE-3P-REPORT.md). |
| `--config-locations` | Read a named root `.conf` via the picker. Relative `.conf` includes stay in its directory tree and expand in place. Absolute paths, stdin, directory search, reparse points, parent traversal and duplicate/cyclic includes are rejected. |
| `--alias` | Four nested resolutions at most. A unique `--mtd-…` name binds to one approved zero-argument flag, a fixed preset pair such as `'-t mp4'`, or a previously defined fixed alias. Variables, placeholders, forward definitions, redefinitions and cycles are rejected. |
| `-t`, `--preset-alias` | Up to eight expansions in place and 48 tokens after expansion. Both reviewed builds accept mp3, aac, mp4, mkv and sleep. Each field identifies its source, override status and phase. A repeated sort remains ordered. [Stage 3N](STAGE-3N-REPORT.md) |
| `--compat-options` | Only `list-formats` with a reviewed `--list-formats` command. Broad compatibility bundles and options affecting security or files are unavailable. |
| Ordered overrides | Includes and aliases expand in declaration order. CLI arguments follow all imported arguments. Later occurrences of an approved toggle retain upstream last-value precedence. |
| Resource limits | 8 KiB per file, eight files, four include levels, twelve alias definitions and forty-eight flattened tokens. The final Expert policy rejects unknown options and unapproved values. |

The planner supports the app tokenizer's simple quoted values and full-line comments. Native config, alias directives and raw paths are never passed to yt-dlp. The approved token list and read-only file receipts are execution inputs. The raw input and console history are ephemeral. File-producing commands have an additional [artifact contract](EXPERT-CLI-FILE-OPERATIONS.md).

## Choose an HTTP client for one analysis

In either desktop shell press **Ctrl+K**, open **yt-dlp Expert CLI** and choose the reviewed version. Enter the simulation and one HTTP(S) URL. Search for **HTTP client profile** or `--impersonate`. Press Enter to focus **Read profiles**, then Space to fetch the native table. Choose a full client, version and operating system from the provider's rows. **Insert** adds or replaces the pair. Alternatively type `--impersonate VALUE` or `--impersonate=VALUE` after reading the same table. Check the client, provider, effects and redacted arguments before **Run**. **Clear** removes the option. Check that the ordinary plan has no client switch before running again.

Use the [local example](STAGE-3T-REPORT.md#try-it-locally). Supported actions are simulation with optional `--print id` and `--print format_id`, or ordinary `-F` format listing. Keep managed Deno off and disable private cache for this operation. An explicit `--no-cache-dir` also overrides the cache preference. The two restrictions below may come from the reviewed file. Keep the profile in the editor. Re-review imported files after edits.

This affects how yt-dlp sends requests. It opens no browser and uses no browser login. An extractor can request a different profile for a particular request. Speed and reliability can change and a site can still refuse access. The option provides no anonymity, IP or location guarantee.

## Review a configuration with explicit restrictions

In Classic or Modern Dashboard press **Ctrl+K**, open **yt-dlp Expert CLI** and choose a reviewed runtime. Use **Import config** to select a UTF-8 `.conf` file such as the following.

```text
--alias --mtd-no-command --no-exec
--mtd-no-command
--no-mark-watched
```

In the editor enter the following command, replacing the placeholder with one permitted HTTP(S) URL. Select **Review** after editing, inspect the origins and file digests, then choose **Run**.

```text
--simulate --print id --print format_id -- https://example.invalid/video
```

Without a file, search for each spelling and insert it before the URL separator. For example, `--no-exec --no-mark-watched -t mp4 -- https://example.invalid/video` reviews MP4 selection. The URL is illustrative. The [3S replay](STAGE-3S-QUALIFICATION.md) uses local synthetic responses. Repetitions stay visible in order. Neither restriction selects a source operation. Standalone commands, assigned values, abbreviations, multiple URLs and trailing switches are refused.

An entry such as `--exec CANARY --no-exec --simulate -- https://example.invalid/video` is refused in full, even inside an include. Never add a reset to make an untrusted file safe. Review all definitions, including unused aliases.

## JavaScript and authentication

Managed Deno is a per-run opt-in for source utilities. ToolManager verifies the installed executable against the recorded managed package SHA-256 and holds its lease through process exit. Custom, changed and unowned Deno binaries fail this route. The runner disables discovery of all JS engines first, then adds the absolute Deno path for an opted-in source. The reviewed official yt-dlp executable includes EJS. Remote components, plugin discovery and credential options stay disabled. Deno's cache is scoped to the session. [Bundled EJS documentation](https://github.com/yt-dlp/yt-dlp/wiki/EJS#step-2-install-ejs-challenge-solver-scripts-yt-dlp-ejs) · [Pinned Deno provider](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/extractor/youtube/jsc/_builtin/deno.py)

The queue authentication state is outside the Expert route. Username/password, two-factor codes, video password and AP credentials require an authenticated interaction channel that keeps secrets out of argv and commands. Netrc needs a safely provisioned scoped secret file and strict source binding. Client certificates need a platform secret/key adapter and destination-bound private key usage. No new native credential ingress is enabled. Code execution, plugin loading, custom external programs, credential extraction and weakened TLS remain blocked. Use [Stage 3E qualification](STAGE-3E-QUALIFICATION.md) for the distinction between local deterministic tests and real provider results.

## Fixed target example

```text
--alias --mtd-video '-t mp4'
--alias --mtd-copy --mtd-video
--mtd-copy
--no-cache-dir
```

With `-t mkv -- https://example.invalid/video` in the editor, the two container values become MKV and the MP4 sort survives. The review shows the include and alias chain and the CLI origin. A config execution requires a source for this operation. Source-free inspection is available from the editor without importing a file. Explicit `--no-cache-dir` overrides the private cache opt-in. The example URL is a placeholder.

## Windows 3V · Fixed simulation

Neither page flag is an editor or configuration permission. The [private action](STAGE-3V-REPORT.md) accepts exactly one URL after `--`. Its preview shows the fixed switches including `--dump-pages --` and explicit `--no-quiet`. A placeholder replaces the URL and the executable's isolated workspace. A `--print` from another command can silence the native dump, so no argument is inherited from the ordinary command, imported files, aliases, presets, HTTP client, network intent, credentials or cache preference. This action never injects Direct or relaxes TLS.

An empty capture with exit 0 has its own outcome. A failed, clipped, incomplete or ambiguous result cannot publish a valid-looking subset. Saving is a second local action over the approved bytes. No native `--write-pages`, traffic tracing or replay is enabled. [Qualification](STAGE-3V-QUALIFICATION.md)
