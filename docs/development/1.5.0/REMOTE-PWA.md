# ModernTubeDownloader Remote · PWA

## Instalacja i używanie

1. Włącz Web Remote na komputerze. Wybierz stały prywatny adres i port, włącz
   uwierzytelnianie i skonfiguruj HTTPS zgodnie z [instrukcją hosta](../../../WEB_REMOTE.md).
   Otwórz adres na urządzeniu w tej samej zaufanej sieci. Sprawdź odcisk certyfikatu
   na komputerze. Jeśli przeglądarka ostrzega o certyfikacie, przerwij parowanie
   i skonfiguruj zaufanie przed kolejną próbą.
2. W Chrome na Androidzie wybierz w menu instalację aplikacji lub opcję dodania
   jej do ekranu głównego. W Chrome na komputerze użyj ikony instalacji przy adresie
   albo opcji instalacji strony w menu. W Safari na iPhonie otwórz menu udostępniania,
   wybierz dodanie do ekranu głównego i włącz otwieranie jako aplikacji internetowej,
   jeśli ta opcja jest dostępna. Nazwy poleceń zależą od wersji przeglądarki.
3. Otwórz **MTD Remote** z ekranu głównego i sparuj je z komputerem, jeśli pojawi
   się prośba o kod. Instalacja nie przyznaje uprawnień. Gdy przeglądarka nie oferuje
   instalacji, nadal możesz korzystać ze strony w zwykłej karcie.
4. Do odczytu kolejki i wydawania poleceń potrzebne jest połączenie z komputerem.
   Po utracie połączenia sprawdź stan kolejki przed ponownym dodaniem zadania.
   Aplikacja nie wysyła automatycznie poleceń po odzyskaniu sieci.
5. Po aktualizacji zamknij wszystkie karty i okna panelu, a potem otwórz go ponownie
   przy działającym hoście. Zmiana protokołu, adresu lub portu tworzy nowe źródło.
   Sprawdź certyfikat, otwórz nowy adres, sparuj urządzenie i usuń stary skrót.
6. Przed usunięciem aplikacji rozłącz sesję w panelu. Jeśli nie masz już urządzenia,
   unieważnij sesje w ustawieniach komputera. Usuń aplikację w systemie lub przeglądarce
   i wyczyść dane witryny, jeśli chcesz też usunąć zapisane pliki interfejsu.

## Installation and use

