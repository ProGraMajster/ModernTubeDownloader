# ModernTubeDownloader 1.4.0 — audyt UI/UX do etapu 6B

Zadania wynikają z makiety tabeli dostarczonej przez właściciela projektu oraz ze zrzutów testowych etapu 4 i 5. Zrzuty przedstawiają próbki syntetyczne renderowane na stanowisku testowym. W etapie 6A pozostawiono kompozycję natywnych ekranów do osobnej realizacji i kwalifikacji. [Bieżące dzienniki](diagnostics-center/logs.png) · [Wydajność](diagnostics-center/performance.png) · [Odzyskiwanie Batch](batch-recovery/modern-dark.png)

## Stage 6B review

| View | Qualified in headless testing | Remaining acceptance |
| --- | --- | --- |
| Diagnostics and Batch recovery | Bounded tables, labelled events and session facts, real chart samples, filtered follow, correlated evidence, safe export and session actions | Screen-reader semantics, physical DPI and real recovery outcomes |
| Queue, named presets and History | Labelled selection scopes, separate queue columns, saved preset versus effective preview, candidate and identity evidence | Native task-specific settings and relink in a restarted process |
| Command palette | Keyboard selection, alternate shortcut, Settings search and focus restoration in both shells | Native IME and focus interaction |
| Organizer and tools | Fixed Batch preparation action, scoped handoff and a guarded manual folder review for unproven legacy packages | Native offline drives, approved tools and file integrity on deployment |
| Startup and remote | Installed and update versions, fixed action footer and native installer count formatting. Chromium layout at 320–430 px and synthetic reconnection | Native installer captures, real restart, device and LAN acceptance |

The prior criteria below remain as the baseline audit. The report links the before-and-after captures, targeted test coverage and the exact CI checks. The auto-hidden taskbar incident under #8 was observed on stable v1.3.2 and is deferred. [Stage 6B report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6B-UI-UX-REPORT.md)

## Centrum diagnostyczne

| Priorytet | Obserwacja | Kryterium odbioru 6B |
| --- | --- | --- |
| P1 | Wiersze dziennika łączą czas, poziom i techniczny kod w jeden ciąg. | Gęsta tabela jak na przekazanej makiecie z nagłówkami **Czas**, **Poziom**, **Moduł**, **Zdarzenie**. Selekcja widoczna przy aktywnym i nieaktywnym fokusie. Przewijanie i paginacja zachowują 40 wierszy i pozycję. Klawiatura i UIA rozpoznają nagłówki, wiersz oraz status. |
| P1 | Podstawowe i zaawansowane filtry zajmują kilka pełnych rzędów. | Pierwszy rząd zawiera wyszukiwanie i poziom. Moduł i opcje zaawansowane są dostępne bez zmiany widoku. Wąskie okno zwija rząd bez obcięcia etykiet. Pokaż aktywne filtry i łatwą akcję czyszczenia. Pozostaw odświeżanie ręczne i tryb śledzenia respektujący wybór wiersza. |
| P1 | Kilka zagnieżdżonych pasków przewijania i surowy tekst szczegółów utrudniają skanowanie. | Przy standardowym rozmiarze główny scroll należy do tabeli. Panel szczegółów ma nazwę i poziom oraz wyrównane pola czasu, modułu, zdarzenia, wyniku i ID. Długi tekst może się rozwinąć. Akcja kopiowania używa kanonicznej, redagowanej treści zdarzenia. |
| P1 | Kolor stanu i typografia poziomów słabo odróżniają błędy od informacji. | Poziom ma widoczną nazwę i spójny kolor z kontrastem w obu motywach. Ikona jest wsparciem dla tekstu i ma sensowną nazwę dostępności. Wysokość wiersza pozostawia czytelny tekst przy 80–200% i fizycznym DPI. |
| P1 | Status monitora i utraty danych rozproszono między widoki. | Pokaż stany wyłączony, oczekiwanie, aktywny pomiar, czasowo wstrzymany i ostatnia odpowiedź. Pokrycie odczytu rozróżnia pominięcia loggera, uszkodzony lub niepełny rekord oraz niedostępny plik. Zerowy pomiar i brak próbki mają różne znaczenie. |
| P2 | Karty summary zajmują przestrzeń kosztem wykresu. | Kompaktowe wartości CPU, private bytes, heap i odpowiedzi UI. Wąski układ przechodzi w jedną kolumnę z czytelną typografią. |
| P2 | Oś czasu i seria wykresu słabo opisują zakres oraz przerwy w próbkach. | Czytelne skale czasu i jednostki, legenda odpowiada kolorom, podpowiedź wskazuje czas i dokładną wartość. Przerwy nie tworzą wymyślonych punktów. Próbki i historia mieszczą się w istniejących buforach. |
| P2 | Współbieżne etapy i dwie różne role zdarzenia Plan mogą wyglądać jak dwukrotna operacja. | Pokaż jeden wynik całej operacji, osobno mierzone etapy i operacje potomne. Zaznacz zakres i brak zakończenia. Rozróżnij obecne w logach zdarzenia Plan od terminala usługi. Przy aktualizacjach oddziel instalację, rollback i restart. |

## Odzyskiwanie Batch

