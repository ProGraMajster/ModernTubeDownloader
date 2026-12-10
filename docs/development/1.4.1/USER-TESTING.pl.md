# ModernTubeDownloader 1.4.1 — testy ręczne

Dokładny commit kandydata Windows x64 znajdziesz w dołączonym `BUILD.json`. Kandydat korzysta ze stabilnego ModernFormsNext 1.12.1 i zawiera środowisko .NET 11.

## Bezpieczny start

1. Zakończ pobieranie i nagrywanie LIVE, wstrzymaj kolejkę i zamknij stabilną aplikację również w zasobniku. Poczekaj na zakończenie aktualizatora. Skopiuj cały profil do bezpiecznego miejsca. Domyślna lokalizacja to `%LOCALAPPDATA%\ModernTubeDownloader`. Jeśli używasz `MODERNTUBEDOWNLOADER_DATA_ROOT`, skopiuj wskazany tam katalog. Kopię zachowaj lokalnie.
2. Na komputerze znajomego przygotuj osobny, pusty katalog na zestaw testowy. Porównaj wynik poniższego polecenia z dołączonym plikiem `.zip.sha256`. Rozpakuj ZIP do podfolderu `Program` obok `Uruchom-Testy.ps1` i `BUILD.json`. W przygotowanym lokalnie zestawie folder `Program` jest już gotowy.

   ```powershell
   Get-FileHash -LiteralPath '.\ModernTubeDownloader-1.4.1-win-x64.zip' -Algorithm SHA256
   ```

3. W PowerShell, w katalogu zestawu, uruchom:

   ```powershell
   .\Uruchom-Testy.ps1
   ```

   Skrypt wypisze ścieżkę programu, profil i katalogi Organizera. Używa wydzielonego profilu pod `%TEMP%`, wstrzymuje kolejkę i wyłącza automatyczne aktualizacje i wznawianie. Jeśli otworzysz kreator lub ustawienia aktualizacji, pozostaw te opcje wyłączone. `Pobrane` i `Uporzadkowane` leżą obok profilu, w osobnym katalogu danych testowych. `Robocze` w profilu pozostaje chronionym katalogiem tymczasowym aplikacji. Ustawienia środowiska obowiązują tylko w uruchomionym procesie. Rejestracja protokołu, powiadomień i autostartu jest w tym trybie wyłączona. Support Mode przy starcie obejmuje wszystkie moduły przez 30 minut.
4. Ponowne uruchomienie tego samego polecenia wybiera ten sam profil. Inna nazwa sesji daje osobny profil, np. `.\Uruchom-Testy.ps1 -SessionName organizer`. Używaj zwykłego konta Windows. Jeśli Windows PowerShell blokuje lokalny skrypt ze względu na domyślną politykę, można użyć `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Uruchom-Testy.ps1` dla tego jednego procesu. Jeżeli zasady organizacji nadal blokują skrypt, zakończ tę próbę i odnotuj ograniczenie.

### Podgląd kopii istniejących danych

Do sprawdzenia starszych danych działaj w oddzielnej sesji. Z zamkniętą aplikacją wykonaj `.\Uruchom-Testy.ps1 -SessionName podglad -PrepareOnly`. Z lokalnej kopii zapasowej skopiuj `history.json` i ewentualnie `queue.json` oraz katalog `Batch` do wypisanego profilu. Otwórz go przez `.\Uruchom-Testy.ps1 -SessionName podglad`. Kopiuj tylko zwykłe pliki i katalogi. Pomiń `settings.json`, `Updates`, `Auth`, `live-sessions.json`, presety i dzienniki Organizera. Launcher odmówi startu, jeśli w kolejce znajdzie starsze zadanie LIVE lub profil będzie zawierał aktywne albo zaplanowane LIVE.

W sesji `podglad` sprawdź liczbę i stan wpisów oraz otwieranie zapisanych sesji. Zapisane ścieżki mogą prowadzić do oryginalnych plików. Pozostaw kolejkę wstrzymaną. Testy pobierania, zmiany ścieżek, przenoszenia, cofania, odzyskiwania i usuwania wykonuj w zwykłym profilu testowym na niezależnych kopiach.

