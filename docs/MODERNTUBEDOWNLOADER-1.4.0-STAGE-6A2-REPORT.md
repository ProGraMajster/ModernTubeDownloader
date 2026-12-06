# ModernTubeDownloader 1.4.0 — Stage 6A.2 report

## Baseline

Development started at `69a6a71331616a5c620027dde8fa953032542ca8`. PRs #41 through #45 are merged. Both hosted checks for the integration commit succeeded. The pinned development stack is ModernFormsNext 1.12.1, .NET 11, C# 15, and Windows x64 self-contained `1.4.0-dev.1`. The current public tag is `v1.3.2`. [Development branch CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716688089) · [Integration PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46716703691)

## Work status

| Issue | Status | Evidence or next acceptance boundary |
| --- | --- | --- |
| #10 Smart Queue | INTEGRATED | Persistent priority, fair admission, local bulk commands and guarded remote priority edits. Native accessibility remains open. |
| #11 Named presets | INTEGRATED | CRUD and application in video, playlist, Batch and Queue actions. Further qualification includes native accessibility, full-format playback, and real download and retry. Web Remote selection is tracked under #17. |
| #12 History location audit and relinking | PARTIAL | The read-only audit and bounded candidate search are implemented. Identity corroboration, the recoverable two-store update, and duplicate guidance remain open. |
| #13 FFprobe verification | INTEGRATED | Manual verification through History and completed queue details, optional bounded background verification and independent persistent summary. Isolated native and real-download end-to-end checks remain open. |
| #14 Scheduled VOD | INTEGRATED | Set, edit and remove a date on a queued VOD job. The existing scheduler admits it once due. Native qualification remains open. |
| #15 Command palette | INTEGRATED | Shared Classic and Modern palette, configurable shortcut, localized search and existing action handlers. Native IME and focus validation remain for Stage 7. |
| #16 Troubleshooting | PARTIAL | Failed VOD details open the correlated operation with a typed summary, related logs and a scoped export. LIVE, Batch, tool and updater entry points remain open. |
| #17 Web Remote | INTEGRATED / PARTIAL QUALIFICATION | Guarded VOD priorities, named presets, bounded LIVE paging and stable editors. Review mobile layout and actual reconnect behavior. |
| #22 Startup decisions | INTEGRATED / PARTIAL QUALIFICATION | Eligible foreground checks show the offered version, a guarded one-time Install now action, Later and Skip. Native startup and installer qualification remains. |
| #6 Process API | DECISION DOCUMENTED / PARTIAL QUALIFICATION | Keep the current runner, with explicitly disposed readers. Synthetic scenarios covered bounded probes, cancellation, timeouts, descendants, both streams and handle ownership. Long-transfer retained output still needs qualification. |

## A — Queue priority and bulk actions

One in-memory scheduler turn implements the repeating admission sequence High, High, High, High, Normal, Normal, Low. Vacant lanes are skipped. A continuously eligible Low job at its lane head receives a slot in at most seven admissions, and earlier jobs in the same lane retain FIFO or manual order. The turn restarts when the queue is loaded. Priority and queue order survive reload. Existing jobs default to Normal.

Both downloads layouts open the same Queue actions dialog from the queue menu. Its own status filter selects at most 30 visible rows per page. Page selection and selection of all filtered results are explicit. The preview records exact identities, positions, eligibility and skipped reasons. Confirmation rechecks the approved set within the queue. An admitted job retains its worker ownership through checkpoint completion. Bulk actions write one candidate checkpoint before publishing changes to the runtime queue, preserving active worker references. Global pause affects the whole queue. Record removal leaves media on disk.

Targeted Release validation covered scheduler order, all existing queue processor and recovery tests, 2,700 mixed legacy jobs, stale selection, an in-flight write, a failed write, playlist projection and all locale catalog formats. The test selection passed 65/65. Hosted checks and any remaining functional criteria are linked from each implementation PR.

