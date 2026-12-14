# Testy ręczne Android Alpha A

APK jest lokalnym wydaniem testowym. Wersja to **0.1.0-alpha.1**, minimalny system to **Android 10 / API 29**, a identyfikator to **com.programajster.moderntubedownloader.android.alpha**. Ten pakiet można zainstalować obok dotychczasowego Runtime PoC. Wyniki na REDMAGIC 9 Pro traktujemy oddzielnie od emulatora.

## Instalacja na REDMAGIC 9 Pro

Wykonaj ją dopiero po uzgodnieniu terminu testu fizycznego. Skorzystaj z pliku ARM64 wskazanego w [raporcie Alpha A](ANDROID-ALPHA-A-REPORT.md). Podłącz telefon po USB i zaakceptuj debugowanie, jeżeli Android o to poprosi. Dopasuj identyfikator urządzenia w wyniku ADB, sprawdź SHA-256 i podpis APK, następnie wskaż urządzenie jawnie.

    adb devices -l
    Get-FileHash -LiteralPath $apk -Algorithm SHA256
    apksigner verify --verbose --print-certs $apk
    adb -s $serial shell getconf PAGESIZE
    adb -s $serial install -r $apk
    adb -s $serial shell am start -W -n com.programajster.moderntubedownloader.android.alpha/.MainActivity

Porównaj podpis z raportem przed aktualizacją już zainstalowanego Alpha. Przy różnicy podpisu zachowaj istniejący pakiet i profil do diagnostyki.

## Najważniejsze scenariusze

1. Na ekranie Start wklej nieprawidłowy tekst, a potem adres testowy, np. https://example.test/zażółć. Sprawdź komunikat błędu, przejście do konfiguracji i powrót z zachowanym wpisem. Sprawdź polskie znaki, zaznaczenie, usuwanie i schowek. Analiza i pobieranie wymagają Alpha B.
2. Przejdź do Pobranych i Historii. Sprawdź stany puste. Załaduj 100, 1 000 i 10 000 pozycji testowych w Historii, wyszukaj pozycję, przewiń listę i uruchom Pomiar. Po przejściu na inną zakładkę i powrocie historia powinna być znów pusta.
3. Przełącz jasny i ciemny motyw oraz język, otwórz menu języka i okno O aplikacji. Użyj gestu Back, gdy widać klawiaturę, menu, modal i ekran konfiguracji. Zanotuj kolejność zamykania.
4. Obróć telefon z otwartym polem adresu. Wróć z tła, a potem uruchom ponownie aplikację. W działającym procesie szkic adresu powinien przetrwać odtworzenie Activity. Po pełnym zatrzymaniu zachowane są preferencje i zakładka. Ustawienia systemowego rozmiaru tekstu sprawdź też w poziomie.
5. W Diagnostyce uruchom test dispatchera i sprawdź osiem aktualizacji paska. Wyeksportuj raport do wybranej lokalizacji i sprawdź, czy opisuje środowisko oraz host. Podgląd źródła, historia syntetyczna i identyfikatory urządzenia nie są składnikami raportu.
6. W TalkBack przejdź po zakładkach, polu adresu, przycisku Wklej i pozycji historii. Sprawdź komunikaty o błędzie i przywrócenie fokusu po zamknięciu modala. Zapisz wersję systemu, ABI i wielkość strony pamięci razem z wynikiem.

Kontrola wyrównania APK i uruchomienie na jądrze 16 KiB są oddzielnymi testami. Wyniki obecnego pakietu i znane ograniczenie HarfBuzz opisuje [zgodność frameworka](ANDROID-FRAMEWORK-COMPATIBILITY.md).