## Testy podstawowe

- [ ] Uruchom aplikację i sprawdź Historię, kolejkę oraz brak samoczynnego startu zadań. Launcher zapisuje minimalne ustawienia, więc aplikacja może pokazać wybór dla istniejącego profilu. Zostaw automatyczne aktualizacje wyłączone. Pierwszą konfigurację można otworzyć osobno z widoku informacji lub Ustawień. Zachowaj katalogi testowe. W nowym profilu Historia jest pusta do pierwszego ukończonego pobrania. W sesji `podglad` porównaj liczbę i stan wpisów z kopią.
- [ ] Przełącz **Klasyczny** i **Nowoczesny panel** w Personalizacji. Sprawdź, czy obie powłoki pokazują tę samą kolejkę i Historię i czy zmiana wyboru utrzymuje się po ponownym otwarciu.
- [ ] Zmień bezpieczne ustawienie, np. język lub motyw. Zapisz je i otwórz ustawienia ponownie. Zweryfikuj, że katalogi pobierania i pracy pozostają testowe.
- [ ] Otwórz **Co nowego?** w informacjach lub ustawieniach. Sprawdź numer 1.4.1, treść po polsku i angielsku oraz przewijanie.
- [ ] Otwórz paletę `Ctrl+K` lub zapisanym skrótem. Wpisz nazwę polecenia, przejdź strzałkami po wynikach i zamknij paletę `Esc`. Sprawdź powrót fokusu do poprzedniego elementu.
- [ ] W zwykłej sesji dodaj jeden materiał, do którego masz prawo. Sprawdź wstrzymanie i wznowienie kolejki. Wstrzymanie zatrzymuje przyjmowanie następnych zadań, a już działające pobranie może się zakończyć. Sprawdź plik w `Pobrane` i odpowiadający mu wpis Historii.
- [ ] Zamknij aplikację z kontrolowanym zadaniem testowym w toku, po uprzednim zapisaniu stanu. Uruchom ją ponownie tym samym skryptem. Sprawdź czytelny stan zadania, brak samoczynnego wznowienia i brak duplikatów po ręcznym ponowieniu.
- [ ] Otwórz **Ustawienia → Diagnostyka → Centrum diagnostyczne**. Sprawdź widoczność dzienników i wykresów oraz dostępność zakładek **Wydajność**, **Tryb wsparcia** i **Eksport diagnostyczny**.

## Testy rozszerzone

### Batch Import

- [ ] Zaimportuj kopię listy około 350 adresów. Sam import nie powinien uruchomić pobierania. Możesz wykonać pełną analizę listy o znanym pochodzeniu albo przeanalizować wybrane strony, jeśli źródło nakłada limity. Zapisz liczbę faktycznie przeanalizowanych wierszy.
- [ ] Rozpocznij **Analizuj / ponów** z jednym workerem. Sprawdź liczbę aktywnych, oczekujących, zakończonych i błędnych wierszy oraz przybliżony czas do końca. Zmień stronę podczas pracy, wstrzymaj, wznów i anuluj kolejną próbę. Rozróżnij anulowanie od błędu i przekroczenia czasu.
- [ ] Porównaj podsumowanie z wierszami gotowymi, niedostępnymi, wymagającymi uwierzytelnienia, anulowanymi i powtórzonymi. Pozostaw uwierzytelnianie i cookies zgodnie z ustawieniami sesji testowej.
- [ ] Powtórz próbę z inną liczbą równoległych analiz, np. trzy, przed rozpoczęciem nowej analizy. Porównaj licznik aktywnych z ustawieniem. Wybrane, zakończone wiersze mają być dostępne bez ponownego odczytu całej listy.
- [ ] Zamknij i otwórz widok podczas analizy. Potem zamknij aplikację i uruchom ją ponownie. Sprawdź sesje, ustawienia listy, strony i stan błędnych wierszy. Użyj Batch Recovery wyłącznie na kopii sesji. Zapisz, czy brakująca sesja została zidentyfikowana, co można wyeksportować i czy oryginalne pliki kopii przetrwały.
- [ ] Przy wstrzymanej kolejce dodaj kilka gotowych pozycji z różnych stron. Ponów błędne pozycje i spróbuj ponownie dodać te same gotowe wpisy. Liczba zadań powinna odpowiadać unikalnym pozycjom, bez pobierania do momentu świadomego wznowienia kolejki.

