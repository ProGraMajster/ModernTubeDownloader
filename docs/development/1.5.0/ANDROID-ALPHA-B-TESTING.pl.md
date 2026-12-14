# Android Alpha B — ręczna kwalifikacja

## Przygotowanie

1. Użyj podpisanego APK `0.1.0-alpha.2`, kod wersji 2, właściwego dla ABI urządzenia. Pliki, podpis i SHA-256 są w [raporcie Alpha B](ANDROID-ALPHA-B-REPORT.md). ARM64 i x86_64 to osobne pliki.
2. Na telefonie ARM64 zacznij, jeśli to możliwe, od podpisanej Alpha A. Zapisz model, wersję Androida, ABI i rozmiar strony pamięci. Zmierz zimny start, PSS aplikacji, pracę klawiatury i przewijanie CollectionView. Na tym samym profilu urządzenia zaktualizuj aplikację do Alpha B i sprawdź zachowanie języka, motywu oraz ostatniej zakładki.
3. Użyj małego materiału, który masz prawo pobrać. Do próby bez logowania służy [próbka MP4 z demonstracji MDN](https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4). Do prób scalania i napisów użyj materiałów z osobnymi strumieniami oraz ręcznie przygotowanymi napisami angielskimi. Fixture PoC służy do powtarzalnej kwalifikacji tych ścieżek.

## Przebieg

1. Otwórz **Start**. Zanotuj czas od pojawienia się okna do informacji **Runtime gotowy** oraz wersje Python, yt-dlp, FFmpeg/FFprobe, QuickJS-ng i EJS. Powtórz po zwykłym zamknięciu procesu, bez resetu danych aplikacji.
2. Spróbuj podać adres HTTP lub HTTPS z danymi logowania i sprawdź komunikat walidacji. Wpisz lub wklej prawidłowy HTTPS. Sprawdź widoczność pola i przycisku przy otwartej klawiaturze w pionie oraz w poziomie.
3. Wybierz **Dalej**, a następnie **Analizuj**. Sprawdź tytuł, źródło, autora i czas, jeśli źródło je udostępnia. Otwórz wybór formatów, sprawdź identyfikator, kontener, rozdzielczość, kodeki, FPS i rozmiar. Brak danych o rozmiarze powinien wyświetlać się jako **Rozmiar nieznany**.
4. Pobierz wideo z ustawieniem automatycznym, potem z wybranym formatem. Dla źródła z oddzielnymi strumieniami obserwuj **Scalanie strumieni**. Dla audio wybierz **Wyodrębnij M4A**. Przy napisach włącz ścieżkę angielską i sprawdź wynik MKV. Przy transferze zanotuj bajty, prędkość i ETA, jeśli są dostępne.
5. Na trwającym transferze otwórz inną zakładkę, obróć telefon i wróć do **Pobrane**. Sprawdź ciągłość tej samej operacji. Uruchom drugą krótką próbę, anuluj ją i sprawdź brak przycisków otwierania oraz udostępniania niedokończonego wyniku. Ponów pobranie.
6. W osobnej próbie chwilowo przerwij Internet podczas transferu i sprawdź komunikat błędu. Przywróć łączność i uruchom nowe pobranie. Przy pomyślnym wyniku poczekaj na informację o FFprobe, wybierz **Otwórz plik** i **Udostępnij plik**. Do testu odbioru użyj lokalnej aplikacji i sprawdź, czy może odczytać plik.
7. W **Ustawienia → Diagnostyka → Pomiar CollectionView** uruchom kolejno 100, 1 000 i 10 000 wierszy. Sprawdź przewijanie, filtrowanie, focus i TalkBack w obu motywach. Zmierz pamięć po operacji oraz po opuszczeniu widoku. Zachowaj osobne wyniki dla urządzeń 4 i 16 KiB.

Raport z testu powinien zawierać SHA-256 APK, model urządzenia, wersję Androida, stan sieci, obserwowany etap, wynik każdej próby i ewentualny kod błędu. W **Diagnostyka** jest eksport raportu przez systemowy selektor. Do zgłoszeń dołącz pomiary i kody błędów po usunięciu prywatnych adresów i ścieżek.
