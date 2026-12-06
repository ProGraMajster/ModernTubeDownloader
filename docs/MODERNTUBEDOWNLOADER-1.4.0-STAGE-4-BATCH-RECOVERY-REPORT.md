# ModernTubeDownloader 1.4.0 — Etap 4. Odzyskiwanie sesji Batch Import

Kwalifikacja z 29 listopada 2026 r. Bazą jest `f4decd6cadd9b03ad5365031abd236857b91ba10` z gałęzi `work/issue-8-modernformsnext-1.12.0`, zintegrowanej z PR #39. Etap 4 jest na osobnej gałęzi `work/1.4-batch-recovery`. Konfiguracja nadal używa ModernFormsNext 1.12.1, .NET 11, C# 15, Windows x64 self-contained i identyfikatora wydania 1.4.0-dev.1. [Zgłoszenie #28](https://github.com/ProGraMajster/ModernTubeDownloader/issues/28) · [Roadmapa](MODERNTUBEDOWNLOADER-1.4.0-ROADMAP.md)

## Audyt formatu i zdarzeń

| Źródło | Format potwierdzony w kodzie | Konsekwencja dla odtwarzania |
| --- | --- | --- |
| Testowa 1.3.0, commit `558ec43` | Schemat 1. Zapis najpierw do `entries.tmp`, publikacja `entries.jsonl`, na końcu `session.json`. Brak `workflowPhase` i znacznika jawnego anulowania. Identyfikator zadania kolejki był odrębny od identyfikatora rekordu. | Brak manifestu to brak dowodu zatwierdzenia. Rekordy Ready bez zapisanego powiązania wymagają sprawdzenia kolejki i Historii, również gdy wyszukanie identyfikatora rekordu niczego nie zwróci. |
| Stabilne 1.3.0–1.3.2 | Schemat 1 z fazą pracy, opcjonalnym `updates.jsonl` i osobnym `import-terminal.json` dla jawnego anulowania lub odrzucenia. Identyfikator nowego zadania jest równy identyfikatorowi rekordu. | Zatwierdzony stan importu można odczytać z pliku bazowego i dziennika. Potwierdzenie z kolejki lub Historii może odtworzyć pominięte powiązanie. |
| 1.4.0, Stage 4 | Ten sam schemat z opcjonalnym polem rekordu `admissionPending`. Brak pola oznacza brak zapisanego zamiaru. | Dane odczytywane są również bez nowego pola. Samo istnienie zamiaru wymaga weryfikacji przed ponowieniem przekazania do kolejki. |

Podczas importu parser sprawdza format, limity, adresy i opcje. Przygotowanie identyfikuje duplikaty w obrębie importu i w aktywnej kolejce. Duże metadane yt-dlp mają własne pliki i są czytane dopiero do przygotowania zadania lub jego szczegółów. Dziennik rekordów identyfikuje wpis po GUID i porządkuje aktualizacje po rewizji. Zmiana wybranej sesji i otwieranie modalu korzystają z tego samego `BatchImportView` w Classic i Modern Dashboard.

Odtworzono dwa wcześniejsze zachowania kodu. Uszkodzony JSON manifestu przerywał odczyt ostatnich sesji. Nieczytelny ostatni rekord dziennika mógł uruchomić odcięcie danych przy odczycie albo dopisywaniu, również gdy rekord kończył się znakiem nowego wiersza. Sam status `Batch.Error.Session` z 24 wpisów w historycznych logach nie określa, z którym przypadkiem miał do czynienia zgłaszający. Testy opierają się na izolowanych odpowiednikach formatów historycznych oraz opisanych wprost uszkodzeniach syntetycznych.

## Stany i przejścia