### Organizer

- [ ] Użyj folderu `Pobrane` wskazanego przez skrypt jako źródła i `Uporzadkowane` jako celu. W drugim teście utwórz inny folder docelowy obok tych dwóch. Użyj kopii multimediów, kopii ich plików `.json` lub `.info.json` i kopii listy. Zostaw część pozycji bez nagrań. Przed zmianami zapisz liczbę plików i ewentualnie ich SHA-256.
- [ ] Wczytaj listę, zeskanuj źródło i sprawdź dopasowania, metadane, kolizje i brakujące pozycje. Zmień katalog docelowy po analizie. Zweryfikowane źródła mają pozostać rozpoznane, a nowy cel wymaga sprawdzenia.
- [ ] Wybierz pozycje na kilku stronach. Sprawdź liczbę plików w potwierdzeniu. W osobnej próbie użyj **Przenieś wszystkie zweryfikowane**. Sprawdź multimedia i pliki towarzyszące oraz zachowanie zajętego celu. Cofnij operację i porównaj ścieżki, liczby i sumy.
- [ ] Jeśli masz przygotowane przerwane dzienniki dotyczące wyłącznie kopii, sprawdź ponowienie pojedyncze i **Przejrzyj przerwane przenoszenia**. Sprawdź osobno pozycje gotowe, konfliktowe i wymagające dysku. Potwierdź wyłącznie zweryfikowane operacje testowe. Przy braku bezpiecznych dzienników oznacz przypadek jako niewykonany.
- [ ] Dodaj do testowej listy duplikaty oraz do źródła kopie nagrań bez rozpoznawalnych metadanych. Sprawdź filtr duplikatów, sumę wierszy i komunikat o zakończeniu analizy. Przejrzyj nierozpoznane pliki oraz przyczyny. Zaznacz kilka potencjalnie brakujących pozycji, potwierdź ryzyko ponownego pobrania i sprawdź, czy sesja Batch zawiera tylko zaznaczone wiersze. Pozostaw kolejkę wstrzymaną. Powtórz przekazanie i sprawdź liczbę sesji.
- [ ] Wskaż `Robocze` jako źródło, a potem jako cel. Sprawdź, czy komunikat identyfikuje właściwe pole i znika po wskazaniu poprawnego katalogu. Jeśli masz odłączany nośnik testowy, sprawdź komunikat po jego odłączeniu w przerwie między operacjami.

### Interfejs i DPI

- [ ] Na fizycznym ekranie 5120 × 2880 przy 225% sprawdź paletę, Batch Import, Organizer, Ustawienia i kilka dialogów. Zwróć uwagę na przyciski poza obszarem, nałożony tekst, przewijanie, fokus i `Esc`.
- [ ] Zmaksymalizuj i przywróć okno, sprawdź Snap i pasek zadań przy włączonym autoukrywaniu. Jeśli są dwa monitory, przenieś okno między skalami, otwórz świeży dialog i zapisz położenie przed i po. Zanotuj rozdzielczości, skale, powłokę i wersję Windows.
- [ ] Zapisz osobno odchylenia centrowania przy mixed DPI i wzrost uchwytów po wielokrotnym zamykaniu niektórych dialogów. To znane ograniczenia ModernFormsNext 1.12.1. Jeżeli błąd uniemożliwia podstawową pracę lub narusza dane, oznacz go wyraźnie.

### Sesja od 30 do 60 minut

1. Minuty 0–10. Włącz 60-minutowe przechwytywanie według instrukcji poniżej. Zapisz punkt pamięci przed pracą. Przejrzyj i przefiltruj Historię, przełącz widoki, otwieraj i zamykaj paletę i kilka dialogów.
2. Minuty 10–25. Przejdź przez Batch i Organizer na kopiach, pobierz jeden lub kilka materiałów testowych. Przełącz widoki także przy działającej analizie lub pobieraniu. Zanotuj momenty przycięcia i operacje w toku.
3. W dłuższej sesji powtórz te same czynności w drugiej powłoce lub wykonaj osobną próbę. Ostatnie 5–10 minut po zakończeniu bieżących operacji pozostaw bez interakcji. Zapisz punkt pamięci po pracy i ponownie po bezczynności.

