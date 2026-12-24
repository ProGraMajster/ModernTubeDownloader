# Stage 3X credential channels

Source and architecture audit, 2026-12-24, owner goal §4.B and [#117](https://github.com/ProGraMajster/ModernTubeDownloader/issues/117). The ledger records eight partial managed checks. Four provider-specific groups remain pending. No raw CLI permissions have been added.

## Current Windows operation

In Classic or Modern, use Ctrl+K and search for **Check HTTPS access**, mTLS,
PeerTube or one of the displayed switches. Supply a canonical HTTPS address
with a DNS name and no query, fragment, credentials or nonstandard port.
Choose exactly one method, then verify the origin before confirming a single
check. Disable cookie authentication first. Changing the target clears the
inputs. Closing or cancelling an operation requires fresh approval.

- Basic sends HEAD and only supplies an ASCII username/password after a Basic
  challenge from the same origin. A public 2xx indicates that the resource was
  available. It does not establish that the account was authenticated.
- The file variant accepts one explicit, bounded netrc record with the exact
  host, login and password. No home-directory discovery, default, macro or command.
- The PeerTube variant sends one GET with its video password to the exact
  `/api/v1/videos/<UUID>` endpoint. Only the response status is used.
- The client certificate variant takes an approved PEM certificate with a
  matching embedded or separate key and supports an encrypted PKCS#8 key.
  Windows may use a temporary current-user key on disk. The dialog discloses
  this before approval. No certificate is installed in a trust store.

[Authorization](../../../ModernTubeDownloader/Services/SourceAuthorization.cs)
forbids proxy, cookie and redirect handling, checks consent at the operation
boundary and caps the operation at 30 seconds. Credentials are excluded from
settings, sessions, extraction, command lines and jobs. Managed strings, system
TLS state and abnormal process termination have no erasure guarantee.
No download, real provider, Adobe Pass flow or two-factor exchange is qualified.

## Verification checkpoint

The local evidence root is `%TEMP%/MTD-1.5.0-Stage3W-Q1`. The unmodified
ephemeral PEM key failed on Windows Schannel (auth1, iso3x2 and iso3x3).
The isolated context experiment still reported Win32 0x8009030D.
Loading an in-memory PKCS#12 into a temporary user key allowed the synthetic
mutual TLS handshake to complete. The exported buffer is zeroed on return.
Separate CNG checks showed removal of the temporary key on ordinary disposal
outside the transport. Crash cleanup and TLS key caching remain unqualified.
The overlapping joint runs iso3x4 (119/119) and iso3x5 (134/134) included
loopback authorization, substitution checks, certificate and netrc handling,
and presentation tests. They are separate snapshots, never additive.

## Native pipe reproduction

[Qualify-CredentialPipe.py](../../../scripts/Qualify-CredentialPipe.py) uses the
capability-free Windows AppContainer, both hash-checked binaries, fresh random
markers and an anonymous stdin pipe. Run with `py -3.10 -I -B scripts/Qualify-CredentialPipe.py <lab-root>`
after provisioning the existing Windows offline fixture with y06.exe and y12.exe.
There is no URL. The expected parser exit is 2. First attempts failed to start
the AppContainer with WinError 203 because the stripped environment omitted
Windows profile variables. Restoring those launcher variables with a scratch HOME
allowed the isolated process to start. The final evidence is `auth-pipe6.jsonl`.

| Generated stdin values | Normal stderr | Verbose stderr |
| --- | --- | --- |
| username, password, twofactor, video-password | No markers | twofactor |
| netrc with explicit location | No markers | netrc-location |
| test AP username and password, known operator ID | No markers | No markers |
| certificate, key and passphrase | No markers | All three |

Both binaries agreed on all four sets in both modes. All 16 invocations reached
the expected missing-URL diagnostic. No generated value occurred in constructed
arguments or stdout. The probe records field names and counts only. This does
not cover live accounts, later extractor output, arbitrary operator exchanges
or inspection of process memory. A pipe alone cannot isolate these secrets.
The app's check uses none of the native options. Real provider authentication,
full backup sink verification and crash retention remain open.

## Evidence and scope

The retained inputs are under `%TEMP%/MTD-1.5.0-Stage3M-20261217/yt-dlp-<revision>`. Each ZIP passed its CRC check, its comment matched the revision and all Python files under `yt_dlp` matched the archive bytes.

| Version from version.py | Revision | ZIP SHA-256 | Python files |
| --- | --- | --- | --- |
| 2026.12.06 | [8e2116f51251506f0f041f089695a375b528ed4b](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py#L822-L877) | `058a579bb9abe32eba6aaecbf8f8d5fc3ff2e95dac33711604ef1a313e3d6b77` | 1043 |
| 2026.12.12 | [86991dfea6bcfd83eb25c29579026f60460aed13](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L822-L877) | `a2aed0b577f378677cd9ed49b1a0e2885ada6e8e03b5d7cadb62c2fec358e972` | 1044 |

`options.py` and `__init__.py` matched across versions. AST comparisons matched all 21 selected functions, including the parser, config reader, login, PeerTube, Adobe Pass, request director and TLS context methods. Whole extractor and networking trees can still differ. The ZIP digests above are distinct from the [reviewed executable identities](../../../ModernTubeDownloader.Core/YtDlp/YtDlpReviewedReleases.cs).

**Offline parser check.** Each tree ran separately under the retained Stage 3F CPython 3.12.10 with `-I -B`. The probe restricted Python file opens to read-only access in the source and interpreter directories, rejected socket and subprocess operations and intercepted password prompts. It called `yt_dlp.parse_options` both with an explicit argument list and with a simulated CLI `sys.argv`. It supplied random non-account markers through an in-memory `sys.stdin` using `shlex.join`. Fixed arguments included `--ignore-config --config-locations -`, no plugins, remote components, JS runtimes, cache or cookies, an empty proxy and simulation. The initial probe expected a process exit on invalid input. The Python API raised `OptParseError`, so the probe handled that error before repeating the checks.

Both trees passed eight groups in both modes. These covered quoting with spaces, apostrophes, hash and backslash, last-value and CLI precedence, netrc activation, invalid pairs and operator ID, two intercepted password prompts, acceptance of incomplete inputs, debug masking and fresh-parse reset. A separate CLI-mode `--verbose` probe checked ten fields individually against captured stderr. Only the field names and findings were retained. No Windows EXE, TLS handshake or provider login was exercised by these probes.

## Parser and transport findings

Line numbers below refer to 2026.12.12. `options.py:822–877` declares the groups. Except for `-n`, each takes a single string and later assignments win. `__init__.py` validates at lines 208–215 and 611–615, then maps values to the downloader at 789–801.

| Groups | Observed behavior | Recommended boundary |
| --- | --- | --- |
| `-u/--username`, `-p/--password` | Password alone fails. Username alone invokes `getpass`. `extractor/common.py` calls extractor-specific login in `initialize`. YouTube's `_perform_login` in `extractor/youtube/_base.py:735` rejects OAuth or warns password login is unsupported. | Require a nonempty pair. A managed HTTPS Basic challenge on an approved direct resource is a separate, limited equivalent. Generic extraction cannot establish provider login. |
| `-n/--netrc`, `--netrc-location` | Location alone leaves netrc off. `_get_netrc_login_info` at `extractor/common.py:1388` resolves a file or directory, defaults to the home directory and uses the extractor's machine ID. Parse errors can become warnings. Netrc and ordinary username conflict. | Offer explicit import of one matched machine. Reject defaults, macros, ambiguity and path substitution. Never read an ambient home file. Keep `--netrc-cmd` blocked because it starts a shell. |
| `-2/--twofactor` | A code alone parses. `_get_tfa_info` at line 1442 reads it or prompts. Twitch and Niconico call it at distinct challenge steps. | Keep delivery unavailable without a verified provider challenge. Bind any future code to that challenge and discard on use, expiry, cancellation or retry. |
| `--video-password` | `PeerTubeIE._get_headers` and `_call_api` use a dedicated password header. `_real_extract` also passes it when reading a playlist URL supplied by the response. | A managed PeerTube metadata read could target one approved HTTPS origin and video ID. Do not follow returned playlist, caption or foreign URLs with that credential. |
| `--ap-mso`, `--ap-username`, `--ap-password` | Unknown MSO fails. Credentials without MSO parse. `AdobePassIE._extract_mvpd_auth` at line 1399 can reuse cached tokens or call Adobe and operator login forms. It may read netrc by MSO. | Keep the existing standalone `--ap-list-mso` utility separate. Require an audited operator flow before enabling account submission. The operator list alone proves no login effect. |
| `--client-certificate`, `--client-certificate-key`, `--client-certificate-password` | An isolated key or password parses. `YoutubeDL.build_request_director` supplies client identity to request handlers. `networking/_helper.py:144` loads PEM material only with a certificate. `_curlcffi.py:297` configures the session separately. | Prefer an operation-scoped HTTPS client with a verified certificate and matching embedded or separate key. Reject invalid combinations before connecting. Passing the identity globally to yt-dlp cannot enforce one origin across extraction and redirects. |

## Integration and release gates

- [AppServices](../../../ModernTubeDownloader/Services/AppServices.cs) constructs [YtDlpAuthenticationProvider](../../../ModernTubeDownloader/Services/YtDlpAuthenticationProvider.cs) for manual or consented browser cookies. Its session uses a host match, temporary jar and one refresh budget. [CookieStore](../../../ModernTubeDownloader.Authentication/CookieStore.cs) uses a private directory and current-user DPAPI. Keep new credentials separate from this store and NativeBridge. Prefer one-use memory. For explicitly saved profiles use separate, versioned DPAPI storage, never portable data.
- [YtDlpProcessRunner](../../../ModernTubeDownloader/Services/YtDlpProcessRunner.cs) prepares cookies across managed metadata, VOD and subtitle paths. LIVE has an attempt boundary. [Network policy](../../../ModernTubeDownloader.Core/YtDlp/YtDlpNetworkPolicy.cs) treats an absent intent as credential-eligible. Do not implicitly inherit this path, proxy settings, cookie refresh or Expert output/export. Restrict each consent to an exact source, HTTPS origin including port, operation and runtime identity. Reject raw credentials, equivalent headers and aliases throughout CLI, configuration, presets, Remote and extension input.
- [AsyncProcessRunner](../../../ModernTubeDownloader/Infrastructure/AsyncProcessRunner.cs) starts without a shell but arguments remain process-visible. `ProcessRunRequest.StandardInputBytes` can carry generated configuration. `Config.load_configs` in `utils/_utils.py:4905` uses shell-style lexical parsing with comments. `Config.all_args` gives CLI assignments precedence. [YoutubeHttpContinuity.Transfer](../../../ModernTubeDownloader/Services/YoutubeHttpContinuity.cs) already uses stdin for JSON. Never multiplex these payloads. Validate native pipe encoding, cancellation and buffer disposal before using this channel.
- **Verbose stderr reproduced the synthetic values** for two-factor, certificate path, key path, key password and netrc location in both trees. `Config.hide_login_info` masked the tested usernames, account passwords and video password. Suppress verbose output, traffic, pages, cache, raw output callbacks and unfiltered process results. Existing cookie redaction is insufficient for arbitrary credentials. Audit inherited proxy and TLS environment settings, including `SSLKEYLOGFILE`. A private stdin pipe cannot guarantee process-memory secrecy.
- For a direct resource, forbid redirects, shared handlers, implicit credentials, cookies and proxies. Preserve server trust and hostname checks. Bind certificate bytes to the reviewed selection and revalidate on use. Test combined and split PEM, encryption, mismatch, missing or replaced file, denied access, expiry, untrusted peer, cancellation and wrong context with disposable synthetic identities. Do not install a global CA.
- Reset on cancellation, source/profile/runtime change or retry. Release connections, handles and transient files, clear mutable secret buffers and require fresh approval. Migration must default to no new credentials. Check both shells, both reviewed EXEs where applicable and synthetic markers across preview, process inspection, errors, console, logs, JSON, reports, archive, backup, Remote/PWA and history. No live operator or real account is qualified by this audit.
