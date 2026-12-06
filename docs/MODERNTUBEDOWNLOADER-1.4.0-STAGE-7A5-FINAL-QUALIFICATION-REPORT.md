# ModernTubeDownloader 1.4.0 — Stage 7A.5 final qualification

The private release candidate targets Windows x64 and carries .NET 11.0.0 and ASP.NET Core. The source pins SDK 11.0.100, C# 15.0 and ModernFormsNext 1.12.1. Microsoft listed .NET 11.0.0 as the latest 11.0 runtime in the release metadata reviewed on December 5, 2026. [Microsoft .NET 11 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json)

## Integration and archive identity

PR #76 merged into the development branch at `83f95df9ec613779f663bc3b26aefd66b4873bb9` after the native History witness and successful push and PR checks for `ba7904a19d61e9cadf9b4dca8ad00b9a9f2f2dd4`. Its development ZIP and its native measurements have their own SHA-256. Stable source and packaging run in a separate worktree. [PR #76](https://github.com/ProGraMajster/ModernTubeDownloader/pull/76) · [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47551285699) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47551458276)

The release review draft is PR #77. PR #21 remains draft against `master`. The current public stable tag is `v1.3.2`. [PR #77](https://github.com/ProGraMajster/ModernTubeDownloader/pull/77) · [PR #21](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21) · [v1.3.2](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.2)

| Stable candidate witness | Value |
| --- | --- |
| Product and informational versions | `1.4.0` across GUI, Updater, NativeHost and Authentication |
| Assembly and file versions | `1.4.0.0` |
| Source commit | `74c61e71e59e61ec56416febe9d7395311d2f2bd` |
| Source tree | `41198b7348fe355929d4ba95a5e0359b7f8e62e5` |
| Release archive | `ModernTubeDownloader-1.4.0-win-x64.zip` |
| SHA-256 | `cfebd8b6c29ff98386c15d024f606c2e1dded44d2d889a12c91055de38f75e6f` |
| Archive size | 154,170,918 bytes |
| Package and manifest | 823 verified members. `candidate-manifest.json` contains member size and SHA-256, product metadata, runtime identities and package dependencies. |
| Standard packaging gates | Debug 1,826/1,826 and Release 1,826/1,826. JavaScript 97/97. Package hygiene PASS. |
| Exact-source remote CI | Both runs concluded SUCCESS for `74c61e7`. [Push CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47559559505) · [PR CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/runs/47559564298) |

Two preliminary packaging attempts stopped at the Debug gate. The first hit a sharing violation removing synthetic tool state. The second allowed an asynchronous shutdown to precede test-host disposal and triggered the headless host's creator-thread check. The final source completes the window operation, disposes that host on its owner thread and drains services before removing the fixture. The targeted checks passed 15/15 before the standard process was rerun. Raw TRX files and logs from all three runs remain local.

## Native History search

The Windows 11 Pro 24H2 guest had eight vCPUs and 16 GiB configured memory. It copied the exact PR #76 ZIP from a transient read-only QA share, then independently obtained SHA-256 `12349a411f7f135ada64eca8e5a50d2b0c875184a5ab2aaf0b7b0286b23220d3`. Its native process and records were isolated from the host desktop and all real user profiles.

| Interface | Records | First visible result, three searches | Keystroke acknowledgement, two keys | Superseded queries cancelled | Peak private / working set | Active queue |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Classic | 50,000 | 813–946 ms | 25–162 ms | 3 | 202.3 / 357.3 MiB | Idle |
| Modern Dashboard | 50,000 | 911–1,071 ms | 35–53 ms | 3 | 217.1 / 399.6 MiB | Idle |
| Classic | 100,000 | 1,175–1,324 ms | 33–51 ms | 3 | 272.8 / 450.4 MiB | Synthetic transfer completed |
| Modern Dashboard | 100,000 | 1,381–1,486 ms | 37–50 ms | 3 | 288.0 / 467.3 MiB | Synthetic transfer completed |

Each case verified the initial result count, page ordering, a Polish case-insensitive match with diacritics, acknowledgement of actual keys in the owned guest window, and native publication of three distinct results. The 100k cases kept a real queue worker active using a gated synthetic tool, released it after the search cases, and verified the recorded completion and output file. CPU is the application process delta divided by elapsed sample time and eight vCPUs. The four CPU means were 6.37%, 12.13%, 12.94% and 13.04%. These cases have different initial cache conditions. The first Classic case observed its window after 42.8 s and History readiness after 45.9 s. The remaining windows appeared after 3.2–7.2 s, and History readiness was 11.6–14.8 s. A paired cold-start benchmark remains open.

![VM native History memory and CPU](qualification/stage-7a5/history-vm.svg)

## Stable package in VirtualBox

The guest inventory found global .NET 8.0.34, 9.0.23 and 10.0.15 on x64 and .NET 8.0.34 and 9.0.23 on x86. The guest account belongs to the local Administrators group and the run used its non-elevated token. A fresh Windows image and a local account outside Administrators remain separate scenarios. The guest verified all 23 transferred input files, including the final ZIP, before extraction.

