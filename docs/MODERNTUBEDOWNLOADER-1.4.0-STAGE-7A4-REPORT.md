# ModernTubeDownloader 1.4.0 — Stage 7A.4 remaining qualification

**Release verdict: MANUAL QUALIFICATION REQUIRED**

The prior Stage 7A artifact and its evidence remain archived. History search has a reproducible worker bottleneck and a separate measurement artifact. A bounded worker change improves the real collation stage. The release still needs an approved guest or dedicated Windows session and the final stable-metadata package before Stage 7B review.

## 1. Evidence and integration

| Item | Status |
| --- | --- |
| Archived private candidate | `1.4.0-dev.1`, source `2b7c8fda72e436ca31009f6c87e0b13787dd245c`, tree `5bfcafdf37bed3ec86bf0706d1b1c6b7c12a4fdb`. Verified unchanged SHA-256 `792ea8e87f4453ab869bc0c15e4fc1932c0c273cd920b3c77262b0ff4f0ee2fe`. Release, Windows x64, self-contained .NET 11, ModernFormsNext 1.12.1, C# 15, 823 entries. |
| Stage 7A preservation | [PR #75](https://github.com/ProGraMajster/ModernTubeDownloader/pull/75), head `dae899bb5989c50d20c714bbab9ad7318c92fa70`, targets the 1.4.0 development branch. It preserves reports, manual QA, draft changelog and two corrected test tools. [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47549525936) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47549549493) |
| Stage 7A.4 | Separate History patch, targeted test and revised measurement in the Stage 7A.4 pull request. The existing stable release is v1.3.2 and [PR #21](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21) stays draft. |
| Product evidence boundary | Source tests and Stage 7A.4 Release-mode probe results cover the History patch. The archived Stage 7A ZIP contains the original History worker. A stable candidate with the patch requires its own manifest, hash and targeted package acceptance. |
| Local evidence | Stage 7A `artifacts/stage-7a/` and Stage 7A.4 `artifacts/stage-7a4/` are separate ignored directories. Raw timings, failed pilots, logs, fixtures, private ZIPs and machine identifiers stay local. |

## 2. History search

### Recorded timings and cause

The original probe advanced virtual time by exactly 5 ms after each TestHost iteration, including work to drain the dispatcher, layout, rendering and an OS sleep. A 200 ms debounce needed roughly 40 iterations. A busy TestHost could take seconds of elapsed wall time to advance the virtual timer those 200 ms. The revised probe advances the clock by monotonic elapsed time and caches its readiness control. A legacy cadence option reproduces the former timer behavior. Each narrow query requires a one-result count and the correct visible row before it completes.

| History rows | Shell | Stage 7A historical (ms) | Elapsed probe before, median (ms) | Elapsed probe after, median (ms) | Worker before → after, median (ms) |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1,000 | Classic | 966 | 241 | 320 | 8 → 10 |
| 1,000 | Modern | 1,919 | 355 | 317 | 12 → 7 |
| 10,000 | Classic | 1,173 | 341 | 420 | 63 → 67 |
| 10,000 | Modern | 2,447 | 450 | 394 | 124 → 68 |
| 50,000 | Classic | 1,358 | 614 | 348 | 370 → 104 |
| 50,000 | Modern | 2,583 | 937 | 444 | 347 → 134 |
| 100,000 | Classic | 2,594 | 1,438 | 520 | 1,202 → 218 |
| 100,000 | Modern | 3,744 | 1,575 | 727 | 1,276 → 238 |

Each current matrix cell is three repeats of the original row-49 query in a Release TestHost process on the physical Windows 11 build 26300, i9-14900K, 32 logical processors. Inputs came from hash-verified copies of the original Stage 7A profiles. Classic and Modern share the same search criteria. Measurements at 1k and 10k use the serial path throughout. They indicate side effects of TestHost and host load. Variable large baseline timings are shown as observed. Two independent fresh processes per shell at 100k gave four more narrow measurements per shell after the patch. Those medians were 503 ms Classic and 709 ms Modern. Their ranges were 475–546 ms and 528–1,167 ms. Native keystroke-to-pixel acceptance remains open.

The private timing build placed numeric markers around the existing stages. It used the same fixture and product logic before and after the patch. The warm Modern 100k row-49 repeat below isolates nested phases. The full publishing/layout call includes card work. Render capture is a later headless surface operation and includes TestHost capture overhead.

| Phase | Before (ms) | Bounded search (ms) | Interpretation |
| --- | ---: | ---: | --- |
| TestHost text input call | 0.6 | 0.7 | In-process keyboard route on the focused History field. |
| Edit to debounce callback | 220.4 | 221.1 | Timer configured at 200 ms, observed at the next pump. |
| Query preparation | 0.10 | 0.24 | Cancellation/token setup, trimmed query, culture/filter/cutoff and diagnostics. |
| Worker queue wait | 0.01 | 0.02 | Time from request submission to entering the worker. |
| Ordered snapshot sort | cached | cached | Initial sort on the original 100k rows took approximately 11–14 ms. No second sort was recorded for these warm queries. |
| Collection query and filter | 729.7 | 240.9 | Largest measured application phase. Locale-aware matching still uses the original fields and comparison. |
| Dispatcher wait | 6.8 | 6.8 | Completed result to the UI callback. |
| Publish result state | 0.001 | 0.002 | Assign result list, count and page. |
| Card reuse/build loop | 3.7 | 4.8 | The warm narrow query reused previously constructed cards. |
| Card layout, cumulative | 9.1 | 14.7 | Nested layout calls within the publish path. |
| List layout on resume | <0.1 | 0.1 | Owned list resume layout. |
| Final page layout and UI updates | 16.0 | 23.6 | Includes page summary, resize, inspector and final layout. |
| Complete page publication | 19.9 | 28.6 | Wall time in the existing page-render method, including cards and layout above. |
| First correct visible row, end to end | 1,011.3 | 537.2 | TestHost-visible control tree with a matching row. |
| Capture a rendered surface | 54.5 | 59.9 | Separate off-screen rendered frame and capture. |

For the original row-49 query the fixture has no thumbnail. A second query uses a valid cached fixture image, verifies its image control and captures a rendered surface separately. That Modern 100k trace recorded a 1.9 ms thumbnail cache load in each build. Image-on-control was observable roughly 140 ms after first row visibility in the earlier run and 91 ms in the bounded run, including the intervening frame capture. Native disk-cache cold decoding and compositor presentation require their own measurements.

With identical source and host setup the legacy Modern 100k cadence observed 1,857–2,767 ms from edit to debounce entry and 2,583–3,572 ms end to end. The corresponding elapsed-cadence runs reached debounce in 220–378 ms and visible results in 1,011–1,397 ms. The historical 3.744 s result remains valid for its original methodology. Pump and OS-sleep durations are retained separately. They overlap product execution on workers and should not be added to the worker or UI timings.

### Product change and regression checks

The large unscoped text search path now partitions comparisons across at most four workers and uses at most one worker for each four logical processors, capped at four. It activates at 50,000 rows when at least two workers fit and a query is present. Date/category-restricted projections use the existing serial comparison path. An index-aligned mask holds the result, and the original ordered traversal publishes it. Snapshot ordering, explicit reverse order, culture-aware comparisons, field coverage, category counts, paging, cancellation and view-side generation checks retain their behavior. The 100k mask is approximately 100 KB per in-flight request. Confirm the trade-off with concurrent provider workloads before declaring low-core capacity or memory behavior qualified.

- Local Release selection passed **25/25** History, paging, renderer, relinking and resource checks. The added >50k regression uses culture-equivalent composed/decomposed matches from all four fields across partition boundaries, order, counts, restricted filtering and cancellation.
- The uninstrumented full comparison and independent 100k reruns passed. On the 100k trials after the fix the old query token was cancelled, no old row first appeared after the replacement, the verified final row was selected correctly, and the log retained a cancellation outcome. TestHost dispatch was at most 0.67 ms and the slowest observed individual text-input call was 1.53 ms in those corrected 100k trials. These measure simulated input on the host dispatcher.
- Initial probe failures are retained. The capture API takes a pixel budget and the first attempt supplied an invalid argument. Another pilot flagged a legitimate result already visible before the next edit. The corrected probe distinguishes that case from a first publication after supersession and still asserts cancellation and final row identity. Temporary measurement instrumentation was removed from the proposed source.
- Run the revised probe with `dotnet PerformanceProbe.dll --history-search <synthetic-temp-profile> 100000 Modern Elapsed 4`. `Legacy` models the former clock. The evidence includes `history-phases.csv`, `history-uninstrumented.csv`, preserved per-trial outputs and `focused-history-release.trx`. See [automation boundaries](../AUTOMATION_TESTING.md).

## 3. VirtualBox and native qualification

Read-only inventory on 2026-12-05 identified one powered-off VM, `MFN-Windows-Test`, with 8 vCPU, 16,384 MiB RAM, 128 MiB of VRAM with VBoxSVGA, EFI, one virtual display, 3D disabled and NAT. VRDE is off. No shared folder or NAT forwarding rule was reported. Clipboard and drag-and-drop are bidirectional in the existing VM.

Snapshots are `Windows 11 24H2` and `MFN-Win11-24H2-VS2022-Ready`, with the latter selected. Cached guest properties report Windows 11 build 26100.1 and Guest Additions 7.2.22. The snapshot contents, servicing level, modern .NET inventory, guest account membership and effective CPU capabilities require guest inspection. The host-specific VM and snapshot UUIDs are in `virtualbox-read-only.json`. The original machine, disks, snapshots and configuration remained untouched.

The VM is a viable source for an **independent full clone**, subject to authorization and guest login. A headless start of that clone can keep the primary desktop free. An interactive guest session remains necessary for owned-window UIA, captures and the soak. A read-only folder scoped to the verified ZIP can transfer it to a new clone. Guest Control is an alternative once the clone's Additions and guest login are confirmed. Keep the profile, package and guest credentials isolated. The existing VM requires the owner's express approval for any operation beyond this audit.

| Remaining scenario | Status | Required evidence |
| --- | --- | --- |
| Clean runtime matrix and offline start | MANUAL REQUIRED | Clean serviced Windows snapshot, then separate none/.NET 10/.NET 11 states under an actual standard user. Record installation paths of GUI/CoreCLR/hostpolicy, NativeHost, updater and presentation plus loopback ASP.NET Core. Disconnect only the clone NIC for offline startup. |
| Supported Windows and minimum CPU | MANUAL REQUIRED | Serviced Windows 11 reference and Windows 10 Enterprise LTSC 2019 candidate floor with a supported patch. Record 22631 separately as historical. Verify x86-64-v2 without v3 by actual CPUID and repeat native text/rendering and startup. |
| Native performance and sustained workloads | MANUAL REQUIRED | 100k first visible result, real keyboard responsiveness, 60 min interactivity and independent sustained authorized LIVE/FFmpeg on a dedicated guest or lab session. Keep guest and physical measurements separate. |
| Organizer, Batch, Diagnostics and updater | MANUAL REQUIRED | Two disposable volumes, verify interrupted operations and recovery, native diagnostics and scoped export, native updater decisions, replacement/rollback/restart and network/disk failure. Earlier isolated service and archive migrations are accepted evidence for their covered paths. |
| Physical DPI, accessibility and desktop transitions | MANUAL REQUIRED | Real monitor/DPI transition, keyboard/IME/UIA/reader, correct maximize/Snap and focus, lock/sleep and resume. Dedicated test window required. |
| Phone and provider acceptance | MANUAL REQUIRED | Paired authenticated LAN device and approved source URLs, retention during real transfers, link interruption, reconnection, authorized content choices and real provider output. |

### Short owner checklist

1. Authorize a full clone of the `Windows 11 24H2` snapshot, or provide a dedicated clean Windows guest. Confirm a guest test account outside Administrators and a way to enter it. If credentials are needed, provide them through the guest login mechanism. A verified hash copy of the exact approved ZIP is sufficient to begin.
2. On the phone, pair with the candidate on the private LAN and record OS/browser and one short capture of queue priority/preset/pagination, paused draft, Wi-Fi drop/reconnect and revoked login. Redact pairing code, credentials and addresses.
3. On the physical lab display, change monitor and DPI with both shell modes while History, a modal and the command palette are open. Record effective DPI and the owned window. Expect reachable controls, preserved focus and stable layout.
4. Provide approved VOD, playlist, Shorts and controlled LIVE sources with expected streams and provider entitlements. In the dedicated session verify real output track/duration, short retry and one sustained LIVE/FFmpeg run. Record tool versions and terminal evidence.
5. For manual acceptance use the exact stable-metadata candidate once it exists. Verify existing profile data, update prompts and restart, native History search and both shells. Keep pass evidence scoped to tasks listed as outstanding. [Full manual QA](MODERNTUBEDOWNLOADER-1.4.0-MANUAL-QA.md)

## 4. Release risks and promotion

| Classification | Item | Risk and disposition |
| --- | --- | --- |
| Confirmed performance bottleneck, changed | Locale-aware History worker at very large sizes | High user impact on search latency. Bounded fix is verified in Release TestHost. Native latency, ordinary low-core CPU, and concurrency still need acceptance. |
| Measurement defect, corrected | Legacy TestHost timer multiplies debounce wall time | High risk of misclassifying performance. Retain the original results and publish the corrected breakdown. |
| Environment limitation / unexecuted | Clean Windows, non-admin, CPU floor and dedicated soak | High release risk until exact-package evidence. Failed and partial November 27 run remains historical. |
| Unexecuted | Real two-volume operations, native updater and session transitions | High data-integrity and rollback risk. Existing isolated outcomes cover individual paths. Apply the remaining acceptance matrix. |
| Unexecuted | Physical access and handset/provider behavior | Medium-to-high usability and compatibility risk. Qualify through scripted native and owner device workflows. |
| Deferred | Reported auto-hide taskbar issue, #8 | Known usability limitation with an explicit deferment. Preserve issue status and qualify independent window commands. |
| Further user evidence required | #23 original journal replacement denial | High impact if repeated. Controlled recovery evidence stands. Preserve the existing safeguards, keep the incident open and collect the journal and observed operation if it recurs. |
| Further evidence required | Historical 7.5 GB scenario, #9 | Potential high memory impact. Case remains unreproduced. Keep the partial original measurements and collect dedicated sustained native and real workload traces. |
| Release preparation | Stable version plus exact-version What's New entry | High risk of invalid self-update or lost acknowledgement if promoted without retest. `ReleaseNotes.json` currently ends at 1.3.2 and needs a reviewed 1.4.0 entry at promotion. |

After repository review and approval to prepare the final stable candidate:

1. Select the reviewed integration commit. Change `Version` and `InformationalVersion` in [Directory.Build.props](../Directory.Build.props) to `1.4.0`. Keep numeric assembly and file versions `1.4.0.0`. Bind the approved change notes to the exact `1.4.0` [bundled catalog](../ModernTubeDownloader/Resources/ReleaseNotes.json), including English fallback and reviewed Polish copy. Check installer, GUI, NativeHost and updater version/resource consistency.
2. Build the private stable-metadata ZIP through the standard [Build-Release.ps1](../scripts/Build-Release.ps1) path. Record source commit/tree, SDK/runtime, package manifest and hash as a new artifact identity. Finish exact-head Debug, Release, JS and hygiene CI. Recheck .NET 11 servicing before acceptance.
3. Verify archived release-to-stable and dev-to-stable selection with a controlled stable feed and matching archive metadata, no offer for already-installed 1.4.0, rejected wrong versions/hashes, and a valid second update with a separate private target. Confirm actual reboot/restart outcome, version-specific consent, What's New display and preserved acknowledgement/profile. Scope earlier low-level data evidence to equivalent inputs and unchanged code paths.
4. Repeat the final package checks in the clean runtime pane, targeted History and active-transfer tests and the remaining native and phone acceptance. Prepare release material using the draft changelog and known limitations for owner review.

**Recommendation**

Keep Stage 7B pending. The History improvement is ready for source review. Revisit Stage 7B after the release-blocking environment and exact stable package checks are complete, with the separately deferred taskbar and ongoing incident items explicitly recorded.
