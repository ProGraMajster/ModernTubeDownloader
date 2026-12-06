# ModernTubeDownloader 1.4.0 — checklista kwalifikacji wydania

Kwalifikacja etapu 7 jest oddzielna od macierzy testów CI i lokalnego Release `1.4.0-dev.1`. Zrealizowane próby ze starszych etapów zapisano jako dowód częściowy z własnymi rewizjami. Przed kwalifikacją utrwalić SHA commitu, SHA-256 paczki i konfigurację każdej maszyny. Testy natywne prowadzić w dedykowanej sesji Windows z izolowanymi profilami. [Milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1) · [#20](https://github.com/ProGraMajster/ModernTubeDownloader/issues/20) · [Zasady testowania](../AUTOMATION_TESTING.md)

## Pre-Stage 7A planning snapshot

| Stan etapu 7 | Próba | Potwierdzenie wymagane do zaliczenia |
| --- | --- | --- |
| NOT EXECUTED | Windows bez globalnego .NET | Otworzyć samodzielny ZIP po sprawdzeniu braku nowoczesnego .NET systemowego i per-user. Ustalić rzeczywiste pochodzenie CoreCLR GUI, NativeHost i Updatera. Pakiet zawiera .NET 11. |
| NOT EXECUTED | Windows tylko z .NET 10 | Ten sam artefakt z odnotowanym globalnym .NET 10 i bez globalnego .NET 11. Weryfikować propagację ścieżki runnera i restart. |
| NOT EXECUTED | Windows 11 build 22631 | Czysta VM z zapisaną edycją, aktualizacjami, stanem runtime i opcjonalnego Windows App Runtime. |
| NOT EXECUTED | Minimalny obsługiwany Windows | Zakwalifikować aktualnie wspieraną edycję i aktualizacje w macierzy .NET 11, z próbą na 17763 Windows 10 Enterprise LTSC 2019. Sprawdzić Skia, HarfBuzz, sieć, zainstalowane dystrybucje i fallback powiadomień. |
| NOT EXECUTED | x86-64-v2 bez v3 | Poświadczenie CPUID na docelowym CPU lub kontrolowanej VM. Uruchomić GUI, NativeHost, updater i rzeczywiste renderowanie. |
| NOT EXECUTED | Konto spoza grupy administratorów | Instalacja i update we własnym katalogu, zapis uprawnień i status niespodziewanego błędu dostępu. Sprawdzić opcjonalną rejestrację systemową w dedykowanym koncie. |
| PARTIAL | 60 minut natywnego UI | Ciągły przebieg w odrębnej sesji Windows. Surowy FAIL i pomiary z celowego przerwania 27 listopada zachować. Na nowo zarejestrować fokus/minimalizację i zakończony czas, używając FakeTool i oddzielnego scenariusza dla rzeczywistych materiałów. |
| PARTIAL | Końcowa macierz wydajnościowa | Powtarzalny pomiar 0/1k/10k/50k/100k, cold/warm, oba interfejsy, 40 kart Historii, cache miniatur 32 MiB i równoległa kolejka. Oddzielić CPU, WS, private bytes, GC/native, uchwyty, aktywność loggera i opóźnienie UI. |
| NOT EXECUTED | Fizyczna zmiana DPI i monitorów | Test 100% i 225% podczas przeciągania, przywracania, minimalizacji, okien modalnych, skalowania i nawigacji klawiaturą. Zebrać odczyty UIA i zrzuty. |
| NOT EXECUTED | Maximize, Snap and taskbar | Exercise Classic and Modern with the taskbar pinned and auto-hidden. The auto-hide window issue was reported again on stable v1.3.2. Investigation and repair of that incident are deferred under #8. |
| NOT EXECUTED | Rzeczywiste pobieranie | Zatwierdzone materiały testowe, jedno źródło publiczne, mała playlista/kanał/Shorts i próbki deklarowanych źródeł. Sprawdzić formaty, audio, fragment, napisy, metadane, miniaturę, pauzę, retry i odzysk. |
| NOT EXECUTED | LIVE i transkodowanie | Zaplanowane i aktywne LIVE, utrata sieci, zatrzymaj i zapisz, odzysk części oraz rzeczywiste narzędzia. Potwierdzić końcowy plik i Historię, wykonanie istniejących opcji kompozycji/transkodowania. |
| PARTIAL | Native Batch and Organizer | Use isolated volumes and profiles. Exercise incomplete Batch sessions, changing a destination after analysis, cross-page move review/cancel, recovery and Undo. Qualify missing-media preparation with offline/inaccessible roots and real supported variants before testing canonical queue admission. |
| PARTIAL | Managed tool storage | Verify approved synthetic legacy profiles, successful activation under running VOD/LIVE, retained FFmpeg and FFprobe, separately sampled physical free space and real signed/hashed tool packages. Observe the Settings review and cancellation in both shells. |
| PARTIAL | Natywne Centrum diagnostyczne | Zmierzyć rzeczywistą odpowiedź Dispatchera, odczyt, fokus, ukrywanie, zamknięcie i eksport na docelowym Release. Zweryfikować format wyjścia, limity, zakres i redakcję. |
| NOT EXECUTED | Blokada i uśpienie | Zarejestrować wyłączenie i powrót monitora oraz zachowanie LIVE, pętli kolejki, sieci, tray i okien po odblokowaniu. |
| PARTIAL | Migracje stabilnych do końcowej paczki | Na osobnych kopiach oficjalnych ZIP 1.2.1, 1.3.0, 1.3.1 i 1.3.2. Zachować kontrolne skróty danych oraz rzeczywisty restart, następne sprawdzenie i możliwość instalacji kolejnej bezpiecznej wersji. Zanotować warunkowość polityki `EveryStartup`. |
| PARTIAL | Aktualizator i rollback | Eksperymenty ze znanym/nieznanym rozmiarem, bez sieci, przerwanym pobieraniem, niezgodną wersją/SHA, brakiem miejsca, blokadą journalu i kopiowania, śmiercią instalatora/obserwatora oraz sprawdzonym rollbackiem. Wynik restartu oddzielić od terminala instalacji. |
| PARTIAL | Języki i dostępność | Parzystość 16 katalogów, PL/EN/DE redakcyjnie, mały ekran Web Remote, długie CJK, poziomy 80–200%, UIA i klawiatura. Zweryfikować pliki pomocy i wersję Co nowego dla kandydackiej rewizji. |
| PENDING | Odbiór zakresu i finalne CI | Rozstrzygnąć jawnie pozostałe kryteria milestone. Pełne Debug i Release, JS, kontrola paczki, trzy oddzielne runtime i testy danych historycznych dla dokładnego SHA. Raport etapów nie zastępuje decyzji właściciela o publikacji. |
| PARTIAL | Queue priorities and named presets | Exercise actual admission, page and full-filter selection, cancellations, pause, simulated write failure and restart. In both native shells verify preset application for a video, playlist and Batch, explicit destinations, format/subtitle choices, collision safety and retry after editing the preset. |
| PARTIAL | Scheduled VOD | Check future and missed due times across a cold launch, a clock adjustment, global pause and blocked output. Verify accessible offset selection for overlapping local times and preservation of the accepted instant after switching zones. |
| PARTIAL | Media verification | Stage 6A.3 automated ACL denial, isolated drive alias removal/return and timestamp changes during a held FFprobe operation. Verify a real completed download, finalized recording and native error/retry presentation. Confirm manual and optional automatic results survive reopen and active or partial files stay excluded. |
| PARTIAL | History file locations and relinking | Stage 6A.3 injected interruption between History and queue checkpoints and recovered with fresh services. In an isolated native Windows session, exercise offline volumes, inaccessible folders, ambiguity and changed candidates. Repeat the two-store interruption with a live process restart and verify unchanged media and user-visible outcomes. |
| PARTIAL | Command palette | Verify native Ctrl+K and the alternative shortcut across text fields, IME composition, caption and dialog state. Confirm arrows, Enter, Escape, UIA results and focus restoration in Classic and Modern. |
| PARTIAL | Web Remote queue and LIVE | Chromium headless checked 320, 360, 390 and 430 px and mocked reconnect. Qualify on a phone and physical LAN with actual loss of connectivity, pairing, revocation, stale edits, live progress, preset selection and optional readiness. |
| PARTIAL | Contextual troubleshooting | Qualify the native VOD, LIVE part, Batch entry and recovery, tools, check/transfer and installer result routes in both shells. Confirm correct correlation and legacy fallback, keyboard, physical DPI, copy redaction, ZIP scope and retained storage/queue guards. |
| PARTIAL | Process output retention | Run real long LIVE and FFmpeg work in isolation. Record private bytes, working set, managed heap, LOH, allocations, handles and CPU with final package and supported tool versions. Confirm last failure and final path, graceful stop, cancellation, and cleanup of child processes. Retain the separate synthetic comparison and the open historical 7.5 GB qualification boundary. |
| PARTIAL | Startup update choices | Verify Install now, Later and Skip in an isolated native Windows session, with saved preferences, stale offers, pending work, interrupted startup, real installer progress and restart. Headless evidence covers a version-scoped choice and the guarded handoff. |

[Przygotowanie maszyn etapu 2](QUALIFY-1.4.0-STAGE-2.md) · [Pomiary 3/3B](large-history-performance.md) · [Etap 4](MODERNTUBEDOWNLOADER-1.4.0-STAGE-4-BATCH-RECOVERY-REPORT.md) · [Etap 5](MODERNTUBEDOWNLOADER-1.4.0-STAGE-5-DIAGNOSTICS-CENTER-REPORT.md).

Stage 6B adds selected TestHost evidence at 80%, 100%, 150% and 200% in Classic and Modern layouts. Chromium added isolated 320–430 px reconnection and draft-state evidence. The legacy tool test uses the v1.3.2 state schema with no physical free-space attribution. Native installer captures, real media and volumes, OS screen reading, monitor transitions, phone/LAN and the isolated soak keep their existing acceptance status. [Stage 6B report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6B-UI-UX-REPORT.md)

## Stage 7A evidence and remaining release acceptance

The verdict is **MANUAL QUALIFICATION REQUIRED** for Windows x64 Release `1.4.0-dev.1`, source `2b7c8fda72e436ca31009f6c87e0b13787dd245c`, ZIP SHA-256 `792ea8e87f4453ab869bc0c15e4fc1932c0c273cd920b3c77262b0ff4f0ee2fe`. The table records the latest execution status of the Stage 7 scenarios. P and H are the physical Windows 11 build 26300 isolated-desktop or headless lanes described in the report. [Detailed evidence](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A-QUALIFICATION-REPORT.md) · [Manual QA](MODERNTUBEDOWNLOADER-1.4.0-MANUAL-QA.md)

| Status | Scenario | Environment, method and evidence | Remaining acceptance |
| --- | --- | --- | --- |
| PASS | Exact-source CI and private package | Hosted Debug 1,818, Release 1,818, JS 97, package validation. P built and hashed 823 files. | Recheck when selecting the public release revision and runtime patch. |
| PASS | Packaged runtime and loopback | P observed packaged CoreCLR and hostpolicy in GUI, NativeHost, updater and presentation plus ASP.NET Core HTTP 200. | Separate clean-OS requirements below. |
| MANUAL REQUIRED | Clean Windows and processor support | Microsoft compatibility reviewed. P has several installed runtimes and a filtered administrator token. | None/only .NET 10/only .NET 11, non-admin, offline, supported reference OS, 17763, historical 22631, v2-only and optional Windows App Runtime. |
| PASS | Archived installs and private next update | P used verified v1.2.1, 1.3.0, 1.3.1, 1.3.2 and dev.1 workers. Five commits and real process restarts. All 823 candidate paths matched after each stable upgrade. | Complete migrated user journeys separately. |
| PARTIAL | Startup choices, migration semantics and rollback | P/H worker fault/terminal scenarios, fixture bytes and semantic settings, version/policy tests, #4 second-check, eight native installer captures. | Real archived user journeys, interactive choices, disk-full, interrupted replacement, all installer states and visible restart. |
| BLOCKED | Original intermittent access denial | #23 original trigger and lock owner remain unknown. Controlled recovery evidence retained. | Preserve source incident evidence if it recurs. |
| PASS | Short controlled VOD, LIVE and FFmpeg | P completed owned HLS VOD and LIVE with real tools, including a verified Partial and a completed two-part retry after downloader termination. H completed transport/postprocessing. | Provider-specific media and sustained workloads have separate rows. |
| MANUAL REQUIRED | Provider media, tool integration and long LIVE | P/H own-source and upstream-tool evidence. | Source-authorized VOD, playlist and Shorts, actual network drop/retry, long LIVE/FFmpeg and native Settings tool update with active downloads. |
| PASS | Genuine package retention | H real managed versions and FFmpeg/FFprobe leases, lock then retry, unknown/prior/custom preservation. | Physical user disk reclaim remains unmeasured. |
| PARTIAL | Organizer, Batch, History, queue, presets and schedules | H real same-volume Organizer media and separate-process reconciliation after interrupted write, plus focused durable store tests. P restarted migrated fixture. | Native and cross-volume flows, actual source acceptance, scheduling/DST, synchronized recovery and full Batch user journeys. |
| PARTIAL | Startup and History performance | P 40 startup observations, H 0/1k/10k/50k/100k both shells and resources. | Native first visible window, native search/filter and input latency, evaluate 100k Modern search. |
| MANUAL REQUIRED | 60-minute native soak | Historical November 27 run remains FAIL at 1,914.26 s, interrupted by the user. | Complete 3,600 continuous seconds in a dedicated Windows session. Keep historic memory case open. |
| PARTIAL | Native UI, localization and Diagnostics Center | P native installer captures, H 16-catalog contracts, scoped exports/redaction and actual TRACE from Organizer. | Both shells with physical DPI/screens, keyboard/IME/UIA/screen reader, minimize, lock/sleep, context routes and repeated logging cost. |
| PARTIAL | Web Remote | P packaged loopback, H Chromium 320–430 px browser contracts. | Physical phone on private LAN, actual pairing/revocation/VOD/LIVE, network drop and retained draft. |
| DEFERRED | Auto-hide taskbar issue | The newer report is open within #8. The earlier framework #534 for the pinned taskbar is closed. | Owner decision. Qualify independent window commands and DPI. |

## Stage 7A.4 delta

The Stage 7A ZIP and its evidence remain tied to the original hash. The subsequent History change needs its own stable-metadata package before native release acceptance. The verdict remains **MANUAL QUALIFICATION REQUIRED**. [Stage 7A.4 report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A4-REPORT.md)

| Status | Newly investigated scope | Remaining boundary |
| --- | --- | --- |
| PASS | History worker and TestHost methodology. Release checks covered locale-aware matches, ordering, cancelled requests, 1k/10k/50k/100k, both shells and repeated 100k queries. | Retain original wall measurements as historical. Review actual shared-CPU cost and first result in a dedicated active session. |
| MANUAL REQUIRED | Powered-off Windows 11 24H2 lab VM inspected read-only. | Obtain approval for a separate full clone and verify guest account, runtime, update level and CPU. Execute the clean, offline and native lanes there. |
| MANUAL REQUIRED | Isolated 60-minute UI, long real LIVE/FFmpeg, two-volume operations, native rollback/restart and physical phone/accessibility. | Use the remaining steps in the report and existing manual QA. |
| NOT EXECUTED | Final stable-metadata 1.4.0 package. | Promote version and bundled release notes after review. Qualify exact package hash, stable update selection and restart, user workflow and native acceptance. |

## Final release decision

The owner accepted the documented environmental risks on December 6, 2026 and ended the Stage 7A.5 test cycle. This leaves its FAIL, PARTIAL and MANUAL REQUIRED evidence intact. [Final readiness report](MODERNTUBEDOWNLOADER-1.4.0-FINAL-RELEASE-READINESS-REPORT.md)

- [ ] Confirm standard GitHub CI on the exact PR #77 head before integration into development.
- [ ] Verify the integrated development tree and exact-head checks in PR #21.
- [ ] Obtain explicit owner approval for the master merge, signed-off version tag and publication.
- [ ] Verify GitHub CI on the merged master revision and use that revision for the annotated release tag.
- [ ] After publication, verify the release contents, ZIP and SHA-256, update feed and #20 disposition.

## Stage 7A.5 stable candidate

The private 1.4.0 ZIP is tied to `74c61e71e59e61ec56416febe9d7395311d2f2bd` and SHA-256 `cfebd8b6c29ff98386c15d024f606c2e1dded44d2d889a12c91055de38f75e6f`. Record any additional physical or provider evidence against this exact archive. [Stage 7A.5 report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A5-FINAL-QUALIFICATION-REPORT.md)

| Status | Gate | Witness or outstanding condition |
| --- | --- | --- |
| PASS | History correction and integration | Four native Classic and Modern searches at 50k and 100k on the exact PR #76 ZIP, active synthetic transfers at 100k, and both exact-head checks. |
| PASS | Standard package and exact-source CI | Debug and Release 1,826 each, JavaScript 97, 823 archive entries, verified GUI, Updater, NativeHost and Authentication version metadata. |
| PASS | Self-contained runtime and offline | Windows 11 24H2 guest with global .NET 8, 9 and 10 only. Local .NET 11 runtime modules, authenticated-mode loopback and startup while the guest network adapter was disconnected. |
| PASS | Stable updater and rollback | Both older versions committed and restarted 1.4.0. Stable 1.4.0 staged and installed the private synthetic next version. Current-version suppression, checksum, metadata and post-replacement rollback recorded. |
| PASS | Native workflows | History search control, Batch-to-queue completion, read-only Organizer preview and five Diagnostics Center tabs in the guest. |
| PASS | Bundled What's New and Polish acknowledgement | The Polish native flow passed on an idle migrated copy. The exact packaged GUI DLL returned matching English content for `ja-JP`. Native Japanese presentation remains MANUAL REQUIRED. |
| MANUAL REQUIRED | Continuous 60-minute UI | Keep the VM attempt as FAIL. Independent guest measurements exceeded the existing clock-continuity threshold even with the application closed. Repeat in a clock-stable dedicated session. |
| MANUAL REQUIRED | Sustained LIVE and FFmpeg | The initial run stopped before Recording. The retry ended during tool preflight when the guest hit bug check `0xA` and reset. The existing short real-tool evidence applies to its earlier package. |
| MANUAL REQUIRED | Windows and physical-device matrix | Clean Windows and non-administrator account, physical DPI/IME/screen reader, cross-volume Organizer recovery, physical phone and authorized provider workflows. |

The original interrupted Stage 3 run remains FAIL. The earlier Batch reconciliation evidence and the open or deferred issues are retained in the report. Release approval is still required. [Manual QA](MODERNTUBEDOWNLOADER-1.4.0-MANUAL-QA.md)

## Disposition of pending acceptance

The owner accepted deferral of the outstanding environment and regression cases. Earlier FAIL, PARTIAL and MANUAL REQUIRED records remain the evidence for their respective trials. Close #20 and milestone 1.4.0 after the official package and release feed pass public verification. The open follow-ups have no assigned milestone. [Native and physical QA #78](https://github.com/ProGraMajster/ModernTubeDownloader/issues/78) · [Isolated regressions #79](https://github.com/ProGraMajster/ModernTubeDownloader/issues/79) · [Milestone 1.4.0](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1)
