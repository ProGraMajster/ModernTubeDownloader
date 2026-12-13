# Ręczny test ModernTubeDownloader Runtime PoC

Pakiet testowy dla telefonu to `ModernTubeDownloader-Android-Runtime-PoC-arm64-v8a.apk`. Minimalne wymagania to Android 10 (API 29) i ABI `arm64-v8a`. Identyfikator pakietu to `com.programajster.moderntubedownloader.runtimepoc`. Rozmiar, lokalna ścieżka i SHA-256 są w [raporcie etapu](STAGE-2C-REPORT.md#artifacts).

## Instalacja

Sprawdź SHA-256 pliku poleceniem `Get-FileHash -Algorithm SHA256`. Następnie przenieś APK na telefon i uruchom systemowy instalator albo zainstaluj ręcznie przez ADB:

```powershell
adb devices -l
adb -s NUMER_TELEFONU install 'PEŁNA_ŚCIEŻKA_DO_APK'
```

Wybierz w ADB swój telefon i potwierdź komunikat systemowy, jeśli się pojawi. Zapisz model telefonu, wersję Androida, ABI i rozmiar strony pamięci widoczne w aplikacji.

## Kwalifikacja Stage 2C.1 przez USB

Podpisany pakiet `1.5.0-stage2c1` zawiera poprawioną diagnostykę EJS. Jego ścieżka i SHA-256 są w [raporcie Stage 2C.1](STAGE-2C1-REPORT.md#signed-artifacts-and-evidence). Dla potwierdzonego REDMAGIC 9 Pro zadziałał odizolowany ADB 36.0.0. Aktualizacja z zachowaniem danych PoC przeszła przez `adb -s NUMER_TELEFONU install --no-streaming -r 'PEŁNA_ŚCIEŻKA_DO_APK'` na osobnym porcie diagnostycznym. Jeśli używasz tego portu, dodaj `-P NUMER_PORTU` przed `-s`.

1. W **Ustawienia → Informacje o telefonie** znajdź **Numer kompilacji** i stuknij go siedem razy, jeśli Opcje programistyczne są wyłączone. W **Opcjach programistycznych** włącz **Debugowanie USB**.
2. Podłącz odblokowany telefon kablem z transmisją danych i zaakceptuj komunikat debugowania. Jeśli komputer nie widzi interfejsu, sprawdź tryb **Przesyłanie plików / Android Auto** w powiadomieniu USB. [Instrukcja połączenia Androida](https://developer.android.com/studio/run/device)
3. Gdy ADB pokaże autoryzowany telefon, potwierdź jego model i zgodę na instalację tej konkretnej aplikacji. Zostaw telefon odblokowany przy pierwszym uruchomieniu, aby można było zobaczyć `Runtime ready` lub komunikat błędu.
4. Na czas próby offline wyłącz samodzielnie Wi-Fi i transmisję danych. Kabel USB może zostać podłączony. W aplikacji wybierz **Run on-device test fixture** i zostaw ekran otwarty do `FIXTURE_PASS` lub błędu. Po odnotowaniu wyniku przywróć poprzednie połączenie internetowe.
5. Jeśli próba wymaga kontrolowanego przerwania sieci, wyłącz ją na umówiony sygnał w trakcie wskazanej operacji i przywróć po zapisaniu stanu. Do próby otwierania i udostępniania wybierz znany odtwarzacz lub zamknij podgląd wyboru odbiorcy bez wysyłania materiału.

## Test wbudowany

1. Otwórz **MTD Runtime PoC** i poczekaj na **Runtime ready**. Zapisz wersje Python, yt-dlp, FFmpeg, FFprobe, QuickJS-ng i EJS.
2. Wyłącz Wi-Fi i transmisję danych. Uruchom **Run on-device test fixture**. Materiał testowy to wygenerowany obraz, ton i napis. Wszystkie dane znajdują się w APK, a połączenie odbywa się w obrębie telefonu.
3. Oczekuj `FIXTURE_PASS`. Sekwencja sprawdza metadane w Unicode, konkretny format wideo, MP4 z osobnego wideo i audio, ekstrakcję do M4A, konwersję napisów i osadzenie ich w MKV, podgląd FFprobe, transfer, anulowanie i ponowne użycie runtime.
4. Obróć telefon w trakcie kolejnego uruchomienia. Ekran powinien wrócić z tym samym stanem operacji. Po ukończeniu użyj **Open output** i **Share output**, aby sprawdzić odczyt przez wybrany odtwarzacz lub aplikację.
5. Zamknij aplikację, uruchom ją ponownie i powtórz test. Zapisz ewentualny kod błędu wraz z wykonaną czynnością.

## Pobranie bez komputera

1. Wyłącz komputer z ModernTubeDownloaderem. Telefonowi zostaw połączenie z Internetem.
2. Wybierz **Check HTTPS**. Oczekuj `tls-peer-verified`.
3. Wklej adres HTTPS niewielkiego materiału, który masz prawo pobrać. Wybierz **Analyze**, zanotuj liczbę formatów i wybierz konkretną pozycję lub **Best (shared selector)**. Kliknij **Download**, a później **Download Audio**. Do powtórzenia testu z emulatora możesz użyć [próbki MP4 z demonstracji MDN](https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4).
4. Powtórz pobieranie z ręcznym angielskim napisem i zaznacz **Convert and embed English subtitles in MKV**, jeśli źródło ma taką ścieżkę. Sprawdź wynik oraz informację o strumieniach w eksporcie.
5. Przy osobnej próbie kliknij **Cancel** po rozpoczęciu transferu. Sprawdź stan **Cancelled** i ponów analizę. Wbudowany test EJS sprawdza solver na syntetycznym wejściu. Test działających wyzwań dla źródła internetowego wymaga uprawnionego materiału, którego obsługa rzeczywiście wywołuje EJS.

## Zapis wyniku

Wybierz **Export diagnostics** i zapisz `diagnostics.json` przez systemowe menu udostępniania. Raport obejmuje wersje, ABI, rozmiar strony, kody zdarzeń, czasy i dane FFprobe. Pomija adresy wpisane w polu, poświadczenia i prywatne ścieżki. Dopisz wykonane scenariusze i oczekujące przypadki, zwłaszcza gdy telefon ma stronę 4 KB i test 16 KB ma być wykonany na innym urządzeniu.