| Stan sesji | Prawidłowy następny krok |
| --- | --- |
| `Prepared` | Otworzenie lub zatwierdzenie miejsca pobierania, analiza wybranych rekordów albo przekazanie gotowych rekordów. |
| `Analyzing` | Analiza kończy się stanem `Prepared`, `Paused` lub `Cancelled`. Automatyczny przebieg przechodzi do `Queueing`. Po przerwaniu procesu zapisane `Analyzing` i `Validating` wracają w widoku do `Pending`. |
| `Queueing` | Gotowe rekordy przechodzą przez trwały zamiar przekazania. Po restarcie można je uzgodnić po znanej tożsamości. Brak potwierdzenia kieruje do `Attention`. |
| `WaitingForQueue`, `Downloading`, `Finalizing` | Stan wynika z kolejki. Ukończenie, zatrzymanie i błędy trafiają do Batch przez uzgodnienie. |
| `Completed` | Dziennik potwierdza ukończenie, deduplikację albo pominięcie wszystkich aktywnych rekordów. Poprawny stan jest stabilny po restarcie. |
| `Paused`, `Cancelled` | Ponowny start rozpoczyna się od akcji użytkownika. Otworzenie sesji może uzgodnić wcześniejsze zadania. |
| `Attention` | Wymagane działanie użytkownika lub potwierdzenie stanu zadania. Gdy łącze nadal istnieje w kolejce, jawne ponowienie nadal używa tego samego zadania. |

`Pending` przechodzi przez `Analyzing` do `Ready`, `Duplicate`, `Unsupported`, `AuthRequired`, `Failed` lub `Cancelled`. Z `Ready` przygotowane przekazanie przechodzi przez `Validating` do `AddedToQueue`, `Duplicate` lub `Failed`. Stan kolejki aktualizuje `AddedToQueue` oraz `Downloading` do `Completed` lub `Failed`. `Skipped` i usunięcie pojedynczego rekordu w edytorze należą do istniejącego modelu. Pole `Removed` zachowuje identyfikator i rewizję w danych trwałych.

## Klasyfikacja i dostępne działania

| Wynik | Przykłady | Działanie |
| --- | --- | --- |
| Poprawna | Zgodny schemat, kompletne rekordy, prawidłowe rewizje | Otwórz sesję. |
| Wymaga uzgodnienia | Zapisane identyfikatory lub zapisany zamiar przekazania | Otwórz sesję i uzgodnij z kolejką albo Historią po istniejącym identyfikatorze. |
| Przerwana | Analiza, wstrzymanie albo import jawnie odrzucony lub anulowany | Otwórz zatwierdzoną sesję. Dla terminalnego importu z czytelnymi rekordami dostępny jest osobny eksport. |
| Możliwa bezpieczna naprawa | Ostatni obiekt JSON jest pełny i przeszedł walidację. Brakuje wyłącznie końca wiersza. | Napraw dziennik po weryfikacji kopii. |
| Częściowo odzyskiwalna | Brak zatwierdzenia, niepełny ostatni obiekt, uszkodzenie wewnątrz dziennika albo konflikt rewizji | Eksportuj zweryfikowane rekordy. Eksport zachowuje identyfikatory i rewizje oraz może zawierać adresy z oryginału. Wybór miejsca należy do użytkownika. |
| Uszkodzona lub nieobsługiwany schemat | Brak czytelnych rekordów, obcy GUID, nieprawidłowa faza lub wersja schematu | Sprawdź ponownie albo sprawdź lokalizację danych, jeśli można ją otworzyć bezpiecznie. |
| Odmowa dostępu lub niedostępny magazyn | Zablokowany plik, niedostępny wolumin, pełny dysk lub inny błąd I/O | Sprawdź ponownie po przywróceniu dostępu. |
| Wymaga ręcznej weryfikacji | Brak dowodu stanu zadania po przerwanym przekazaniu lub ścieżka będąca punktem ponownej analizy | Sprawdź zadanie w Pobraniach i Historii. Niejednoznaczny rekord pozostaje wykluczony z analizy i przekazania automatycznego. |