[Queue priority and bulk actions PR #46](https://github.com/ProGraMajster/ModernTubeDownloader/pull/46) · [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721098279) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721111671)

PR #46 was integrated as `9f22c5f0b295a96db4ab808a0b44f537e0f2bed0` after both runs succeeded on the PR head. The post-merge audit discovered the four reviewed #47 screenshots while the validator on the development branch still lacked their exact hashes. All four hashes were verified locally and registered in the independent audit fix. The historical scan and all other policies remain active. [Failed development CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46724758257) · [Audit fix PR #48](https://github.com/ProGraMajster/ModernTubeDownloader/pull/48)

### Named download presets

[Named download presets PR #47](https://github.com/ProGraMajster/ModernTubeDownloader/pull/47)

PR #47 merged as `5314397478987028f5076b71c3ec26bf5b323a45` after both hosted checks succeeded on `ea8b3e4`. Its merge includes the exact hashes needed by the repository audit. [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46725130281) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46725148313) · [Development merge CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46727897709)

The shared catalog saves up to 100 presets with stable IDs and schema version 1. The resolver applies global settings, then a named preset, then explicit job options. Video and playlist show effective values before application. Batch stores a separate snapshot with the selected list, preserves an explicitly saved destination, and retains per-row format overrides. Existing Batch metadata uses its recorded destination until the user explicitly edits it. Queue bulk application excludes claimed, active and retry/recovery jobs. Prepared downloads keep their output flags and chosen directory across retries, even after catalog changes. Existing file conflicts use the non-overwriting path for presets.

Release qualification covered 143 queue, Batch, localization, presentation and dependency tests. The 16-case focused qualification passed again after pinning the preset actions to the dialog footer. Tests retained explicit Batch destination and row options on reopen, rejected invalid catalog writes and checked existing job options after preset deletion. The 2,700-record queue round trip took 173 ms in this run and the 1,300-record Batch test took 29.5 s, including analysis, checkpoints and reconciliation. These are isolated test durations. The Stage 3 benchmark remains qualified separately.

| TestHost render | Classic | Modern Dashboard |
| --- | --- | --- |
| Named presets | [Classic](stage-6a2/named-presets-classic.png) | [Modern Dashboard](stage-6a2/named-presets-modern.png) |
| Queue actions | [Classic](stage-6a2/queue-batch-classic.png) | [Modern Dashboard](stage-6a2/queue-batch-modern.png) |

The screenshots show synthetic data with Polish labels. Native window focus, screen readers and physical DPI require the isolated Stage 7 session. PR #47 integrated the same four reviewed hashes as #48. The post-merge audit passed and #48 was closed as superseded.

## B — History and media reliability

Media verification reads finalized containers up to a 15-second deadline. It opens the file with a read-only sharing lease, uses the verified FFprobe tool and limits output to 16,384 characters per stream. It accepts known local media files and restricts recognized demuxers and FFprobe protocol access. The summary contains a timestamp, independent outcome, typed result code, recognized streams, duration and tool version when available. It retains neither FFprobe stderr nor arbitrary media metadata. File availability and the canonical History row are checked again before saving. Verification reports header and stream facts. Complete playback requires a separate check. [FFprobe documentation](https://ffmpeg.org/ffprobe.html) · [FFmpeg input format options](https://ffmpeg.org/ffmpeg-formats.html)

The optional automatic mode defaults to off. It accepts only fresh, finalized History entries, with up to 16 waiting items and one bounded process shared with manual verification. A full automatic buffer skips additional entries and records a diagnostic event. Users can run the manual action from either shell. Download and LIVE completion states remain independent of media verification.

34 Release tests passed with the local real-tool smoke enabled. FakeTool covered timeout, cancellation, missing and corrupt files, tool unavailability, oversized simultaneous output, invalid JSON, no streams, a container mismatch and protection of a changed History reference. The real-tool test generated a one-second PCM WAV in an isolated profile, verified it, then checked an invalid WAV. Both shells rendered the result through ModernFormsTestHost. Native window behavior, a real download or recording followed by verification, and test coverage for permission-denied and offline-drive cases remain open.

The first hosted FFprobe revision failed the existing compact History layout regression because it added a third button to the Classic card. The Classic action now uses the selected record in the History header. The old card height, two card buttons and regression assertion are retained. The headless Debug verification, compact, locale and History paging selection passed locally. [Initial hosted failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46726899615) · [FFprobe verification PR #49](https://github.com/ProGraMajster/ModernTubeDownloader/pull/49)

### History file locations

The History action runs on demand in both shells. Scope options cover the selected item, its current page, or the first 10,000 filtered rows. It keeps the original location status visible and displays provisional matches separately. Search covers only folders selected by the user. It considers at most five roots, 20,000 visited filesystem entries, eight subfolder levels and five displayed candidates per name. Link and system paths are excluded and incomplete searches are flagged. The current slice compares candidate names and recorded file size. The candidate results are advisory, so matching names and sizes cannot change any reference.

15 targeted Release tests passed, including paging, two isolated shell tests, read-only media and History evidence, a bounded search and cancellation. The 10,000-address test took 1.19 seconds for repeated reads of a small synthetic file in one local volume. It measures test execution with warm directory metadata. Removable media, permission-denied handling and a distinct-file large-volume test remain for isolated qualification.

Continue #12 with corroborated candidate identity, stale-file revalidation and the existing Organizer ownership boundary. Persist intent before either store changes, replay by canonical IDs and revalidate the destination during recovery. Test a failure between the two store writes and contention with Organizer. Add duplicate guidance for VOD, playlist and Batch using current file availability without full-history or full-disk scans on enqueue.

[History location audit PR #50](https://github.com/ProGraMajster/ModernTubeDownloader/pull/50)

A subsequent hosted build passed all executed tests and hit the no-skips gate for the machine-specific WAV probe. The generated WAV test now exercises the verified FakeTool in normal CI and can use a real tool pair through the explicit local test setting. Both routes run the same outcome, duration, stream and invalid-file assertions. [No-skips gate evidence](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46729461637)

## C — Scheduled VOD

The shared queue menu edits the selected queued VOD job. A schedule stores an unambiguous UTC instant, the original time-zone ID and the selected local offset. The editor rejects invalid local times during the spring transition and requires an offset during the autumn overlap. Removing a schedule makes the job eligible under the existing queue rules. The scheduler skips future jobs, applies the existing priority and pacing to eligible ones, and uses the existing clock contract for the next due instant. Reopening after a deadline makes the job eligible when the app is running and the queue allows admission. The LIVE subsystem and Windows startup settings are outside this operation.

98 targeted Release tests passed. Coverage includes ambiguous and skipped local times, changed display zone, missed deadlines on reopen, a stale schedule preview, preserved pause, multiple due times, existing concurrency/recovery/pacing, and saving and removing a date in both shells through TestHost.

PR #51 merged as `6eb52b308dea33fe5483f66af2095179283e4365` after both checks passed on its exact head. The later development push run passed. The separate development PR run failed an existing Batch preference test during temporary profile cleanup while an appearance write was open. The local combined qualification passed the original test. The regression now posts input through the test dispatcher so the UI continuation uses the same context as production. The same persistence assertions passed in the 63-case targeted B, Batch and scheduling check. [Scheduling PR #51](https://github.com/ProGraMajster/ModernTubeDownloader/pull/51) · [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46733525446) · [Batch test failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46733542372)

## C — Command palette

The shared palette opens from the window caption or the configured window shortcut. Ctrl+K is the default. Ctrl+Shift+K and disabled are supported. Filtering uses localized names and aliases. The Settings subpalette reuses the established control metadata and reveal path in both shells. History search focuses the current History view. Navigation, diagnostics and the update check call their existing actions. Commands recheck availability before execution.

77 targeted Release tests passed. TestHost covered both shells, shortcut changes, search and keyboard selection, Escape focus restoration, safe command availability and exact Settings option reveal. The native IME and accessibility paths still require an isolated Windows session.

[Command palette PR #52](https://github.com/ProGraMajster/ModernTubeDownloader/pull/52)

## C — Troubleshooting

The failed VOD action opens the existing Operations page by queue identity. The header uses the stored classifier category, bounded numeric values and timestamp. Legacy free-form fields are excluded from the copyable summary. The related log query includes the operation and its directly related child events. The contextual export shows the operation ID and requires the existing save dialog. The queue retains its existing retry and persistence controls.

66 targeted Release tests passed. The two TestHost shells checked operation correlation, exclusion of an unrelated row and the fixed export scope. A hostile legacy record verified that the summary retains no source URL, credential text, path or free-form tool output. Existing transfer resilience and diagnostic-reader checks also passed.

Continue #16 with the stable operation identities and entry points for failed LIVE parts, Batch items, tool preparation and updater checks. Add only actions supported by the observed failure and current service state. Qualify screen-reader navigation and cancellation while loading a real retained diagnostic file.

[VOD troubleshooting PR #55](https://github.com/ProGraMajster/ModernTubeDownloader/pull/55)

## C — Foreground update choices

A manual foreground check that finds a newer stable release offers Install now, Later and Skip version within the remaining startup budget. Install now authorizes one version in the current session. It rechecks persisted Batch and Organizer evidence and in-memory work before preparation, then uses the existing package verification and handoff, including the final shutdown guard and commit marker. Later and Skip persist through the existing updater state and verify that the displayed version is still current. The automatic opt-in path retains its existing automatic preparation and Continue action. A current, disabled, failed or offline check has no choice screen. [Startup update policy](../STARTUP_UPDATE_POLICY.md)

150 focused Release cases passed through the final startup tree. New coverage includes a stale offer, work appearing after the prompt, durable Later and Skip, no prompt for a current version, and a synthetic guarded handoff without changing opt-in. The TestHost prompt checks included Polish and German at 100% and 200% text scaling.

[Foreground startup choices PR #56](https://github.com/ProGraMajster/ModernTubeDownloader/pull/56)

## D — Web Remote workflows

The browser uses the existing LAN server, middleware and mutation limits. A VOD priority change requires explicit Apply and the canonical queue's durable checkpoint. The server validates current eligibility and rejects changes after worker admission. Named preset selection sends only an ID and typed option overrides. The catalog exposes the ID and name. The effective destination stays on the desktop and requests cannot provide a folder, tool argument or credentials through the preset.

The browser reads at most 30 VOD and 30 LIVE rows per page. VOD and LIVE maintain independent filters and page cursors. The LIVE projection contains the existing recording duration, bytes, rate, status, next check and actions. Polling preserves priority drafts and the open priority selector. Interrupted requests keep the draft until an acknowledgement or a new server eligibility state. The earlier unpaged URLs remain compatible with existing clients.

17 focused Release tests passed. Loopback authentication and Origin validation, invalid priority, active-job rejection, atomic priority persistence, preset option snapshots and LIVE paging were exercised. All 97 JavaScript tests passed, including validation, form preservation and bounded LIVE and VOD requests. Mobile browser rendering and reconnect after a real link drop remain open. The optional tool and storage summary is deferred within the current milestone.

[Web Remote PR #54](https://github.com/ProGraMajster/ModernTubeDownloader/pull/54)

## D — Process API decision

The isolated comparison preserved the existing process owner and revealed per-launch growth when the runner left the acquired output readers for finalization. Explicit disposal reduced the observed increase from 74 to 2 handles across 36 measured launches. New one-shot capture remained slower to close a process tree when a grandchild retained the output pipe. The 65-test focused regression passed with the disposal change. [Decision and qualification data](development/process-api-evaluation.md)

[Process evaluation PR #53](https://github.com/ProGraMajster/ModernTubeDownloader/pull/53)

## Integrated qualification and remaining work

The combined product tree through the Process change passed 102 focused Release cases and all 97 JavaScript cases. The final troubleshooting tree passed 159 focused Release cases, including diagnostic evidence and layout. The regression selection included queue and Batch behavior, verification and file audit, paging, schedules, the command palette and loopback Web Remote. Headless checks used isolated profiles, synthetic files and the existing TestHost. They exercised legacy queue deserialization with Normal priority, preserved Batch options, and covered reopening with accepted option snapshots or schedules. Clean Windows/AppData migration and the complete deployment matrix remain Stage 7 work.

The development branch contains the integrated feature tree at `895bcfc7f8312f47912da0644c1b705ddf920496`. Each integration entry below passed its active hosted push and PR checks at the listed head. The merge tree was checked against that exact head before each stacked PR was merged. The hosted startup-choice PR artifacts contain 1,789 passing tests in Debug and 1,789 in Release, with zero failures and zero skipped tests.

| Integrated feature PR | Qualified head | Development merge | Hosted qualification |
| --- | --- | --- | --- |
| [#46 Queue priority and bulk actions](https://github.com/ProGraMajster/ModernTubeDownloader/pull/46) | `b0c417b` | `9f22c5f` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721098279) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46721111671) |
| [#47 Named presets](https://github.com/ProGraMajster/ModernTubeDownloader/pull/47) | `ea8b3e4` | `5314397` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46725130281) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46725148313) |
| [#51 VOD schedules](https://github.com/ProGraMajster/ModernTubeDownloader/pull/51) | `32c3299` | `6eb52b3` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46730025559) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46730063854) |
| [#50 History location audit and #49 verification](https://github.com/ProGraMajster/ModernTubeDownloader/pull/50) | `bfee006` | `fc5075a` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736361180) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736374677) |
| [#52 Command palette](https://github.com/ProGraMajster/ModernTubeDownloader/pull/52) | `f7ac278` | `2eff6fc` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736356975) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736378269) |
| [#54 Web Remote](https://github.com/ProGraMajster/ModernTubeDownloader/pull/54) | `0ee5833` | `c82dd03` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736357920) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736373877) |
| [#53 Process evaluation](https://github.com/ProGraMajster/ModernTubeDownloader/pull/53) | `77b064f` | `c7b70a0` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736358359) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736374017) |
| [#55 VOD troubleshooting](https://github.com/ProGraMajster/ModernTubeDownloader/pull/55) | `926db7b` | `4add1bd` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46738132764) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46738147582) |
| [#56 Foreground startup choices](https://github.com/ProGraMajster/ModernTubeDownloader/pull/56) | `77992af` | `895bcfc` | [Push](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46739588737) · [PR](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46739604181) |

An earlier, superseded #52 PR run for the same head reported access denied while cleaning a synthetic restarted executable in `RealUpdaterCommitsEvenWhenRestartFails`. Its failure remains available. The active PR and push checks for that head passed with the existing updater assertions. [Earlier failure](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/46736375750)

The development merge has independent post-merge runs. The latest public release remains `v1.3.2`, and the milestone issues with outstanding acceptance or qualification remain open. [Development push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47156716282) · [Development integration PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47156732387)

For #22, qualify the startup screen at physical DPI with different policies and a real isolated two-process restart. Verify interrupted startup, stalled or unavailable networking, and Later/Skip on cold launches with an eligible stable offer.

## Stage 6B and Stage 7

The [UI/UX audit](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) and [release qualification checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md) remain the records of remaining presentation and native work. The original Stage 3 soak remains incomplete. Stage 7 retains the isolated Windows sessions, real downloads and installer acceptance.
