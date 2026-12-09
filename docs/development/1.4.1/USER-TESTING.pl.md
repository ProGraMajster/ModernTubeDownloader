# ModernTubeDownloader 1.4.1 — testy na komputerze użytkownika

## Kopia profilu i uruchomienie

1. Zakończ pobieranie i zaplanowane zadania LIVE. Wstrzymaj kolejkę i zamknij aplikację, również z zasobnika. Skopiuj cały folder `%LOCALAPPDATA%\ModernTubeDownloader` w bezpieczne miejsce. Jeśli używasz własnego `MODERNTUBEDOWNLOADER_DATA_ROOT`, skopiuj wskazany tam folder. Kopia może zawierać dane logowania. Zachowaj ją lokalnie.
2. Sprawdź sumę SHA‑256 ZIP-u. Otwórz PowerShell w folderze z paczką i porównaj wynik poniższego polecenia z zawartością dołączonego pliku `.zip.sha256`. Rozpakuj cały ZIP do nowego pustego folderu, np. `C:\MTD-test\Program`.

   ```powershell
   Get-FileHash -LiteralPath '.\ModernTubeDownloader-1.4.1-win-x64.zip' -Algorithm SHA256
   ```

3. Utwórz drugą kopię profilu do samych testów, np. `C:\MTD-test\Profil`. Pierwszy raz uruchom kandydata z zamkniętą wersją stabilną, najlepiej bez połączenia z Internetem. Skieruj aplikację na kopię i włącz diagnostykę startu.

   ```powershell
   $previousMtdProfile = $env:MODERNTUBEDOWNLOADER_DATA_ROOT
   $env:MODERNTUBEDOWNLOADER_DATA_ROOT = 'C:\MTD-test\Profil'
   try {
       Start-Process -FilePath 'C:\MTD-test\Program\ModernTubeDownloader.exe' -ArgumentList '--support-diagnostics'
   } finally {
       $env:MODERNTUBEDOWNLOADER_DATA_ROOT = $previousMtdProfile
   }
   ```

4. Sprawdź Historię, kolejkę i sesje wsadowe. Przed przywróceniem sieci ustaw osobny testowy folder pobierania i folder tymczasowy. Do prób przenoszenia użyj kopii plików w osobnym katalogu. Ścieżki zapisane w skopiowanym profilu mogą nadal wskazywać oryginalne nagrania.

## Scenariusze do wykonania

1. W **Ustawienia → Diagnostyka → Centrum diagnostyczne → Tryb wsparcia** wybierz wszystkie moduły i 60 minut. Zaznacz **Rozpoczęto odtwarzanie problemu**.
2. Na monitorze ustawionym na **5120 × 2880 i 225%** otwórz paletę poleceń skrótem ustawionym w Personalizacji. Domyślnie to `Ctrl+K`. Sprawdź położenie, pole wyszukiwania, przewijanie listy, strzałki i powrót fokusu po `Esc`.
3. W **Pobieraniu wsadowym** zaimportuj listę około 350 pozycji i uruchom analizę. Sprawdź licznik postępu, zmianę strony, anulowanie i ponowne otwarcie sesji. Zapisz, na którym etapie wystąpił problem.
4. W Organizerze użyj kopii nagrań i plików JSON. Sprawdź dopasowania na kilku stronach, zmień katalog docelowy i porównaj wyniki. Przenieś i cofnij kilka kopii. Sprawdź przekazanie brakujących pozycji do pobierania wsadowego. Jeśli są przerwane dzienniki, użyj **Przejrzyj przerwane przenoszenia**. Potwierdź wznowienie, gdy gotowe operacje dotyczą wyłącznie kopii testowych.
5. Przez około 30 minut przełączaj Historię, Pobieranie, LIVE i Ustawienia. Otwórz i zamknij kilkukrotnie paletę, Batch Import i Organizera. Zapisz punkty kontrolne pamięci przed pracą i po kilku minutach bezczynności. Zanotuj używany interfejs. Jeśli możesz, porównaj te same kroki po ponownym uruchomieniu w drugiej powłoce. Kiedy wystąpi problem, wybierz **Problem wystąpił**.
6. W **Centrum diagnostyczne → Eksport diagnostyczny** wybierz **Ostatnie 24 godziny**, aby uwzględnić również wcześniejszy start lub aktualizator, i zapisz kompletny ZIP. Przekaż ten ZIP prywatnie wraz z krótkim opisem i godziną zdarzenia. W razie odmowy startu zachowaj dotychczasową instalację i jej dziennik odzyskiwania. [Procedura odzyskiwania](UPDATE-RECOVERY.md)
7. Jeśli aktualizacja się nie powiedzie, zanotuj wersję przed próbą, wersję docelową, przybliżony czas, komunikat i etap. Zostaw poprzedni folder instalacji oraz katalog `Updates` z kopii profilu. Do pierwszego zgłoszenia przekaż wyłącznie pakiet diagnostyczny i opis, bez pełnego profilu, plików cookies i pobranych nagrań.
