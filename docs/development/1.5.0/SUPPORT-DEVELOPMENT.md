# Voluntary support in 1.5.0

The only destination is `https://ko-fi.com/programajsterofficial`. No app data, query string or tracking parameters are added. Opening the page is optional. No installation, update, startup or download depends on it.

- In Classic and Modern Dashboard, open Help or About from the command palette. The dashboard also has sidebar entries. Choose **Support development** (**Wesprzyj rozwój** in Polish), or press **Ctrl+K**, search for **Ko-fi** and press **Enter**. A customized palette shortcut also works.
- In the Web Remote dashboard, find **About** below the add-media form. The button opens a separate tab on user activation. The script detaches the opener before navigation and the page sets a no-referrer policy. It never requests Ko-fi as an asset.
- If the browser cannot open, choose **Copy address** or dismiss the Windows dialog. Web Remote shows a selectable address for manual copying when clipboard access is unavailable. LAN connections require HTTPS and pairing.

## Verification on 2026-12-24

| Scope | Procedure from the repository root | Result |
| --- | --- | --- |
| Windows Release | `dotnet test ModernTubeDownloader.Tests -c Release --filter FullyQualifiedName~SupportDevelopment` | All 8 support cases passed in the integrated run recorded in `%TEMP%/MTD-1.5.0-Stage3W-Q1/joint1.trx`. The wider run had one separate remote contract failure and one skipped test. |
| Web Remote | `node --test ModernTubeDownloader.Tests/WebRemote*.test.cjs` | 40 passed, including 4 support tests. All 16 catalogs match Windows, including static fallback checks for English and Polish. |
| Headless Chrome 159 | `node scripts/Test-WebRemoteHeadless.cjs "C:\Program Files\Google\Chrome\Application\chrome.exe"` | Button and panel fit 320, 360, 390 and 430 CSS pixels. Keyboard activation, synthetic click rejection, blocked window, explicit copy and focus return passed. |

Windows TestHost exercised both shells, Help and About, palette cancellation, keyboard and pointer input, OS cancellation, browser failure and clipboard consent. The Help layout checks cover 16 languages, light and dark themes and 100%, 150% and 200% text. They check button width, icon and foreground contrast against state colors and gradient stops. Both platforms use recorders for navigation and clipboard writes. No payment site or real clipboard was used.

## Remaining field checks

On an isolated Windows profile, check the focused button and visible text in both shells while moving the window between monitors, including 225% DPI with 200% text. On an installed mobile PWA, verify touch, screen-reader identification and return to the dashboard. Use an intercepted external navigation, expect exactly the fixed URL once on activation and no navigation on dismissal. Do not complete a transaction. Native browser association, physical devices, installed PWA behavior and the independent Android app remain outside the automated evidence above.
