# ModernTubeDownloader 1.4.0 — Etap 5. Centrum diagnostyczne

Etap rozwija zgłoszenie [#32](https://github.com/ProGraMajster/ModernTubeDownloader/issues/32). [PR #40](https://github.com/ProGraMajster/ModernTubeDownloader/pull/40) został scalony do gałęzi rozwojowej jako `d174834222c91dc9e616d91af07568185ac076c1` po sprawdzeniu kwalifikowanego `7ac5a5c` oraz obu zielonych przebiegów. Zakres implementacyjny #28 zachowuje oryginalne pliki i możliwość otwierania zdrowych sesji, rozpoznaje przerwany import i zachowuje blokadę aktualizacji. Zgłoszenie pozostało otwarte ze względu na zaległą kwalifikację natywną i brak plików historycznego zgłaszającego. Część dowodowa #16 została włączona do widoku zdarzeń i operacji. #9 i #23 zachowują własne scenariusze diagnostyczne. [Roadmapa](MODERNTUBEDOWNLOADER-1.4.0-ROADMAP.md)

Baza technologiczna to ModernFormsNext 1.12.1, .NET 11, C# 15 oraz Windows x64 self-contained. Wersja aplikacji to 1.4.0-dev.1. Centrum otwiera się z Ustawienia → Diagnostyka. Ten sam widok obsługuje Classic i Modern Dashboard, oba motywy i 16 katalogów językowych.

## Audyt i architektura

`FileAppLogger` zapisuje rekordy z typami poziomów, modułów, etapów i wyników. Pliki v1 mają znane nazwy, limit 25 MiB na segment, retencję do 14 dni i budżet 250 MiB. Zdarzenia mają `ApplicationSessionId`, a ich mechanizm korelacji to `OperationId` i `ParentOperationId`. Osobny instalator używa tego samego kontraktu. Wiadomość swobodna, argumenty procesu i pełne ścieżki nie przechodzą do danych centrum.

`DiagnosticLogReader` obsługuje oba źródła. Otwiera plik z prawami tylko do odczytu i zgodą na równoległy zapis i rotację. Jedna operacja czyta przechwycony prefiks przy użyciu bufora 32 KiB i maksymalnie 8 KiB na rekord. Pliki są uporządkowane według czasu zmiany, rekordy w obrębie segmentu od końca. Gdy znacznik czasowy zdarzenia i kolejność fizycznego zapisu się różnią, chronologię rozstrzyga widok operacji. Wadliwe rekordy, nieobsługiwane wersje, przerwany ostatni wiersz i błędy odczytu są pomijane i raportowane. Odczyt ogranicza stronę do 40 wpisów w interfejsie. Głębokie strony przesuwają się strumieniowo przez pasujące wpisy.

Filtr obejmuje poziom, moduł, datę, identyfikator i nazwę zdarzenia, identyfikator operacji lub sesji, wynik, wyjątek i HRESULT. Wyszukiwanie odbywa się poza wątkiem UI i anuluje poprzednie zapytania. Stronicowanie zamraża czas graniczny. Śledzenie na żywo odświeża pierwszą stronę na życzenie użytkownika, gdy użytkownik jest na początku listy i nie ma wybranego wpisu. Dane szczegółowe pochodzą z kontrolowanych pól rekordu.

`DiagnosticAnalysis` grupuje maksymalnie 128 ostatnio napotkanych operacji lub grup błędów. Łączy etapy po identyfikatorach, a do osi włącza zdarzenia bezpośrednich operacji potomnych. Oś pokazuje do 120 zdarzeń chronologicznie. Paski pokazują maksymalnie sześć ostatnich etapów na wspólnej skali czasu. Wynik całej operacji wynika z jawnego zakończenia. Brak zdarzenia końcowego pozostawia ostatni zaobserwowany stan lub stan nieznany. Czasy równoległych etapów nie są sumowane. Widok aktualizacji prezentuje osobno końcowy stan instalacji i zarejestrowany restart. Zweryfikowane i częściowe odtworzenie po rollbacku wynikają z kodu instalatora. U starszych zapisów część pól pozostaje niedostępna. Statystyki błędów liczą wystąpienia pod wspólnym kodem, a nie unikalne incydenty.

## Próbki i responsywność

| Obszar | Dostępne dane |
| --- | --- |
| Proces | CPU normalizowane przez liczbę procesorów logicznych, zestaw roboczy i jego maksimum, pamięć prywatna i zarządzana, LOH po odpowiednim GC, suma i tempo alokacji, Gen 0/1/2, przyrost czasu pauz GC, wątki, uchwyty i czas działania. |
| Aplikacja | Cache miniaturek i jego budżet, bajty kopii obrazów, liczba aktywnych dekoderów, długości kolejki i Historii. Batch pokazuje ostatnią dostępną klasyfikację inicjalizacji lub skanu. |
| Narzędzia | Własne procesy uruchomione przez istniejący runner, zestaw roboczy, pamięć prywatna i czas CPU. Zgodność PID i czasu uruchomienia zabezpiecza przed ponownym wykorzystaniem PID. Procesy spoza potwierdzonej własności pozostają poza widokiem. |
| Logger | Bieżący poziom, przyjęte zapisy, ostatni błąd, liczba otwartych segmentów i oczekujących rekordów oraz osobne liczniki pominięć normalnych oraz priorytetowych. Obie klasy mogą tracić zdarzenia pod obciążeniem. |
| Środowisko | Wersje aplikacji i frameworka, commit, deklaracja .NET, wersja i źródło runtime, architektura, Windows, CPU, GPU, RAM, monitory, DPI, motyw, uprawnienia, wersje narzędzi, biblioteki, woluminy po roli i rozmiar plików głównych magazynów. Zapytania sprzętowe są wykonywane pojedynczo na instancję usługi. |

Dwa dotychczasowe zastosowania pomiarów procesu korzystają z tego samego kolektora. Aktywny Przegląd i Wydajność odświeżają dane co sekundę. Debug zapisuje je w dzienniku najwyżej co 10 sekund. Bufor ostatnich 900 próbek i 60 agregatów minutowych zapewnia zakres 1, 5, 15 i 60 minut. Serie przerywają linię, gdy brakuje próbek w jej przedziale. Brak wyniku z danego źródła jest oznaczony kreską. Zamknięcie lub zmiana widoku zwalnia jego subskrypcję, odwołuje wyszukiwanie i usuwa kontrolki poprzedniej sekcji.

Monitor Dispatchera jest opcją w ustawieniach diagnostycznych. Zadanie w tle utrzymuje jeden oczekujący callback i korzysta z zegara monotonicznego. Po 2, 5 i 10 sekundach rejestruje alert niezależnie od TRACE. Odpowiedź Dispatchera zamyka incydent i zapisuje czas oraz dostępne informacje o zasobach i identyfikatorach ostatnio obserwowanych operacji. Minimalizacja, blokada sesji, uśpienie, zmiana motywu lub powłoki i zamknięcie resetują obserwację. Skok harmonogramu monitora powyżej czterech sekund przerywa próbę. Żaden pomiar nie powoduje restartu, zmiany fokusu ani zrzutu pamięci.

## Eksport

Akcja ZIP może objąć bieżącą sesję, ostatnią dobę, aktualny filtr lub wszystkie dostępne rekordy. Ten sam czytnik zasila eksport i interfejs. Manifest zawiera wersję schematu, selektor zakresu, liczbę zdarzeń i plików oraz przypadki pominięte. Wartości wpisane na wolnym polu wyszukiwania są wyłączone z manifestu. Pakiet zapisuje wyłącznie ustrukturyzowane zdarzenia i kontrolowane zestawienie aplikacji, środowiska i ustawień. Anulowanie usuwa tworzony plik tymczasowy, a eksport publikuje nowy plik po ukończeniu bez wysyłki przez aplikację. Przykładowa paczka ze źródeł syntetycznych jest w lokalnych artefaktach kwalifikacji.

## Budżet dziennika aktualizatora

Próba aktualizacji paczką 823 plików wykazała wcześniejsze przepełnienie dziennika instalatora przed zapisaniem wyniku. W istniejącym limicie 64 KiB zarezerwowano 24 KiB na etapy inne niż postęp, a licznik postępu plików jest próbkowany co 10% w każdej fazie. Pełny strumień postępu nadal trafia do niezależnego okna instalatora. Wynik zawiera licznik skróconych próbek. W ponowionej próbie aktualizator zapisał 25 178 bajtów i 174 pominięte próbki. Czytnik połączył 56 zdarzeń aplikacji i pomocnika w jedną zakończoną operację z wersją docelową. Instalację przeprowadzono na izolowanej kopii, z jawnie wyłączonym restartem GUI.

## Podglądy wykonane przez ModernFormsTestHost

| Widok | Podgląd |
| --- | --- |
| Przegląd | [Modern, ciemny](diagnostics-center/overview.png) · [Classic, jasny](diagnostics-center/classic-light.png) |
| Wydajność | [CPU, pamięć, GC i responsywność](diagnostics-center/performance.png) |
| Dzienniki zdarzeń | [Strona, filtry i szczegóły](diagnostics-center/logs.png) |
| Operacje | [Oś czasu przykładowej analizy Organizatora](diagnostics-center/operations.png) |
| Błędy | [Grupy wystąpień](diagnostics-center/errors.png) |
| Środowisko | [Wersje i informacje o uruchomieniu](diagnostics-center/environment.png) |
| Aktualizacje | [Próba instalacji i oś etapów](diagnostics-center/updates.png) |
| Eksport | [Zakres paczki diagnostycznej](diagnostics-center/export.png) |

## Kwalifikacja

### Duże dzienniki

| Zdarzenia | Pliki (MiB) | Pierwsza strona (ms) | Następna (ms) | Ostatnia (ms) | Szukanie braku wyniku (ms) | Uzgodnienie osi (ms) | Przy wyszukiwaniu: alokacje / WS / prywatna / sterta (MiB) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1000 | 0,2 | 8,4 | 0,6 | 2,3 | 2,7 | 2,3 | 1,0 / 168,8 / 80,4 / 29,1 |
| 10 000 | 2,4 | 6,8 | 1,2 | 25,1 | 21,4 | 25,2 | 9,7 / 168,5 / 80,0 / 37,1 |
| 100 000 | 24,3 | 7,9 | 0,8 | 288,5 | 260,9 | 244,9 | 96,2 / 170,2 / 81,2 / 40,0 |
| 1 000 000 | 243,2 | 6,2 | 1,0 | 3149,5 | 2530,2 | 2429,0 | 962,3 / 166,1 / 79,3 / 41,0 |

Próba miliona zdarzeń osiągnęła 3296,9 ms łącznego CPU podczas pełnego wyszukiwania. Working set, pamięć prywatna i sterta w tabeli to odczyty po operacji. Podane alokacje są sumą przejściową, a nie wielkością katalogu wyników. Oś agreguje rekordy tej samej operacji. Paginacja i korelacja dużych danych działają w tle.

### Eksport dużych partii

| Eksportowane zdarzenia | Czas / CPU (ms) | Working set / prywatna (MiB) | ZIP (MiB) |
| ---: | ---: | ---: | ---: |
| 1000 | 78,6 / 62,5 | 61,8 / 22,8 | 0,0 |
| 10 000 | 90,4 / 93,8 | 78,7 / 36,9 | 0,0 |
| 100 000 | 750,4 / 750,0 | 83,7 / 41,7 | 0,3 |
| 1 000 000 | 2868,5 / 3656,3 | 93,9 / 46,6 | 2,9 |

Wybrano tę samą operację dla całej partii w każdym rozmiarze. Manifest potwierdził liczbę zapisanych rekordów. Skróty źródłowych plików logów były identyczne po próbie. Anulowanie aktywnego eksportu miliona rekordów zakończyło się bez pliku wynikowego i bez pliku tymczasowego. Pomiar używa powtarzalnych wpisów syntetycznych, od których zależy współczynnik kompresji.

### Narzut widoku i logowania

| Tryb | Czas / CPU (ms) | Working set (MiB) | Prywatna (MiB) | Sterta końcowa / alokacje (MiB) | Kontrolki | Ostatnia odpowiedź UI (ms) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Zamknięte | 1406,7 / 437,5 | 195,1 → 196,5 | 92,5 → 93,3 | 30,7 / 0,4 | 0 | 0,0 |
| Przegląd | 1413,3 / 234,4 | 205,4 → 203,7 | 98,8 → 97,0 | 41,4 / 24,7 | 76 | 0,4 |
| Wykresy | 1407,8 / 78,1 | 204,0 → 204,6 | 97,3 → 97,8 | 31,1 / 23,3 | 72 | 0,1 |
| Dzienniki na żywo | 1408,3 / 125,0 | 205,0 → 205,2 | 98,1 → 98,1 | 42,1 / 9,8 | 28 | 0,1 |
| Dzienniki z operacją DEBUG | 1409,8 / 46,9 | 205,3 → 203,1 | 98,1 → 96,8 | 35,4 / 10,9 | 28 | 0,1 |
| Dzienniki z operacją TRACE | 1405,1 / 78,1 | 203,2 → 202,5 | 96,8 → 95,7 | 46,9 / 10,9 | 28 | 0,1 |

Krótka próba porównuje te same usługi i proces. Każde okno pomiaru trwa ok. 1,4 s, a profil ładuje się z rozgrzewaniem środowiska. Kontrolki policzono jednorazowo w backendzie testowym. Render i obciążenia procesowe są uwzględnione łącznie. W TRACE wykonano plan Organizatora na syntetycznych plikach i potwierdzono 1 wpis TRACE. Dłuższy narzut, pomiary natywnego renderera i porównanie różnych komputerów pozostają do kwalifikacji #9.

### Testy i integracja

- Pasek nawigacji, zapytania, wykresy i wszystkie sekcje zostały sprawdzone headless w czterech kombinacjach Classic/Modern oraz jasny/ciemny. Dodatkowo główna nawigacja przeszła próbę klawiatury przy DPI 100%, 125%, 150% i 225% oraz skali tekstu do 200%. Zależność położenia zakładek od wysokości nagłówka objęto regresją.
- **45/45** lokalnych testów ukierunkowanych zaliczyło m.in. scenariusze loggera z przepełnieniem, kontrolę pól prywatnych w ZIP, trzy progi blokady Dispatchera, błędy aktualizatora i odzyskiwanie po przerwaniach.
- Stan gotowości do integracji wynika ze standardowego GitHub CI uruchomionego dla PR tego etapu. [PR etapu 5](https://github.com/ProGraMajster/ModernTubeDownloader/pulls?q=is%3Apr+head%3Awork%2F1.4-diagnostics-center) · [GitHub CI](https://github.com/ProGraMajster/ModernTubeDownloader/actions/workflows/ci.yml?query=branch%3Awork%2F1.4-diagnostics-center)

Regresje obejmują walidację i rotację rekordów, usunięcie pliku podczas odczytu, filtrowanie i anulowanie, operacje współbieżne, brakujące końce, rollback oraz restart, progi monitora z symulowanym zegarem, przepełnienie i priorytety loggera, prywatność ZIP, schematy i lokalizacje. Cztery próby headless obejmują Classic i Modern w obu motywach. Pomiary obciążenia idą przez usługę i interfejs na danych testowych. Próba TRACE uruchamia rzeczywistą analizę Organizatora w oddzielnym katalogu i sprawdza obecność wpisów o tym poziomie.

## Ograniczenia i dalsza kwalifikacja

- Rodzaj i przyczyna błędu wynikają z utrwalonych, typowanych danych. Przy braku powiązania z operacją albo starym zapisie aktualizatora widok może zakończyć się na ostatnim znanym etapie. Ekran nie rozwiązuje przyczyny odmowy zapisu w #23.
- Dokładne bieżące bajty wszystkich buforów renderera oraz aktywność NativeHost uruchomionego przez przeglądarkę wymagają odrębnego potwierdzenia własności. Historyczny audyt renderera pozostaje osobną funkcją deweloperską.
- Wydajność skanów jest liniowa przy głębokich stronach i szerokich filtrach. Pamięć wyników jest ograniczona, ale deserializacja pełnej historii powoduje alokacje przejściowe.
- Native UI, DPI na fizycznych monitorach, reakcja w rzeczywistym uśpieniu, blokadzie sesji i godzinny pomiar na wydzielonym pulpicie pozostają do końcowej kwalifikacji. Próba #9 z 27 listopada zachowuje status przerwanej. [Zasady testowania](../AUTOMATION_TESTING.md)
