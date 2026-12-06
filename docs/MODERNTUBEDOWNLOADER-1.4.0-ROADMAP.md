# ModernTubeDownloader 1.4.0 — roadmapa

Punktem odniesienia jest stabilny [v1.3.2](https://github.com/ProGraMajster/ModernTubeDownloader/releases/tag/v1.3.2). Gałąź integracyjna przejęła oba hotfixy w [PR #33](https://github.com/ProGraMajster/ModernTubeDownloader/pull/33). Stan kolejnych zmian i kryteria wydania śledzi [milestone 1.4.0](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1).

| Priorytet | Etap | Zależności | Kryteria akceptacji |
| --- | --- | --- | --- |
| P0 | Integracja i technologia | [#8](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8), [#5](https://github.com/ProGraMajster/ModernTubeDownloader/issues/5), [PR #21](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21), [PR #34](https://github.com/ProGraMajster/ModernTubeDownloader/pull/34), [PR #35](https://github.com/ProGraMajster/ModernTubeDownloader/pull/35) | Jedna baza z hotfixami, dokładna wersja NuGet, kompilacja SDK 11 i C# 15, sprawdzony Windows x64 self-contained oraz migracja starego pakietu na izolowanym profilu. Potwierdzić zgodność obu trybów okien i repro #534 oraz #549. |
| P0 | Wydajność i pamięć | [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9), stabilna baza technologiczna | Powtarzalne pomiary dużych profili i długiej sesji w obu interfejsach. Każda optymalizacja ma porównywalny pomiar przed i po oraz test zachowania danych i interakcji. |
| P1 | Następne etapy startu i instalacji | [#22](https://github.com/ProGraMajster/ModernTubeDownloader/issues/22), [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23), [#4](https://github.com/ProGraMajster/ModernTubeDownloader/issues/4) | Widoczny stan uruchomienia i pomiar pobierania. Po wyjściu GUI niezależny widok pokazuje mierzalny postęp instalacji i stan transakcji. Testy awarii pliku, skasowanego/wadliwego statusu, restartu, przerwanego rollbacku i bezpiecznego wyboru kontynuacji. |
| P1 | Odzyskiwanie Batch | [#28](https://github.com/ProGraMajster/ModernTubeDownloader/issues/28), [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9) | Oryginalne bajty zachowane, zdrowe sąsiednie sesje dostępne, stary i przerwany zapis rozpoznany. Wznawiać wyłącznie sesję o ustalonym pochodzeniu. Błędy metadanych pozostają przeszkodą dla automatycznej instalacji przy starcie. |
| P1/P2 | Diagnostics Center | [#32](https://github.com/ProGraMajster/ModernTubeDownloader/issues/32), [#16](https://github.com/ProGraMajster/ModernTubeDownloader/issues/16), [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23) | Czytnik stronicowany, filtry poziomu/modułu/OperationId, wyszukiwanie, oś współbieżnych zdarzeń i podsumowania błędów. Próbki CPU, pamięci i opóźnień Dispatchera, liczniki utraconych wpisów i stan zapisu. Eksport tylko wskazanego zakresu po akcji użytkownika. |
| P2 | Spójność interfejsów | [#8](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8), [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9), [#18](https://github.com/ProGraMajster/ModernTubeDownloader/issues/18) | Klawiatura, kontrast, ustawienia i ich wyszukiwarka w 16 językach, przewijanie, widoczność fokusu, stabilne aktualizacje tła i brak migotania. DPI 100% i 225%, zmiana ekranu, maksymalizacja, Snap, przywracanie, pasek zadań i zamknięcie w Classic i Modern. |
| P0 | Kwalifikacja wydania | [#20](https://github.com/ProGraMajster/ModernTubeDownloader/issues/20), [#18](https://github.com/ProGraMajster/ModernTubeDownloader/issues/18), poprzednie etapy | Pełne Debug, Release i JavaScript, komplet manifestów, native smoke, spójność logów, migracje ze stabilnych 1.3.x oraz sprawdzony rollback i restart. Oddzielne potwierdzenie minimalnego systemu i CPU. |

## Wydajność

Aplikacja ma paginację Historii i kolejki, odwoływalne filtrowanie Historii poza wątkiem UI, ponowne użycie kart i ograniczony cache zdekodowanych miniatur. Koszt odczytu JSON i indeksowania danych przy starcie, czas zwalniania zasobów po zmianie widoku oraz długie plateau pamięci nadal wymagają pomiaru. Zgłoszenie o 20–30 s i 7,5 GB jest punktem dla reprodukcji, a nie wynikiem pomiaru obecnego kodu. [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9)

W etapie 3 macierz obejmuje także 100 000 rekordów, duplikaty, długie metadane, playlisty, sesje Batch, brakujące pliki i niepoprawne ścieżki. Porównywać oba tryby na tym samym sprzęcie i profilu syntetycznym, z kolejką pasywną oraz osobną próbą z aktywnymi zadaniami. Śledzić odczyt i deserializację, pierwsze otwarcie Historii, kolejne strony, filtrowanie, alokacje, pamięć zarządzaną i natywną, uchwyty i opóźnienia UI. Utrzymać limit 40 kart Historii na stronę oraz budżet cache. Ewentualną zmianę magazynu danych lub mechanizmu paginacji oprzeć na osobnym porównaniu.

Etap 3B porównuje 1 000–100 000 syntetycznych rekordów w kontrolkach Classic i Modern uruchomionych przez backend headless. Oddzielna próba obejmuje 10 000 oczekujących zadań, trzy aktywne lokalne transfery i uwierzytelniony Web Remote na loopbacku. Każdy tryb przeszedł 100 powrotów Historia → Pobrania → Historia. [PR #39](https://github.com/ProGraMajster/ModernTubeDownloader/pull/39)

Przed wydaniem wykonać nieprzerwane 60 minut w oddzielnej interaktywnej sesji Windows, przeznaczonej dla kwalifikacji. Zakres obejmuje nawigację, zmianę Classic/Modern i motywu, Organizator, Batch, przewijanie i DPI, okresy bezczynności oraz pomiar pierwszego okna i odpowiedzi natywnego UIA. Próba z 27 listopada zakończyła się po celowym przerwaniu przez użytkownika. Jej surowy FAIL i częściowy przebieg pamięci pozostają dowodem pomiarowym. [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9) · [#20](https://github.com/ProGraMajster/ModernTubeDownloader/issues/20)

## Start i aktualizacje

Etap 2 wprowadza wersję rozwojową 1.4.0-dev.1, wczesne okno startowe i odczyt profilu poza wątkiem UI. Opcja sprawdzania przy każdym normalnym uruchomieniu zachowuje dotychczasową politykę jako domyślną. Lekki, niezależny widok instalatora odbiera stany od procesu wykonującego transakcję. Testy kwalifikacyjne obejmują utratę obserwatora, awarię procesu roboczego, wynik restartu oraz Windows bez globalnego .NET. #22 wymaga zamknięcia pozostałych scenariuszy akceptacyjnych. [#22](https://github.com/ProGraMajster/ModernTubeDownloader/issues/22)

Sprawdzić uczciwy ETA, kopiowanie wolnego dysku, błędną sumę, brak miejsca, odmowę dostępu, porzucony proces i wynik restartu. Obecne pobieranie zapisuje plik tymczasowy od początku. Wznowienie wymagałoby potwierdzenia aktualnego obiektu i kontynuacji walidacji całego SHA-256. Ocenić korzyść przed zmianą protokołu. #23 zachowuje własną analizę przyczyny odmowy zapisu. [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23)

### Pozostała kwalifikacja etapu 2

- Czysty Windows bez zainstalowanego globalnego .NET oraz Windows z samym .NET 10.
- Minimalny obsługiwany Windows oraz Windows 11 build 22631.
- Procesor x86-64-v2 bez obsługi v3 i konto spoza grupy administratorów.
- Pełna macierz zachowania paska zadań oraz DPI w Classic i Modern, również przy zmianie monitora.
- Ustalenie przyczyny odmowy zapisu zgłoszonej w #23. Test zgodności wersji paczki kwalifikuje osobny etap walidacji przed transakcją. [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23)

## Batch i diagnostyka

Etap 4 dodaje wspólny obszar odzyskiwania w Classic i Modern Dashboard. Skan rozróżnia sesje poprawne, przerwane, niejednoznaczne i częściowo odzyskiwalne. Naprawa w pełni zapisanego rekordu zachowuje zweryfikowaną kopię. Niepełne rekordy pozostają w oryginale, a czytelne dane można wyeksportować. Trwały zamiar przekazania i identyfikator zadania pozwalają uzgodnić kolejkę i Historię bez powtórzenia wcześniejszego pobrania. Kwalifikację natywną prowadzić w osobnej sesji Windows zgodnie z zasadami testowania. [Raport etapu 4](MODERNTUBEDOWNLOADER-1.4.0-STAGE-4-BATCH-RECOVERY-REPORT.md) · [Zasady testowania](../AUTOMATION_TESTING.md) · [#28](https://github.com/ProGraMajster/ModernTubeDownloader/issues/28)

Etap 5 dodaje wspólne Centrum diagnostyczne w Classic i Modern Dashboard. Obejmuje odczyt strumieniowy i filtrowanie JSON Lines, oś operacji i prób aktualizacji, grupowanie błędów, opcjonalne sondy Dispatchera, wykresy z ograniczoną historią i filtrowany eksport. Pomiary obejmują do miliona zdarzeń, narzut sześciu ustawień oraz rzeczywiste zdarzenie TRACE. W końcowej kwalifikacji pozostają zakresy natywne, długa sesja i przyczyna błędu instalatora. [Raport etapu 5](MODERNTUBEDOWNLOADER-1.4.0-STAGE-5-DIAGNOSTICS-CENTER-REPORT.md) · [#32](https://github.com/ProGraMajster/ModernTubeDownloader/issues/32) · [#9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9) · [#23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23)

## Etap 6A, etap 6B i kwalifikacja

Etap 6A obejmuje audyt wszystkich 25 przypisań milestone, kontrolę dwuprocesowego aktualizatora i próbkę eksportu z kodu Release na załączonym runtime. Śledzenie dzienników ogranicza odczyt przy braku zmian i niepasujących dopiskach. Web Remote stronicuje kolejkę i pozwala szukać po tytule oraz statusie. [Raport etapu 6A](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A-REPORT.md) · [Audyt milestone](MODERNTUBEDOWNLOADER-1.4.0-ISSUES-AUDIT.md) · [Robocze zmiany](development/1.4.0-working-changes.md)

Etap 6B ma osobne kryteria odbioru dla tabeli i szczegółów logów, wykresów, odzyskiwania Batch oraz dostępności. Stage 7 obejmuje czysty Windows, fizyczne DPI, godzinny test w odrębnej sesji, migracje i aktualizator, realne narzędzia i media oraz finalny pomiar. #9, #20, #23, #28 i #32 pozostają otwarte. [Zakres UI/UX](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) · [Checklista Stage 7](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)

## Kolejność

1. Zakończyć integrację technologii oraz pomiary kwalifikujące nowy runtime.
2. Dokończyć ścieżkę instalatora i równolegle zebrać profil wydajnościowy bazowych operacji. Na tej podstawie ograniczyć koszt startu i widoków.
3. Domknąć Batch i Diagnostics Center na tym samym kontrakcie diagnostycznym. Wykonać regresje UI obu interfejsów i przegląd lokalizacji.
4. Uporządkować decyzje produktowe dla [#10](https://github.com/ProGraMajster/ModernTubeDownloader/issues/10), [#11](https://github.com/ProGraMajster/ModernTubeDownloader/issues/11), [#12](https://github.com/ProGraMajster/ModernTubeDownloader/issues/12), [#13](https://github.com/ProGraMajster/ModernTubeDownloader/issues/13), [#14](https://github.com/ProGraMajster/ModernTubeDownloader/issues/14), [#15](https://github.com/ProGraMajster/ModernTubeDownloader/issues/15) i [#17](https://github.com/ProGraMajster/ModernTubeDownloader/issues/17). Ewaluacja nowych API Process jest osobną pracą [#6](https://github.com/ProGraMajster/ModernTubeDownloader/issues/6). Monitor playlist pozostaje przyszłym zakresem [#19](https://github.com/ProGraMajster/ModernTubeDownloader/issues/19).
5. Wykonać przekrojową kwalifikację [#20](https://github.com/ProGraMajster/ModernTubeDownloader/issues/20) z archiwami, testami na minimalnym Windows, przeglądem migracji i decyzją wydawniczą.

## Stage 6A.2

Queue priority, bulk actions, named presets, VOD schedules, History location audit, FFprobe, the command palette, Web Remote, Process stream disposal, failed VOD diagnostics and foreground startup choices are on the development branch. The report records each integration revision and the remaining acceptance criteria. [Implementation report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A2-REPORT.md)

At the end of Stage 6A.2, verified relinking and duplicate guidance, additional failure sources, process output retention and optional Web Remote readiness were still open.

## Stage 6A.3

Stage 6A.3 adds recoverable History relinking, bounded duplicate guidance, contextual diagnostics, bounded process output and disabled-by-default Web Remote readiness. Focused automation exercises the two-store interruption, high-volume process output, mobile reconnect and FFprobe access recovery. [Implementation report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A3-REPORT.md)

Stage 6B retains the visual and interaction acceptance work for Diagnostics Center, Batch recovery, named presets and queue actions. Stage 7 retains the clean Windows matrix, physical DPI and accessibility, actual phone/LAN reconnect, an isolated native soak, real LIVE/FFmpeg/media, and updater/restart qualification. The original Stage 3 soak remains incomplete following the user's deliberate interruption. The unresolved intermittent installer access denial remains open under #23. [UI/UX audit](MODERNTUBEDOWNLOADER-1.4.0-UI-UX-AUDIT.md) · [Release checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)

## Stage 6A.4

The production feedback work covers verified tool retention, Organizer destination revalidation, reviewed cross-page moves and scoped missing-media preparation in Batch Import. The report links the four issues, implementation PRs and isolated results. Unknown legacy tool ownership, native accessibility, isolated offline volumes and real media/provider qualification remain recorded. [Production feedback report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A4-PRODUCTION-FEEDBACK-REPORT.md)

The automatic taskbar hiding problem was reported again on stable v1.3.2. The existing native window qualification under #8 retains this open limitation. [Observation](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8#issuecomment-7391190285)

## Stage 6B

The development scope for 1.4.0 is frozen. Stage 6B covers Diagnostics and Batch recovery, queue and named presets, History and the command palette, Organizer and managed tools, and startup and mobile Web Remote. The report records tested layouts, legacy tool limits and exact CI. Final native accessibility, isolated-device and package qualification remain in Stage 7. The original taskbar #8 and updater #23 findings remain open. [Stage 6B report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6B-UI-UX-REPORT.md) · [Release checklist](MODERNTUBEDOWNLOADER-1.4.0-RELEASE-QUALIFICATION-CHECKLIST.md)

## Stage 7A

The private Release package passed four archived upgrades and one private next-version transaction, packaged CoreCLR and hostpolicy checks, short controlled real-tool VOD/LIVE, service-level tool retention and same-volume Organizer recovery. The result is **MANUAL QUALIFICATION REQUIRED** pending the clean Windows matrix, physical native and LAN checks, real provider coverage and isolated sustained workload. The November 27 soak retains its original FAIL and partial measurements. The integration PR remains draft. [Stage 7A report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A-QUALIFICATION-REPORT.md) · [Manual QA](MODERNTUBEDOWNLOADER-1.4.0-MANUAL-QA.md)

## Stage 7A.4

The History probe now tracks elapsed time and separates the real text search cost from the TestHost timer artifact. Bounded worker comparisons shorten large unscoped queries while preserving the original locale, order and cancellation behavior. Native acceptance remains on the release path. The Windows 11 24H2 VirtualBox machine was audited powered off. Dedicated guest qualification, physical device acceptance and the exact stable-metadata package precede Stage 7B review. [Stage 7A.4 report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A4-REPORT.md)

## Final functional audit and release preparation

The final audit found the agreed 1.4.0 scope implemented. The owner ended the qualification cycle and accepted the documented environment and device risks. The historical UI and LIVE results retain their original status. PR #77 integrates the stable candidate and publication materials into development. PR #21 is the final review against master. Track the open acceptance criteria in the 1.4.0 milestone. The remaining release work is standard CI, owner approval and publication from the approved master revision. [Final readiness report](MODERNTUBEDOWNLOADER-1.4.0-FINAL-RELEASE-READINESS-REPORT.md) · [PR #21](https://github.com/ProGraMajster/ModernTubeDownloader/pull/21)

## Stage 7A.5

PR #76 merged into the development branch after four successful Classic and Modern History trials at 50k and 100k in VirtualBox and two successful CI runs. The stable Windows x64 candidate from `74c61e7` passed standard packaging and exact-source CI. The guest verified the local .NET components, offline startup, three update and restart transactions, post-replacement rollback and the reviewed native workflow. The 60-minute native UI and sustained LIVE/FFmpeg gates require a stable dedicated Windows session. Keep Stage 7B at release review pending the remaining manual acceptance and owner approval. [Stage 7A.5 report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-7A5-FINAL-QUALIFICATION-REPORT.md) · [Draft PR #77](https://github.com/ProGraMajster/ModernTubeDownloader/pull/77)

## Post-release qualification tracking

The 1.4.0 implementation scope is complete. Environment and device qualification and the remaining isolated regression cases have open follow-ups. The taskbar, historical memory and updater journal issues keep their existing histories outside the release milestone. Scope and target versions for future development remain open. [Native and physical QA #78](https://github.com/ProGraMajster/ModernTubeDownloader/issues/78) · [Isolated regressions #79](https://github.com/ProGraMajster/ModernTubeDownloader/issues/79) · [Taskbar #8](https://github.com/ProGraMajster/ModernTubeDownloader/issues/8) · [Performance follow-up #9](https://github.com/ProGraMajster/ModernTubeDownloader/issues/9) · [Updater #23](https://github.com/ProGraMajster/ModernTubeDownloader/issues/23)