Kod przyczyny odróżnia m.in. rewizje, powtórzony identyfikator, nieprawidłowy nagłówek, urwany wiersz i uszkodzenie w środku pliku. Weryfikacja skanuje sesje pojedynczo poza wątkiem UI, pokazuje rzeczywisty postęp w sesjach i może zostać anulowana. Błąd pojedynczej sesji pozostaje widoczny w odzyskiwaniu i pozwala otworzyć jej zdrowych sąsiadów. Zabezpieczenie aktualizacji kontroluje również wpisy poza ostatnimi 30 sesjami, w tym poprawnie wyglądający manifest Completed przy niespójnych rekordach.

## Zapis, kolejka i oryginały

1. Przed naprawą zapisywany jest plan. Kod sprawdza pełny plik bazowy i dziennik oraz ustala, czy jedynym brakiem jest separator.
2. Kopia w tym samym folderze zachowuje całą zawartość oryginału. Nazwa zawiera SHA-256. Kopia jest publikowana z wymuszeniem zapisu i odczytywana dla niezależnej weryfikacji. Wcześniejsza kopia o tej nazwie musi przejść tę samą kontrolę.
3. Nowy plik jest zapisywany obok i sprawdzany przed podmianą atomową. Oryginał jest sprawdzany przed podmianą. Po podmianie weryfikowany jest skrót oraz poprawność sesji. Ponowienie po udanej naprawie zwraca aktualny stan.
4. Przekazanie nowych rekordów zapisuje najpierw zamiar ze stabilnym GUID, następnie kolejka potwierdza trwały zapis, a na końcu Batch dopisuje powiązanie i rozstrzygnięcie. Układ pozostaje odporny na brak ostatniego zapisu Batch. Jeśli znany identyfikator występuje w Historii jako ukończony, uzgodnienie kończy rekord bez pobierania. Brak potwierdzenia zachowuje zapisany identyfikator i ustawia powód weryfikacji.
5. Eksport zapisuje wyłącznie odczytane rekordy do wybranego nowego pliku JSON Lines poza magazynem Batch. Uszkodzone sesje i pliki tymczasowe po przerwaniu procesu pozostają w miejscu. Zastępowanie pliku ani usuwanie sesji nie jest częścią eksportu.

Zdarzenia JSON Lines mają wspólny OperationId dla skanu, planu, kopii, weryfikacji, podmiany i wyniku danej operacji. Skan grupuje przyczyny i wersje. Start aplikacji rejestruje najwyżej jeden szczegół każdego rodzaju w ramach próby i osobno liczbę sesji z problemami. Zdarzenia nie zawierają identyfikatorów sesji, adresów URL, list, poświadczeń ani ścieżek.

## Widok odzyskiwania

Przycisk **Odzyskiwanie sesji** w Batch otwiera ten sam obszar w obu interfejsach. Szczegóły zawierają kod, schemat, skrót na liście i pełny identyfikator w podglądzie. Akcje zależą od stanu wybranej sesji. Weryfikacja może zostać powtórzona lub anulowana. Nowe komunikaty obejmują wszystkie 16 języków.

| Classic, jasny | Modern Dashboard, ciemny |
| --- | --- |
| ![Widok częściowej możliwości odzyskania w Classic](batch-recovery/classic-light.png) | ![Widok częściowej możliwości odzyskania w Modern Dashboard](batch-recovery/modern-dark.png) |

## Testy, dowody i wydajność

Testy używają katalogów tymczasowych, testowej kolejki oraz backendu ModernFormsTestHost. Pokrywają brak znacznika, przerywanie, pusty i ucięty manifest, niedozwolone fazy, identyfikatory, rewizje, ślady wersji testowej i stabilnej, zdrowe sesje obok uszkodzonych oraz aktualizację z wadliwymi danymi. Osobna próba blokuje faktyczny zapis dziennika na Windows bezpośrednio po przyjęciu zadania. Inna symuluje przerwanie po zapisie zamiaru, z dowodem w kolejce, w Historii lub bez dowodu. Anulowanie podczas naprawy i symulowany brak miejsca występują po weryfikacji kopii, przed atomową podmianą. Porównania wejść i wyjść sprawdzają bajty, liczbę kopii, SHA-256, identyfikatory oraz idempotencję. Klasyfikację niedostępnego woluminu i odmowy dostępu sprawdzono też na typach błędów platformy. Fizyczne odmontowanie woluminu i zapełnienie dysku pozostają oddzielną kwalifikacją.

