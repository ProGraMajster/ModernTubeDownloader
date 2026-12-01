# ModernTubeDownloader 1.4.0 — checklista kwalifikacji wydania

Kwalifikacja etapu 7 jest oddzielna od macierzy testów CI i lokalnego Release `1.4.0-dev.1`. Zrealizowane próby ze starszych etapów zapisano jako dowód częściowy z własnymi rewizjami. Przed kwalifikacją utrwalić SHA commitu, SHA-256 paczki i konfigurację każdej maszyny. Testy natywne prowadzić w dedykowanej sesji Windows z izolowanymi profilami. [Milestone](https://github.com/ProGraMajster/ModernTubeDownloader/milestone/1) · [#20](https://github.com/ProGraMajster/ModernTubeDownloader/issues/20) · [Zasady testowania](../AUTOMATION_TESTING.md)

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
| NOT EXECUTED | Maksymalizacja, Snap, pasek zadań | Classic i Modern, z mocowanym i automatycznie ukrywanym paskiem. Sprawdzić natywny chrome/hit-test i MFN #534/#549 na finalnych binariach. |
| NOT EXECUTED | Rzeczywiste pobieranie | Zatwierdzone materiały testowe, jedno źródło publiczne, mała playlista/kanał/Shorts i próbki deklarowanych źródeł. Sprawdzić formaty, audio, fragment, napisy, metadane, miniaturę, pauzę, retry i odzysk. |
| NOT EXECUTED | LIVE i transkodowanie | Zaplanowane i aktywne LIVE, utrata sieci, zatrzymaj i zapisz, odzysk części oraz rzeczywiste narzędzia. Potwierdzić końcowy plik i Historię, wykonanie istniejących opcji kompozycji/transkodowania. |
| PARTIAL | Natywny Batch i Organizator | Próby w obu UI z sesją częściową/nieczytelną, nienaruszonymi oryginałami, rozpoznawalnym stanem i dawnymi profilami. W Organizatorze odłączyć wyłącznie izolowany wolumin testowy i powtórzyć analizę bez restartu. |
| PARTIAL | Natywne Centrum diagnostyczne | Zmierzyć rzeczywistą odpowiedź Dispatchera, odczyt, fokus, ukrywanie, zamknięcie i eksport na docelowym Release. Zweryfikować format wyjścia, limity, zakres i redakcję. |
| NOT EXECUTED | Blokada i uśpienie | Zarejestrować wyłączenie i powrót monitora oraz zachowanie LIVE, pętli kolejki, sieci, tray i okien po odblokowaniu. |
| PARTIAL | Migracje stabilnych do końcowej paczki | Na osobnych kopiach oficjalnych ZIP 1.2.1, 1.3.0, 1.3.1 i 1.3.2. Zachować kontrolne skróty danych oraz rzeczywisty restart, następne sprawdzenie i możliwość instalacji kolejnej bezpiecznej wersji. Zanotować warunkowość polityki `EveryStartup`. |
| PARTIAL | Aktualizator i rollback | Eksperymenty ze znanym/nieznanym rozmiarem, bez sieci, przerwanym pobieraniem, niezgodną wersją/SHA, brakiem miejsca, blokadą journalu i kopiowania, śmiercią instalatora/obserwatora oraz sprawdzonym rollbackiem. Wynik restartu oddzielić od terminala instalacji. |
| PARTIAL | Języki i dostępność | Parzystość 16 katalogów, PL/EN/DE redakcyjnie, mały ekran Web Remote, długie CJK, poziomy 80–200%, UIA i klawiatura. Zweryfikować pliki pomocy i wersję Co nowego dla kandydackiej rewizji. |
| PENDING | Odbiór zakresu i finalne CI | Rozstrzygnąć jawnie pozostałe kryteria milestone. Pełne Debug i Release, JS, kontrola paczki, trzy oddzielne runtime i testy danych historycznych dla dokładnego SHA. Raport etapów nie zastępuje decyzji właściciela o publikacji. |

[Przygotowanie maszyn etapu 2](QUALIFY-1.4.0-STAGE-2.md) · [Pomiary 3/3B](large-history-performance.md) · [Etap 4](MODERNTUBEDOWNLOADER-1.4.0-STAGE-4-BATCH-RECOVERY-REPORT.md) · [Etap 5](MODERNTUBEDOWNLOADER-1.4.0-STAGE-5-DIAGNOSTICS-CENTER-REPORT.md).