The controlled feed used the packaged update service and streamed the actual stable and synthetic ZIPs through its HTTP handler. Installed versions 1.3.2 and 1.4.0-dev.1 each staged the stable archive with its exact SHA-256. Installed 1.4.0 reported current against a 1.4.0 feed and made only the metadata request. Against the 1.4.1 feed it staged the private synthetic archive with matching SHA-256 `ed3ade785cb0bdcc8e646430c711ad07a9d165de728f0a5be8d8a1558a12163e`. All four preserved the profile sentinel. The native installation witness uses actual packaged workers in disposable guest copies.

| Scenario | Status | Observed outcome |
| --- | --- | --- |
| Offline startup | PASS | Native main window and structured startup terminal under a refused proxy, then repeated with the sole virtual network adapter disconnected. The guest reported the Intel adapter disconnected before and after the application witness. The host restored the transient NAT cable after 52.03 seconds. |
| Official 1.3.2 → stable 1.4.0 | PASS for install, profile and restart | The archived updater committed, launched the exact new executable and returned success. The restarted application loaded local `coreclr.dll` and `hostpolicy.dll` and logged completed startup. All 823 candidate paths, 17 legacy-only paths, the user-owned installation sentinel and five profile stores verified. |
| Development 1.4.0-dev.1 → stable 1.4.0 | PASS for install, profile and restart | The archived development updater reached the same independent witnesses and verified all 823 candidate paths and the profile. |
| Stable 1.4.0 → synthetic 1.4.1 | PASS | The packaged 1.4.0 updater committed and restarted the privately built 1.4.1 application. All 823 paths, the startup terminal, the local runtime and the protected profile verified. |
| Wrong checksum and declared version | PASS | The actual stable worker rejected the archives at Checksum and Validate with zero write markers. The preserved installation and profile verified after both. |
| Post-replacement rollback | PASS | A read-sharing handle on the last synthetic payload member allowed backup and blocked exclusive replacement. After 822 write markers the worker reported `restored`. Every one of the 824 original files, including the user-owned sentinel, and the synthetic profile matched its original hash. |
| Runtime, progress window and ASP.NET Core | PASS on targeted retry | GUI, NativeHost, five installer workers and five independent progress observers each loaded their own packaged .NET 11 `coreclr.dll` and `hostpolicy.dll`. The application forced an empty DOTNET_ROOT, answered the authenticated-mode loopback contract with HTTP 200, and exited normally after confirmation. The native installer covered finish, closed observer, killed observer, killed waiting worker and wrong checksum. The first attempt timed out at its 20-second main-window check. The retry preseeded verified synthetic tools while retaining the same time and installer assertions. |
| What's New | PASS for packaged content and Polish native flow | An idle copy of the migrated 1.3.2 profile showed all four bundled Polish sections and local provenance. Later retained the old acknowledgement. Explicit acknowledgement persisted 1.4.0 across restart. The exact packaged GUI DLL returned its English sections and exact link for `ja-JP`. That probe matched the DLL hash in the candidate manifest. Native Japanese presentation remains MANUAL REQUIRED. |
| Native features | PASS | History search control, two completed distinct jobs from a three-line Batch list, both visible queue cards, Organizer dry run, and the Overview, Performance, Logs, Operations and Environment tabs in Diagnostics Center. |

The combined migration probes first expected an automatic What's New window while their deliberately preserved queue contained pending work. The product startup guard defers this journey in that state, including a paused queue. The idle retry used a separate copy of the profile settings and journey ledger. The original queue hash matched after the Polish probe.

The initial feature probe did not find the owned Organizer dialog through the desktop UI Automation root. The follow-up located it by the product HWND. Its first Organizer preview exercised the protected-path guard, reporting `Organizer.Error.Reparse` for the supplied test source. The successful retry used a verified ordinary directory outside application data. The preview left the synthetic media and sidecars unchanged and created no destination folder. Both earlier results remain in the private evidence.

The temporary read-only VirtualBox share and both host loopback services were removed after qualification. The NAT cable was restored and the VM remained running. The host retained the package, manifests, summarized receipts, clock samples and original failed qualification records. Guest test files and system update progress were left in place.

## Sustained UI and LIVE

The 3,600-second native UI run ended **FAIL** at the existing clock-continuity guard. The owner took 14 process samples over 2.03–16.12 s after launch and completed cleanup after 32.05 s. Peak private memory in that startup window was 65,314,816 B and peak working set was 210,767,872 B. The native client supplied no completed round, and the sampler recorded no valid UI heartbeat. The watchdog disarmed after cleanup. The retained plot covers the sampled startup interval.