| Priorytet | Obserwacja | Kryterium odbioru 6B |
| --- | --- | --- |
| P1 | Jeden duży obszar tekstowy i kontrolka z GUID mieszają status użytkownika z kodem. | Krótka karta każdej sesji z nazwą, typem problemu, liczbami dostępnych i niejednoznacznych pozycji oraz możliwą bezpieczną akcją. W szczegółach rozwijanych pokaż pełny identyfikator, schemat i kod. Krótki identyfikator jest jednoznaczny na liście, a pełny można skopiować. |
| P1 | Różnica pomiędzy odzyskaniem a eksportem czytelnych wierszy wymaga przeczytania technicznego opisu. | Nazwy i komunikaty mówią, co pozostanie zapisane i jaki rezultat wybrano. Weryfikuj stan częściowy, brak uprawnień, dostępny podgląd, potwierdzony odzysk i odrzucony eksport. Bramka instalacji startowej respektuje nieznany stan. |
| P2 | Brakuje hierarchii między wybraną sesją, wynikiem i opisem technicznym. | Wyróżniona akcja z kryterium dostępności, podsumowanie przed szczegółami, czytelny fokus i scroll dla długich komunikatów. Błędne dane i ponawianie nie tworzą nieograniczonych kontrolek lub zmian w oryginale. |

## Wspólne widoki

- Zweryfikować zestawienia kolorów, kontrast, fokus, ikony, odstępy, wyrównanie i rozmiary stref kliknięcia względem stylu Modern Dashboard. Użyć tych samych ról i etykiet w Classic.
- Sprawdzić stan CheckBox, przyciski niedostępne i akcenty w Ustawieniach. Tab i Shift+Tab przechodzą w logicznej kolejności także po zmianie kategorii i języka. Zmiana wyglądu ma respektować istniejące ustawienia użytkownika.
- Sprawdzić scroll wewnętrzny i nadrzędny, długie tłumaczenia, CJK, elipsy i możliwość odczytu pełnej treści. Przeprowadzić porównanie jasnego i ciemnego motywu oraz skali 80, 100, 150 i 200%.
- Każde zadanie najpierw sprawdzić w ModernFormsTestHost. Wydzielona kwalifikacja natywna ma potwierdzić Screen Reader/UIA, fokus, 100% i 225% DPI, przeniesienie na drugi ekran, wąskie okno i oba tryby. Mobilny Web Remote wymaga osobnego sprawdzenia małych szerokości i przerw łączności. [Zasady testów](../AUTOMATION_TESTING.md)

## Named presets

Both TestHost captures show a single settings column containing identity, output preferences, metadata and advanced overrides. The preset-level destination carries the Batch-specific Polish label “Folder docelowy tej listy”. Several fields repeat “Użyj ustawień domyślnych”, while the explicit thumbnail setting uses the same visual treatment. Save and Apply share equal emphasis in the fixed footer. [Classic](stage-6a2/named-presets-classic.png) · [Modern](stage-6a2/named-presets-modern.png)

- Group identity, media, destination, metadata and advanced settings in clear sections. Use a preset-specific destination label with the same meaning in VOD, playlist and Batch.
- Show inherited global, explicit preset and per-job values clearly. In the effective-settings preview show the final value and its source. Check long paths, multiple destinations and longer locales.
- Keep Save, Apply and Close reachable while scrolling. Give the relevant action priority and state whether it saves the preset definition or applies the reviewed settings to the current job set.

## Queue actions

The captures show three unlabeled selectors and one text row combining title, status and priority. Pagination, selection and clearing share a full-width button group. The visible counters show selection, results and page. [Classic](stage-6a2/queue-batch-classic.png) · [Modern](stage-6a2/queue-batch-modern.png)

- Label the filter, operation and operation value separately. Use readable title, status and priority columns with a visible priority label and an accessible name.
- Group pagination and selection in a compact toolbar. Make selection of the current page and all filtered results distinct in text, focus order and the confirmation review.
- Show selected, eligible and skipped counts for the active operation. Keep the existing guarded preview and revalidation when the selection or queue changes.

The VOD schedule editor uses a fixed date/time input format and shows the local zone. Check the original offset on the queue card after changing zones, plus keyboard focus, date entry and offset choice with larger fonts and longer localized strings.


## Media verification

The verification dialog presents the probe status separately from the transfer status. Check localized wrapping of result reasons, focus restoration to the History row or queue card, and the optional automatic-verification setting at increased text scale. [Stage 6A.2 report](MODERNTUBEDOWNLOADER-1.4.0-STAGE-6A2-REPORT.md#b--history-and-media-reliability)

The History location audit keeps the recorded-path status visible alongside possible matches. Review keyboard navigation of scope and result pages, the folder picker, and long filenames in the candidate details. Show the identity evidence and confirmation in the same workflow when relinking is available.

The command palette uses window-scoped key bindings. Stage 6B should review result hierarchy, aliases in longer languages and the shortcut picker. Stage 7 should confirm that native IME composition, keyboard navigation and focus restoration cooperate with both shells.

Review Web Remote priority controls, preset inheritance and LIVE filters on a narrow phone. Check that polling keeps the focused priority editor usable while preserving transfer progress and the add form.

Review the failed VOD summary, operation scope visibility and export confirmation in both shells. Check long translated failure reasons, keyboard focus from the queue card and returning to the Operations tab from Logs and Export.

Verify that all three startup update actions remain reachable in longer languages and at 200% text scale. Check keyboard focus, the current and offered version labels, closure during the offer, and the disabled install explanation when work blocks startup admission.
