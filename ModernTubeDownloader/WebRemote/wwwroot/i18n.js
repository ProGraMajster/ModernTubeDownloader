(function(root){
  "use strict";
  const resources={
    en:{
      online:"Connected",offline:"Disconnected",queue:"No active items.",pause:"Pause",resume:"Resume",cancel:"Cancel",retry:"Retry",retryCount:"Attempt",remove:"Remove",up:"Move up",down:"Move down",completed:"Completed",next:"Next download in",seconds:"s",eta:"Remaining",invalid:"Check URL, quality, container and time range.",failed:"The action failed. Check the desktop app.",connectionFailed:"Cannot connect. Check that Web Remote is running, then retry.",incompatible:"A time range excludes subtitles and SponsorBlock; removal excludes subtitles.",
      "sponsorblock-mark-requires-mkv":"Select explicit MKV for SponsorBlock Mark. MP4 chapters are broken and WebM is unverified.","sponsorblock-remove-experimental":"SponsorBlock removal is experimental. Cuts without re-encoding may be imprecise.","cookie-file-missing":"The selected cookies file is missing. Choose it again in Settings.","cookie-file-unreadable":"The cookies file cannot be read. Check access in Settings.","cookie-file-unsupported":"The file is not a supported Netscape cookies.txt file.","cookie-file-rejected":"yt-dlp rejected the cookies file. Export it again.","cookie-database-locked":"Close the source browser or export cookies to a file in desktop Settings.","cookie-profile-unavailable":"The configured browser profile is unavailable. Check desktop Settings.","cookie-unavailable":"Cookies are unavailable. Check desktop Settings.",
      auth:"Session expired. Pair again using a new desktop code.",added:"Added to queue.",full:"Full media",custom:"Custom",audio:"Audio only",best:"Best available",auto:"Automatic",stopSave:"Stop and save",parts:"Parts",nextLive:"Next check in",liveDesktop:"Start a LIVE recording in the desktop app.",remoteSourceScope:"Remote adding is currently limited to supported YouTube URLs.",rangeInvalid:"Enter digits: hours up to 720, minutes and seconds from 0 to 59 (30 days maximum).",rangeRequired:"Set the start or end of the range.",rangeOrder:"The end must be later than the start.",rangeBeginning:"Start of media",rangeEnd:"End of media",
      subtitle:"Local network remote",loginTitle:"Pair with the app",loginDescription:"Enter the short, one-time code shown in Web Remote settings on the computer. Codes expire after 10 minutes.",codeLabel:"Pairing code",connectButton:"Connect",queueHeading:"Queue",addHeading:"Add media",urlLabel:"Video or playlist URL",qualityLabel:"Quality",containerLabel:"Container",rangeLabel:"Media range",fromLabel:"From",toLabel:"To",rangeHint:"Enter digits only. Leave From empty to start at the beginning, or To empty to continue to the end.",subtitleDefaultsLabel:"Subtitles using application defaults",sponsorDefaultsLabel:"SponsorBlock using application defaults",addButton:"Add to queue",footerHttp:"Use only on a trusted local network. HTTP traffic is not encrypted.",footerHttps:"HTTPS encrypts the connection. Verify the certificate fingerprint using the desktop app.",liveHeading:"LIVE",liveActiveHeading:"Active recordings",liveScheduledHeading:"Scheduled",livePartialHeading:"Partial and recent",fromHoursLabel:"Hours",fromMinutesLabel:"Min.",fromSecondsLabel:"Sec.",toHoursLabel:"Hours",toMinutesLabel:"Min.",toSecondsLabel:"Sec.",languageLabel:"Language",logout:"Disconnect",authDisabled:"Authentication is disabled. Anyone on this network who can reach this address can control the app.",
      "pairing-invalid":"Incorrect pairing code.","pairing-expired":"Code expired or already used. Generate a new code in the desktop app.","pairing-rate-limit":"Too many attempts. Wait one minute and request a new desktop code.","pairing-disabled":"Pairing is disabled. Reload the page.","pairing-unavailable":"Pairing is unavailable. Check the desktop app."
    },
    pl:{
      online:"Połączono",offline:"Rozłączono",queue:"Brak aktywnych pozycji.",pause:"Pauza",resume:"Wznów",cancel:"Anuluj",retry:"Ponów",retryCount:"Próba",remove:"Usuń",up:"W górę",down:"W dół",completed:"Ukończone",next:"Następne pobieranie za",seconds:"s",eta:"Pozostało",invalid:"Sprawdź adres, jakość, kontener i zakres czasu.",failed:"Nie udało się wykonać operacji. Sprawdź aplikację na komputerze.",connectionFailed:"Brak połączenia. Sprawdź, czy Web Remote działa, i ponów próbę.",incompatible:"Zakres wyklucza napisy i SponsorBlock; usuwanie segmentów wyklucza napisy.",
      "sponsorblock-mark-requires-mkv":"Dla SponsorBlock Mark wybierz jawnie MKV. MP4 tworzy błędne rozdziały, a WebM nie został zweryfikowany.","sponsorblock-remove-experimental":"Usuwanie segmentów przez SponsorBlock jest eksperymentalne. Cięcia bez ponownego kodowania mogą być niedokładne.","cookie-file-missing":"Nie znaleziono wybranego pliku cookies. Wskaż go ponownie w Ustawieniach.","cookie-file-unreadable":"Nie można odczytać pliku cookies. Sprawdź dostęp w Ustawieniach.","cookie-file-unsupported":"Plik nie jest obsługiwanym Netscape cookies.txt.","cookie-file-rejected":"yt-dlp odrzucił plik cookies. Wyeksportuj go ponownie.","cookie-database-locked":"Zamknij przeglądarkę źródłową lub wyeksportuj cookies do pliku w Ustawieniach aplikacji.","cookie-profile-unavailable":"Wybrany profil przeglądarki jest niedostępny. Sprawdź Ustawienia aplikacji.","cookie-unavailable":"Cookies są niedostępne. Sprawdź Ustawienia aplikacji.",
      auth:"Sesja wygasła. Sparuj ponownie nowym kodem z aplikacji.",added:"Dodano do kolejki.",full:"Całość",custom:"Niestandardowy",audio:"Tylko dźwięk",best:"Najlepsza dostępna",auto:"Automatycznie",stopSave:"Zatrzymaj i zapisz",parts:"Części",nextLive:"Kolejne sprawdzenie za",liveDesktop:"Transmisję LIVE rozpocznij w aplikacji na komputerze.",remoteSourceScope:"Zdalne dodawanie jest obecnie ograniczone do obsługiwanych adresów YouTube.",rangeInvalid:"Wpisz cyfry: godziny do 720, minuty i sekundy od 0 do 59 (maksymalnie 30 dni).",rangeRequired:"Ustaw początek lub koniec zakresu.",rangeOrder:"Koniec musi być późniejszy niż początek.",rangeBeginning:"Początek materiału",rangeEnd:"Koniec materiału",
      subtitle:"Panel zdalny w sieci lokalnej",loginTitle:"Sparuj z aplikacją",loginDescription:"Wpisz krótki, jednorazowy kod z ustawień Web Remote na komputerze. Kod wygasa po 10 minutach.",codeLabel:"Kod parowania",connectButton:"Połącz",queueHeading:"Kolejka",addHeading:"Dodaj materiał",urlLabel:"Adres filmu lub playlisty",qualityLabel:"Jakość",containerLabel:"Kontener",rangeLabel:"Zakres materiału",fromLabel:"Od",toLabel:"Do",rangeHint:"Wpisuj tylko cyfry. Puste „Od” oznacza początek, a puste „Do” — koniec materiału.",subtitleDefaultsLabel:"Napisy według ustawień aplikacji",sponsorDefaultsLabel:"SponsorBlock według ustawień aplikacji",addButton:"Dodaj do kolejki",footerHttp:"Dostęp tylko w zaufanej sieci lokalnej. Połączenie HTTP nie jest szyfrowane.",footerHttps:"HTTPS szyfruje połączenie. Sprawdź odcisk certyfikatu w aplikacji na komputerze.",liveHeading:"LIVE",liveActiveHeading:"Aktualnie nagrywane",liveScheduledHeading:"Zaplanowane",livePartialHeading:"Częściowe i ostatnie",fromHoursLabel:"Godz.",fromMinutesLabel:"Min.",fromSecondsLabel:"Sek.",toHoursLabel:"Godz.",toMinutesLabel:"Min.",toSecondsLabel:"Sek.",languageLabel:"Język",logout:"Rozłącz",authDisabled:"Uwierzytelnianie jest wyłączone. Każdy w tej sieci, kto ma dostęp do adresu, może sterować aplikacją.",
      "pairing-invalid":"Nieprawidłowy kod parowania.","pairing-expired":"Kod wygasł lub został wykorzystany. Wygeneruj nowy kod w aplikacji.","pairing-rate-limit":"Za dużo prób. Odczekaj minutę i poproś o nowy kod w aplikacji.","pairing-disabled":"Parowanie jest wyłączone. Odśwież stronę.","pairing-unavailable":"Parowanie jest niedostępne. Sprawdź aplikację na komputerze."
    }
  };
  let locales=[{code:"en",nativeName:"English (United States)",region:"neutral"},{code:"pl",nativeName:"Polski",region:"PL"}];
  resources.en.followApp="Follow app";resources.en.browserLanguage="Browser language";
  resources.pl.followApp="Z aplikacji";resources.pl.browserLanguage="Język przeglądarki";
  Object.assign(resources.en, {
    admissionResult: "Added to queue ({0}). Duplicates skipped ({1}).",
    admissionNone: "Nothing was added. Duplicates skipped ({0}).",
    readinessHeading: "Download readiness",
    readinessActive: "Active jobs",
    readinessStorageClear: "No storage block reported",
    readinessReady: "Download engine ready",
    readinessPreparing: "Preparing download engine",
    readinessDegraded: "Download engine ready with limitations",
    readinessFailed: "Download engine needs attention",
    readinessYes: "Ready",
    readinessNo: "Unavailable",
    readinessReadOnly: "Queue storage is blocked.",
    readinessDiskFull: "The drive is full.",
    readinessLowSpace: "Not enough free space for the estimated operation and reserve. Free space or change the output/temporary folder, then choose Resume queue.",
    readinessDirectory: "Storage unavailable",
    readinessPersistence: "Paused because storage is unavailable; recovery files were preserved.",
    readinessPaused: "Queue paused",
  });
  Object.assign(resources.pl, {
    admissionResult: "Dodano do kolejki ({0}). Pominięte duplikaty ({1}).",
    admissionNone: "Nic nie dodano. Pominięte duplikaty ({0}).",
    readinessHeading: "Gotowość pobierania",
    readinessActive: "Aktywne zadania",
    readinessStorageClear: "Brak zgłoszonej blokady magazynu",
    readinessReady: "Silnik pobierania gotowy",
    readinessPreparing: "Przygotowywanie silnika pobierania",
    readinessDegraded: "Silnik gotowy z ograniczeniami",
    readinessFailed: "Silnik pobierania wymaga uwagi",
    readinessYes: "Gotowe",
    readinessNo: "Niedostępne",
    readinessReadOnly: "Zapis kolejki jest zablokowany.",
    readinessDiskFull: "Brak miejsca na dysku.",
    readinessLowSpace: "Za mało miejsca na szacowany rozmiar operacji i rezerwę. Zwolnij miejsce lub zmień folder docelowy/tymczasowy, a następnie wybierz Wznów kolejkę.",
    readinessDirectory: "Dysk niedostępny",
    readinessPersistence: "Wstrzymano z powodu niedostępnego storage; pliki do wznowienia zostały zachowane.",
    readinessPaused: "Kolejka wstrzymana",
  });
  Object.assign(resources.en,{queueSearchLabel:"Title",queueStatusLabel:"Status",queueAny:"All",queueQueued:"Queued",queueActive:"Downloading",queueFailed:"Failed",queueCompleted:"Completed",queueFilterApply:"Apply",queuePrevious:"Previous page",queueNext:"Next page",queueNoResults:"No matching downloads"});
  Object.assign(resources.pl,{queueSearchLabel:"Tytuł",queueStatusLabel:"Status",queueAny:"Wszystkie",queueQueued:"W kolejce",queueActive:"Pobieranie",queueFailed:"Niepowodzenie",queueCompleted:"Ukończono",queueFilterApply:"Zastosuj",queuePrevious:"Poprzednia strona",queueNext:"Następna strona",queueNoResults:"Brak pasujących pobrań"});
  Object.assign(resources.en,{priorityLabel:"Priority",priorityHigh:"High",priorityNormal:"Normal",priorityLow:"Low",presetLabel:"Named preset",presetInherit:"Default value",presetNone:"No preset",presetUnavailable:"This preset is unavailable. Select another one."});
  Object.assign(resources.pl,{priorityLabel:"Priorytet",priorityHigh:"Wysoki",priorityNormal:"Normalny",priorityLow:"Niski",presetLabel:"Nazwany preset",presetInherit:"Wartość domyślna",presetNone:"Bez presetu",presetUnavailable:"Ten preset jest niedostępny. Wybierz inny."});
  function match(code){const lower=String(code||"").toLowerCase();return Object.keys(resources).find(key=>key.toLowerCase()===lower)||Object.keys(resources).find(key=>key.split('-')[0]===lower.split('-')[0])}
  function resolve(preference, languages, desktopLanguage="en"){
    if(preference!=="app"&&preference!=="browser"&&preference!=="auto")return match(preference)||"en";
    if(preference==="browser"||preference==="auto")return (languages||[]).map(match).find(Boolean)||"en";
    return match(desktopLanguage)||"en";
  }
  Object.assign(resources.en, {
    "pendingTitle": "Unconfirmed additions",
    "pendingUnknown": "Outcome unknown",
    "pendingRelease": "Clear attempt",
    "pendingCheck": "Have you checked the queue and History on the PC? Clear only this attempt? Nothing will be sent. Adding again may create a duplicate.",
    "pendingExpired": "Key expired. Outcome unknown. Check the queue and History on the PC.",
    "pendingVerify": "Is this the same PC and profile? Retry with the original ID only if you are sure.",
    "pendingUnverified": "Cannot verify the original PC or access. No retry sent.",
    "pendingFull": "Limit reached. Retry an item below or check the queue and History on the PC before clearing one attempt.",
    "pendingRefused": "The host refused this request. Try again later."
  });
  Object.assign(resources.pl, {
    "pendingTitle": "Niepotwierdzone dodania",
    "pendingUnknown": "Wynik nieznany",
    "pendingRelease": "Rozlicz próbę",
    "pendingCheck": "Czy sprawdzono kolejkę i historię na PC? Rozliczyć tylko tę próbę? Nic nie zostanie wysłane. Ponowne dodanie może utworzyć duplikat.",
    "pendingExpired": "Klucz wygasł. Wynik nieznany. Sprawdź kolejkę i historię na PC.",
    "pendingVerify": "Czy to ten sam komputer i profil? Ponów z pierwotnym ID tylko przy pewności.",
    "pendingUnverified": "Nie można potwierdzić zgodności komputera lub uprawnień. Nie ponowiono próby.",
    "pendingFull": "Osiągnięto limit. Ponów wybraną próbę poniżej lub sprawdź kolejkę i historię na PC, a następnie rozlicz jedną próbę.",
    "pendingRefused": "Host odmówił przyjęcia tego żądania. Spróbuj później."
  });
  let preference="app", desktopLanguage="en";
  try{preference=root.localStorage?.getItem("mtdRemoteLanguage")||"app"}catch{}
  // Preserve the previous browser-based Auto for existing users.
  if(preference==="auto")preference="browser";
  if(!["app","browser"].includes(preference)&&!/^[a-z]{2}(?:-[a-z]{2})?$/i.test(preference))preference="app";
  const browserLanguages=()=>root.navigator?.languages||[root.navigator?.language];
  let language=resolve(preference,browserLanguages(),desktopLanguage);
  root.MTDRemoteI18n={resources,resolve,get locales(){return locales},get language(){return language},get preference(){return preference},
    t:key=>resources[language][key]||resources.en[key]||resources[language].failed,
    installCatalog(catalog){
      if(!Array.isArray(catalog?.locales)||catalog.locales.length>64||!catalog.resources)return false;
      const accepted=catalog.locales.filter(locale=>/^[a-z]{2}(?:-[A-Z]{2})?$/.test(locale.code)&&typeof locale.nativeName==="string"&&
        Object.keys(resources.en).every(key=>typeof catalog.resources[locale.code]?.[key]==="string"));
      if(accepted.length!==catalog.locales.length||!accepted.some(locale=>locale.code==="en")||!accepted.some(locale=>locale.code==="pl"))return false;
      for(const locale of accepted)resources[locale.code]={...catalog.resources[locale.code]};
      locales=accepted;language=resolve(preference,browserLanguages(),desktopLanguage);return true;
    },
    setDesktopLanguage(value){desktopLanguage=value;language=resolve(preference,browserLanguages(),desktopLanguage);return language},
    select(value){preference=["app","browser"].includes(value)?value:match(value)||"app";language=resolve(preference,browserLanguages(),desktopLanguage);try{root.localStorage?.setItem("mtdRemoteLanguage",preference)}catch{}return language}};
})(typeof globalThis!=="undefined"?globalThis:this);