W czterech wariantach headless sprawdzono wejście z obu widoków, jasny i ciemny motyw, wyłączenie akcji niedozwolonych, anulowanie weryfikacji i otworzenie zdrowej sesji mimo uszkodzonej. Kod testów może zapisać zrzuty i dane pomiarowe po ustawieniu `MTD_STAGE4_EVIDENCE`.

Pomiary obejmują dużą sesję z pełnym wierszem bez końca linii, jedną małą sesję zdrową i jedną zapisaną bez manifestu. Czas i CPU dotyczą całej operacji, w tym odczytu i walidacji. Wielkości pamięci podano w MiB. Alokacje dotyczą całego procesu testowego. Licznik czasu procesora próbkowany przez system może dla krótkiej próby zwrócić zero.

| Rekordy | Skan, czas / CPU (ms) | Skan, alokacje / working set (MiB) | Naprawa, czas / CPU (ms) | Naprawa, alokacje / working set (MiB) |
| ---: | ---: | ---: | ---: | ---: |
| 100 | 15,3 / 15,6 | 0,9 / 104,1 | 18,2 / 0,0 | 2,0 / 104,3 |
| 1000 | 4,2 / 0,0 | 2,6 / 110,9 | 19,2 / 15,6 | 5,4 / 111,1 |
| 10 000 | 37,1 / 31,3 | 19,9 / 253,4 | 91,6 / 93,8 | 39,9 / 233,0 |
| 50 000 | 172,9 / 203,1 | 95,9 / 192,2 | 371,8 / 500,0 | 193,2 / 246,9 |

Working set to odczyt po operacji. CPU sumuje czas wykorzystany przez wszystkie wątki procesu. Limit parsera pozostaje równy 250 000 rekordów. Próba sprawdza 50 000 rekordów i mieszany profil. W kolejnych uruchomieniach wyniki zależą od stanu cache i GC.

- Ostatnia ukierunkowana regresja odzyskiwania i przerwanego zapisu w Debug zaliczyła 32 testy. Oddzielnie przeszły cztery warianty headless oraz cztery rozmiary benchmarku.
- Powtórzono wzorzec z etapu 3B. W sześciu sesjach `Prepared → Completed`, po dwa powiązane rekordy zmieniły się `Duplicate → Completed` i `0 → 1`. Bazowe dane i kolejka zachowały bajty. Drugi start pozostawił wszystkie 18 plików Batch bez zmian.
- PR jest kierowany do gałęzi rozwojowej. Gotowość do scalenia zależy od standardowej walidacji dokładnej głowy PR. [PR etapu 4](https://github.com/ProGraMajster/ModernTubeDownloader/pulls?q=is%3Apr+head%3Awork%2F1.4-batch-recovery) · [Przebiegi CI etapu 4](https://github.com/ProGraMajster/ModernTubeDownloader/actions/workflows/ci.yml?query=branch%3Awork%2F1.4-batch-recovery)

## Dalsza kwalifikacja

- Rzeczywiste sesje zgłaszającego nie były dostępne. Raport dokumentuje zgodność z kodem historycznych wersji i odtworzone klasy awarii.
- Aktualizacja właściwej paczki 1.3.x i natywne próby UI pozostają do końcowej kwalifikacji 1.4.0 w osobnym środowisku. Odtworzone profile schematu 1 sprawdza bieżący kod.
- #9 i test godzinny dotyczą końcowej kwalifikacji wydajnościowej. #23 pozostaje niezależnym problemem aktualizatora. Pełne Diagnostics Center jest zakresem #32. [Roadmapa](MODERNTUBEDOWNLOADER-1.4.0-ROADMAP.md)
