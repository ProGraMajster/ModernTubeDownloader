# Windows 3S · Explicit restrictions in yt-dlp Expert CLI

## Using the feature

From Classic or Modern Dashboard press **Ctrl+K**, open **yt-dlp Expert CLI** and select the reviewed Windows version. Search for the flag or its translated hint, then insert it before the URL separator. The following example uses a placeholder. Substitute one authorized URL.

```text
--no-exec --no-mark-watched --simulate --print id --print format_id -- https://example.invalid/video
```

An equivalent UTF-8 `rules.conf` can supply the two switches.

```text
--alias --mtd-no-command --no-exec
--mtd-no-command
--no-mark-watched
```

Use **Import config**, put `--simulate --print id --print format_id -- https://example.invalid/video` in the editor, then **Review**. Check the file receipts, alias provenance, effects and redacted arguments. **Run** starts the analysis. **Cancel** stops it. The editor can also use `-t mp4` for reviewed format selection. No media file is implied by a format ID.

The following input is refused in full, even if placed in a relative include. The marker has no execution permission.

```text
--exec CANARY --no-exec --simulate -- https://example.invalid/video
```

## Independent decisions

| Public group | Previous state | New local Expert behavior | Why it qualifies |
|---|---|---|---|
| `--no-mark-watched` | Catalog switch, absent from Expert search and defaults. Manual, file and fixed alias rejected. | Request the native watched callback to stay off. Normally the default. No account-history erasure, change to MTD History or anonymity guarantee. | A controlled authenticated-state substitute demonstrated both callback requests. The negative setting suppressed both, including after the positive setting. Two real Windows builds accepted it and returned the same selection as the control. |
| `--no-exec` | Same refusal, no implicit reset. | Reset earlier native `--exec` declarations. Expert refuses user commands in every order. yt-dlp and authorized helpers can still run. | The actual parser registered multiple command phases and the processors reached the invocation recorder. Reset removed them. Later commands and the separate historical field remained effective in the controls. Both Windows builds executed the allowed analysis. |

Each decision is `expert-local-reviewed` within the [qualification](STAGE-3S-QUALIFICATION.md) boundary. Neither grants a new default effect, a generic download permission or a new security guarantee. Positive `--mark-watched` and `--exec` remain unavailable. Unsupported historical names remain outside the approved grammar.

## Architecture and compatibility

- `YtDlpExpertPolicy` resolves exact pinned definitions. A modifier is separate from the operation selector. Repetition and order survive in the preview, argument list and immutable occurrence list. No value, prefix abbreviation, standalone action or source alone is sufficient.
- `YtDlpExpertConfiguration` retains its bounded include and fixed-alias grammar. The existing definition check consumes the same approved set. File arguments expand in place, followed by editor tokens. Unused unsafe definitions fail too. No command hook is discarded to obtain a valid plan. Editing or changing runtime invalidates the file review. File digests are rechecked before acquiring the tool and immediately before use.
- `YtDlpExpertForm` shows localized search hints, accessible help and effect text. Each occurrence identifies the CLI or relative file and alias chain. The scrollable preview uses more of the available height in taller windows. All 16 resource sets include the four new strings.
- `YtDlpExpertService` retains the runtime lease and checks embedded release identity for restricted plans. It compares final ordered identities and source boundaries after the managed cache and optional JS adjustments. `AsyncProcessRunner` still uses `ArgumentList` without a shell, with a 45-second deadline, owned process-tree cancellation and a 512 Ki-character capture limit per stream. The fixture injects replay at the local utility call only. The shared process runner, verifier and VOD pipeline did not change.
- The ordinary queue's legacy custom-argument parser already accepted both exact negative spellings. `YtDlpInvocationComposer.Compose` still uses that parser. No typed queue option, preset migration, account preference or new scheduler, Batch, Remote, PWA, browser, skip-list or Android entry point was introduced. A normal queued transfer followed each replay series and retained the saved selector.
- Existing `--simulate`, cache, cookie, plugin, JS, file and single-source rules still apply. The private transfer JSON channel, extractor overrides, arbitrary archive writes, raw configuration loading, external commands and credentials remain outside this utility. See [configuration](EXPERT-CLI-CONFIG-AND-EFFECTS.md), [architecture](EXPERT-CLI-ARCHITECTURE.md) and [security](EXPERT-CLI-SECURITY.md).

## Qualification summary

The Release build at `c6190b2` passed 353 targeted executions covering 335 unique cases, with zero failures and skips. The isolated upstream controls passed 32 of 32 checks separately. All 36 YouTube replays returned `mtd3o000001` and format `18` with exit 0. Each approved run started one version probe and one analysis. Each shell and runtime then completed an independent queued transfer. Both runtimes refused the 3R.2 changed-ETag HLS and duplicate DASH controls. The dedicated native Mark controls each made one SponsorBlock request.

## Scope and next review

The work follows [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110), [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). No issue was closed or updated. For a new runtime, compare the pinned parser, session gate, callbacks, phase registration and legacy normalization, then repeat the isolated controls and Windows replay before extending the evidence.

The [implementation overlay](YTDLP-OPTION-IMPLEMENTATION.json) and [generated registry](YTDLP-OPTION-PROGRESS.json) cover 250 groups with 317 public spellings. The two independent Expert entries move the implementation count from 180 to 182, including 45 partial groups. The baseline stays at 32, pending moves from 21 to 19 and unavailable stays at 17. These counts describe the current routes. Full release qualification, public accounts and manual native desktop inspection are outside the evidence here.