W **Centrum diagnostycznym → Wydajność** zapisz dostępne pomiary Working Set, Private Memory, Managed Heap, GC Committed, GDI, USER, CPU, responsywności UI, procesów zewnętrznych i aktywnych operacji. Zanotuj brak dostępnego pomiaru, jeśli wystąpi. Nie wymuszaj odśmiecania pamięci. Zestaw przed/po wraz z dziennikiem pozwala porównać, czy pamięć i uchwyty wracają do wcześniejszych wartości.

Jeśli równolegle trwają kompilacje, testy lub inne intensywne zadania, zapisz w zgłoszeniu ogólną informację o obciążeniu bez nazw i argumentów procesów. Kontynuuj testy użytkowe Organizera i Batch Import. Czasy reakcji i przepustowość oznacz jako wymagające ponownego pomiaru w kontrolowanym środowisku. Dostępna pamięć fizyczna w ZIP-ie dotyczy całego systemu.

## Tryb wsparcia, eksport i zgłoszenie

1. Otwórz **Ustawienia → Diagnostyka → Centrum diagnostyczne → Tryb wsparcia**. Wybierz **Wszystkie** i **60 min**, potem kliknij **Włącz tryb wsparcia**. Sprawdź komunikat o aktywnym trybie.
2. Tuż przed próbą kliknij **Rozpoczęto odtwarzanie problemu** i **Zapisz zużycie pamięci przed**, jeśli mierzysz pamięć. W chwili błędu kliknij **Problem wystąpił**. Po czynności i po bezczynności skorzystaj z **Zapisz zużycie pamięci po**. Zanotuj lokalną godzinę i strefę.
3. W zakładce **Eksport diagnostyczny** wybierz **Ostatnie 24 godziny**, aby objąć także wcześniejszy restart, a jeśli istotne zdarzenie jest starsze, wybierz **Wszystkie**. Kliknij **Eksportuj ZIP** i zapisz plik w osobnym folderze testowym.
4. Wróć do **Tryb wsparcia → Przeanalizuj diagnostyczny ZIP** i wskaż zapisany plik. Sprawdź zakres i liczbę wpisów w raporcie. Otwórz listę zawartości ZIP i sprawdź manifest, raport, zredagowane ustawienia oraz wpisy z właściwej godziny. Sprawdź, czy plik nie zawiera prywatnych danych potrzebnych do usunięcia przed udostępnieniem. Przekaż paczkę prywatnym kanałem, a w publicznym zgłoszeniu umieść zanonimizowany opis.

```text
Wersja i commit:
Windows, interfejs, ekran i skala:
Data, godzina i strefa:
Moduł i wykonywana operacja:
Oczekiwane zachowanie:
Rzeczywiste zachowanie:
Czy można powtórzyć, a jeśli tak, w jakich krokach:
Powiązany ZIP i przybliżony czas zdarzenia:
Zrzut ekranu po zanonimizowaniu (opcjonalnie):
```

### Dawna aktualizacja 1.3.2 → 1.4.0

Jeśli stara instalacja nadal istnieje, zachowaj w niej `.mtd-update-backup`, `journal.json` i markery zapisu. Zanotuj komunikat, datę, wersje, etap, rodzaj dysku i dostępne miejsce. Z kopii zachowaj wynik instalatora, powiązane zdarzenia i stan `Updates`. Najpierw udostępnij prywatnie ZIP i opis, a w razie potrzeby tylko zanonimizowane fragmenty stanu. Cały profil, cookies, loginy i pobrane materiały pozostają u Ciebie. Jeśli starych dowodów już nie ma, wpisz „niedostępne” i wykonaj pozostałe próby na oddzielnej instalacji. [Procedura odzyskiwania](UPDATE-RECOVERY.md)