At the start of the test the VirtualBox virtual-synchronization offset was 354.25 s with catch-up active. The offset grew by about 2.48 s in the next 20 s. A separate 60.49 s guest clock probe with ModernTubeDownloader closed measured up to 21.61 s between wall and monotonic time and 21.61 s between wall time and the unbiased interrupt clock. Both exceed the 3 s continuity threshold used by the native soak. A full qualification requires a dedicated clock-stable session. [Oracle VirtualBox time synchronization](https://docs.oracle.com/en/virtualization/virtualbox/7.2/user/guestadditions.html)

![Partial stable VM native soak memory and CPU](qualification/stage-7a5/native-soak-vm.svg)

The first sustained LIVE attempt ended **FAIL** before Recording. Its retained profile stayed in Starting. The application log showed the initial external-tool launch and a guest clock gap of about 87 s during startup. The targeted retry started verifying the existing hashed executables. VirtualBox recorded guest bug check `0xA` and an ACPI reset at about 21:13 Europe/Warsaw. The retry produced its setup receipt and ended **INTERRUPTED** before the tool and HLS readiness receipt. Windows displayed update configuration during the next boot. The sustained recording remains MANUAL REQUIRED and the failing kernel component remains undetermined. [Microsoft bug check 0xA reference](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/bug-check-0xa--irql-not-less-or-equal)

## Previous interrupted run

The original Stage 3 soak remains **FAIL**, with 1,914.26 of 3,600 seconds captured. The user deliberately stopped the shared-desktop automation when repeated activation interfered with Discord and a livestream. The observed `NavOther` visibility timeout is consistent with the separate minimized-window repro. Its exact foreground state at the point of failure was unrecorded. Partial measurements include 63 navigation rounds, 26 History pages, 384,585,728 B peak private memory and a 237.18 ms peak heartbeat age. The 7.5 GB production case remains unreproduced.

Six synthetic Batch session snapshots changed from phase 0 to phase 6 and gained a reconciliation journal. A deterministic replay found two linked completed jobs per affected session. Original entries, queue, History, LIVE and source fixture stayed byte-identical. [Prior immutable result and Batch evidence](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A-QUALIFICATION-REPORT.md#historical-stage-3-soak)

## Milestone audit

GitHub listed all 23 milestone issues as open on December 5, 2026. The evidence column records this stage or its relevant earlier witness. [GitHub milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1)

| Issue | Status | Evidence and remaining acceptance |
| --- | --- | --- |
| #4 | Open | Deterministic second-check regression covered in source CI. |
| #5 | Open | The stable package carries .NET 11. See the guest runtime evidence. |
| #6 | Open | The retained Job Object runner and bounded process output remain covered by earlier process work. |
| #8 | Open, deferred | The pinned 1.12.1 integration is included. Auto-hide taskbar stays deferred. |
| #9 | Open | Native History passed on the PR #76 ZIP. See the sustained guest sampling. The historical 7.5 GB case remains unreproduced. |
| #10 | Open | Durable priority and safe bulk contracts have source coverage. Real-device and larger interactive use remain acceptance items. |
| #11 | Open | Preset resolution has existing queue, download and Batch evidence. Full provider combinations remain manual. |
| #12 | Open | Relinking integrity has source coverage. Native interruption between both store writes remains an acceptance item. |
| #13 | Open | Existing controlled FFprobe evidence covers generated and downloaded media. See the recorded sustained LIVE result for this candidate. |
| #14 | Open | Durable scheduling and DST rules have source coverage. Real-device clock and sleep scenarios remain manual. |
| #15 | Open | Command palette and Settings search have headless coverage. Physical IME and screen-reader acceptance remains manual. |
| #16 | Open | Typed troubleshooting and scoped exports have source evidence. Native correlated operations and device signals have narrower coverage. |
| #17 | Open | Browser contracts and loopback evidence cover the paired workflow. Physical phone/LAN pairing and reconnection remain manual. |
| #18 | Open | The 16 catalogs have source validation. Physical accessibility and extreme DPI and text scale remain manual. |
| #20 | Open | Overall release qualification and approval are tracked here. |
| #22 | Open | See the stable startup and installer outcomes. Extended installer and recovery cases retain their own statuses. |
| #23 | Open, original cause unknown | Controlled Windows file sharing can exercise rollback. The original reporter's access denial remains undiagnosed. |
| #28 | Open | Original entry preservation and reconciliation have existing automated evidence. Affected real-profile acceptance remains manual. |
| #32 | Open | Event and timeline contracts have source coverage. See the stable Diagnostics Center witness. Physical stall/suspend and export review remain separate. |
| #63 | Open | Existing historical tool-layout and lease evidence covers controlled retention. Real disk reclamation and concurrent provider workloads remain manual. |
| #64 | Open | Destination changes and incomplete scans have source contracts. Different physical volume faults require a disposable lane. |
| #65 | Open | Existing scope, safety and same-volume recovery evidence is applicable. Cross-volume and native accessibility scenarios remain manual. |
| #66 | Open | Verified missing candidates and protected admission have source coverage. End-to-end authorized provider acceptance remains manual. |

## Release decision

**MANUAL QUALIFICATION REQUIRED.** Exact release and update-integrity evidence is available for this archive. The 60-minute native UI and sustained LIVE/FFmpeg gates require a stable dedicated Windows session. Remaining manual coverage includes clean Windows without globally installed runtimes, a non-administrator account, physical DPI and accessibility, cross-volume Organizer recovery, a paired phone and authorized provider scenarios. The stable release and the integration to `master` await the owner's approval.
