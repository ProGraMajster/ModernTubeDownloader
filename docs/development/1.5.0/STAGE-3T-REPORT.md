# Windows 3T · HTTP client profiles in yt-dlp Expert CLI

## Try it locally

1. From the repository root run `py -3.10 -I -B ./scripts/Qualify-ExpertHttpProfiles.py serve`. Leave the terminal open. It prints a complete command with its own loopback port and serves a fixed HTML page. No packages, account or media download are required.
2. In Classic or Modern Dashboard press **Ctrl+K**, open **yt-dlp Expert CLI** and select a locally installed, reviewed Windows x64 yt-dlp release. Keep managed Deno and the private cache off.
3. Enter the ordinary simulation below, substituting the printed port. Search for **HTTP client profile** or `--impersonate`. Press Enter to focus **Read profiles** and Space to run it. The original editor text stays in place. Check the separate exit code and native list.
4. Choose `chrome-152:windows-10 · curl_cffi` if listed and press **Insert**. Alternatively paste the command from step 1 after verifying the row. Read the full client value, effect notice and argument preview with `<media URL>`, then press **Run**.
5. Repeat with `firefox-155:windows-10`. Press **Clear** and verify that the switch and value disappear from the preview before the final Run. Stop the local server with Ctrl+C.

```text
--no-exec --no-mark-watched --simulate --print id --print format_id -- http://127.0.0.1:<port>/probe.html
--impersonate chrome-152:windows-10 --no-exec --no-mark-watched --simulate --print id --print format_id -- http://127.0.0.1:<port>/probe.html
```

An unavailable version or unverified list cannot supply a profile. No client is selected automatically. An extractor can request a different profile for a particular request. This option changes yt-dlp network behavior and may affect speed and reliability. It opens no browser, supplies no browser login and makes no promise of success, anonymity, a different IP address or location.

## Entry and decision

The existing `work/1.5.0` checkout started at `490999ef2eee67fc664b5eda2aba61148b11c53d` after the 3S qualification of `c6190b2`. There were no tracked edits. The untracked root `AGENTS.md` and the publication report under `docs/development/1.4.1` remained separate. Both `master` and peeled `v1.4.1` identified `adb46a5961c69d270e4ed872e0a6cd383981b493`. No new worktree, hotfix changes, release, upload, issue edit, framework upgrade or Android work.

The pre-change tests at `d0f1bac` established the following boundaries on the 3S product.

- The parser inventory knew one argument and the [3D.4 listing](EXPERT-CLI-ARCHITECTURE.md) already ran. Searching for the selector did not yield an insertable entry. A typed pair, direct configuration and fixed alias could not start Expert. A separate simulation had no client switch.
- `legacy141: pass` describes the older raw path. `ParseSafeYtDlpArguments` accepted the pair, `YtDlpInvocationComposer` retained it before `-- URL` and `YtDlpNetworkPolicy.OwnsOption` already classified it as network-owned. This is separate from an approved Expert plan. The legacy behavior and VOD conflict rules remain intact.
- An authenticated Remote request to the nonexistent Expert execution route could invoke neither operation.

[3T qualification](STAGE-3T-QUALIFICATION.md) uses [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110) for exact availability, [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111) for composition, [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112) for search and accessibility, [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) for local isolation and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119) for measured coverage. Existing 3E.3, 3M, 3N, 3P and 3S controls remain responsible for credentials, cache, presets, archive writes and explicit restrictions. The 3R.2 transfer path is separate.

## Result on the Release build at `298efae`

Both 2026.12.06 and 2026.12.12 listed 47 distinct available rows from one provider (`curl_cffi`), zero unavailable and zero rejected. Each shell and executable produced this sequence with identical page content, `probe-1`, format `0` and exit code 0.

| Run | Requested | Observed family | Sec-CH-UA present |
|---|---|---|---|
| 1 | No switch | Chrome | No |
| 2 | chrome-152:windows-10 | Chrome | Yes |
| 3 | firefox-155:windows-10 | Firefox | No |
| 4 | Cleared, no switch | Chrome | No |

Those 16 runs plus 12 additional analyses produced 28 page GETs and zero media requests. Separate checks covered Chrome on macOS, Firefox format listing, and Chrome with both restrictions from a reviewed file. Four subsequent ordinary queue jobs each delivered a local MP4, with one History entry per job. Expert alone created none. Additional profile reads took 4.107–4.239 seconds including runtime verification in the four main runs. No list is loaded on startup.

The [implementation overlay](YTDLP-OPTION-IMPLEMENTATION.json) and [generated ledger](YTDLP-OPTION-PROGRESS.json) change only `--impersonate` to `expert-local-reviewed`. The 250 groups with 317 spellings now have 183 integrations including 45 partial, 32 earlier scoped workflows, 18 pending and 17 unavailable. The existing list gets no additional credit.

## Boundaries

The value must be one full, exact client and OS from the current verified table. A second occurrence is an error even when identical. No target may originate from a configuration file or alias. Use a single HTTP(S) URL with simulation, optional ID and format ID printing, or ordinary format listing. No command, account, preset, forced checks, file operation, queue, Batch, LIVE, Remote, PWA, browser extension or scheduling integration was added. No automatic fallback occurs. See [review rules](EXPERT-CLI-CONFIG-AND-EFFECTS.md) and [security](EXPERT-CLI-SECURITY.md).

Evidence covers local HTTP and the upstream decision up to the recorded library call. It does not establish a TLS fingerprint, the actual operating system, behavior of every target or extractor, or compatibility with a public site. ModernFormsTestHost exercises application controls. Native desktop, screen reader, physical DPI, full-suite, packaging and publication checks were outside this run.
