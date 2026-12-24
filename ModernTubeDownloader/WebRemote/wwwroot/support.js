"use strict";
(() => {
  // Keep the existing EN/PL fallback usable if the public language catalog is unavailable.
  Object.assign(MTDRemoteI18n.resources.en, {
    navAbout: "About", supportAction: "Support development",
    supportFailed: "Could not open the browser. Copy the address below.", supportCopy: "Copy address"
  });
  Object.assign(MTDRemoteI18n.resources.pl, {
    navAbout: "O aplikacji", supportAction: "Wesprzyj rozwój",
    supportFailed: "Nie udało się otworzyć przeglądarki. Skopiuj poniższy adres.", supportCopy: "Kopiuj adres"
  });

  const url = "https://ko-fi.com/programajsterofficial";
  const action = document.getElementById("supportAction");
  const fallback = document.getElementById("supportFallback");
  const address = document.getElementById("supportUrl");
  action.addEventListener("click", event => {
    if (!event.isTrusted) return;
    let tab;
    try {
      // Opening the empty tab first lets us detect popup blocking and detach
      // the opener before navigation. The page also uses no-referrer.
      tab = window.open("", "_blank");
      if (tab && !tab.closed) {
        tab.opener = null;
        tab.location.replace(url);
        fallback.hidden = true;
        return;
      }
    } catch {
      try { tab?.close(); } catch { /* The browser may already have severed the tab handle. */ }
    }
    address.value = url;
    fallback.hidden = false;
    address.focus();
    address.select();
  });
  document.getElementById("supportCopy").addEventListener("click", async event => {
    if (!event.isTrusted || fallback.hidden) return;
    try {
      await navigator.clipboard.writeText(url);
      fallback.hidden = true;
      action.focus();
    } catch {
      // Plain LAN HTTP and denied clipboard permission still allow manual copying.
      address.focus();
      address.select();
    }
  });
})();