1. Enable Web Remote on the desktop, choose a stable private address and port, require
   authentication and configure HTTPS using the [host guide](../../../WEB_REMOTE.md).
   Open the address on the same trusted network. Verify the certificate fingerprint on
   the desktop. Resolve any trust warning before pairing. Plain HTTP on a LAN address
   does not meet the secure installation requirement. Loopback is a same-device
   development exception. [MDN installation requirements](https://developer.mozilla.org/en-US/docs/Web/Progressive_web_apps/Guides/Making_PWAs_installable)
2. On Android Chrome, use the browser's installation menu. In desktop Chrome, use the
   install icon or the page installation command in the sharing menu. On iPhone Safari,
   use Share, add the site to the Home Screen, then enable web-app mode when available.
   Menu labels vary. See [Android Chrome](https://support.google.com/chrome/answer/9658361?co=GENIE.Platform%3DAndroid&hl=en),
   [desktop Chrome](https://support.google.com/chrome/answer/9658361?co=GENIE.Platform%3DDesktop&hl=en)
   and [Safari](https://support.apple.com/guide/iphone/turn-a-website-into-an-app-iph42ab2f3a7/ios).
3. Launch **MTD Remote** from the installed icon. Enter a fresh desktop pairing code
   if prompted. Installation grants no privileges. Use a normal tab if installation
   or service workers are unavailable.
4. Live queue data and actions require a reachable desktop. Check the queue after
   reconnecting before repeating an uncertain submission. The worker keeps no deferred
   commands. Close all Remote tabs and windows, then reopen with the host online to
   pick up a downloaded update.
5. A changed scheme, host or port creates a different origin. Verify its certificate,
   open the new address, pair again and retire the old shortcut. Disconnect before
   uninstalling. If the device is unavailable, revoke sessions at the desktop. Use the
   browser or OS uninstall command and clear site data to remove the cached interface.

## Static resources and updates

The [manifest](../../../ModernTubeDownloader/WebRemote/wwwroot/manifest.webmanifest)
uses `/` for the install identity, launch page and scope within one origin.
[WebRemotePwaIcons](../../../ModernTubeDownloader/WebRemote/WebRemotePwaIcons.cs)
renders the embedded MTD logo as 192 and 512 pixel PNGs. The separate maskable 512 pixel
icon centers 352 pixel artwork on an opaque background. No external image service or
user profile is involved.

The [worker](../../../ModernTubeDownloader/WebRemote/wwwroot/sw.js) accepts exactly
13 public GET URLs. These comprise the homepage, three stylesheets, four scripts,
the public translation catalog, the manifest and three icons. Each install fetch
omits credentials and referrers, bypasses the HTTP cache and refuses redirects.
The host substitutes the SHA-256 revision of the public resources into the worker
template. The HTTP responses must carry the matching `X-MTD-Public-Revision`, the
expected media type and explicit public cache permission. A private, incomplete,
opaque or wrong-generation response fails installation.

Only installation can populate `mtd-remote-shell-<revision>`. The new worker waits
for older controlled windows to close. Activation checks the complete generation
before deleting earlier MTD shell caches. Unrelated caches are preserved. A missing
or invalid entry causes an anonymous network read without a runtime cache write.
API responses, sessions, pairing codes, thumbnails, History, logs, query strings,
explicit credentials, partial requests and all mutations bypass the worker.
It registers no background synchronization or offline replay.

## Qualification for [#122](https://github.com/ProGraMajster/ModernTubeDownloader/issues/122)

| Surface | Evidence and remaining checks |
| --- | --- |
| Static manifest and worker | [Node tests](../../../ModernTubeDownloader.Tests/WebRemotePwa.test.cjs) execute the embedded worker with simulated CacheStorage, fetch and lifecycle events. Run `node --test ModernTubeDownloader.Tests/WebRemotePwa.test.cjs`. |
| Isolated Chrome | `fix4.trx` includes the live Kestrel worker test. The browser loaded exactly 13 public entries, rejected an invalid code, paired, blocked offline submission, reloaded offline, negotiated after reconnect, logged out and received 401. The test registered the worker explicitly on HTTP loopback. The product registers only under secure HTTPS. No OS trust changes or installed-client result. |
| Desktop browser | Verify install eligibility on a trusted origin, installed standalone launch, keyboard access, update handoff, reconnect and uninstall. |
| Physical Android Chrome | Verify the trusted certificate, installed launch, mask crop, portrait and landscape, safe areas, input keyboard, offline state and restart. |
| iOS Safari and other Android browsers | Device checks pending. Use the browser tab when installation is unavailable. |

For browser qualification, inspect the network and Cache Storage in an isolated profile.
Check the 13 public entries, then pair, request thumbnails and browse multiple queue and
LIVE pages. Verify the cache still contains exactly the same URLs. Disconnect the network,
relaunch, check that private data is hidden and mutations are disabled, then reconnect
and confirm zero deferred POSTs. Test rejected pairing, logout and host-side revocation,
including offline relaunch. Check that a failed update leaves the previous shell usable
and that a complete update retires the prior generation. Record installed mode and actual
device results separately from automated fixtures.

To repeat the browser case, set `MTD_PWA_BROWSER` in the test process to the
absolute path to Chromium and run `dotnet test ModernTubeDownloader.Tests -c Release --filter Fixture=PwaBrowser`
with Node available. Only a temporary profile and synthetic Kestrel session are used.
The normal [headless run](../../../scripts/Test-WebRemoteHeadless.cjs) uses a separate
synthetic server for mobile layouts, reconnect and keyboard paths.
