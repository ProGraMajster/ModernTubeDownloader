# Android queue performance

The measurements used the existing x86_64 API 34 AVD with a 4 KiB kernel, 1080 × 1920 display, 420 dpi and SwiftShader. The qualification build inserted synthetic records into isolated SQLite databases and bound the production queue list projection. It used the real app process and recycling controls without starting download jobs for synthetic data. Writes used one outer batch transaction. Read timing includes decoding immutable job snapshots. Initial container counts came from ModernFormsNext virtualization.

| Synthetic records | SQLite batch write | SQLite read and decode | Initially realized / created | Frames / janky | Median / p95 | App PSS after swipes |
|---:|---:|---:|---:|---:|---:|---:|
| 100 | 66 ms | 7 ms | 7 / 7 | 22 / 22 | 150 / 150 ms | 337,321 KiB |
| 1,000 | 470 ms | 58 ms | 7 / 7 | 22 / 22 | 150 / 150 ms | 346,313 KiB |
| 10,000 | 4,912 ms | 402 ms | 7 / 7 | 36 / 32 | 81 / 101 ms | 377,643 KiB |

Each frame sample followed a gfxinfo reset and four 300 ms swipes. The app retained only seven realized containers at each initial bind. This count includes viewport caching. Alpha B initially realized 4, 10 and 10 controls on its separate synthetic view. That viewport and its row heights differed. The Alpha B benchmark recorded 37 of 38 frames as janky on the same graphics configuration. Neither series isolates frame costs on physical hardware. [Alpha B baseline](ANDROID-ALPHA-B-PERFORMANCE.md) · [ModernFormsNext scrolling qualification #454](https://github.com/ProGraMajster/ModernFormsNext/issues/454)

The runtime still coalesces transfer notifications to roughly four per second. The UI schedules one dispatcher callback, applies the most recent matching attempt and updates the realized row. State changes update the indexed list through stable JobId mappings. Filter changes can replace the projection once. Known byte totals drive a real progress bar. Totals and speeds refer to the current worker transfer and may reset for another stream. Unknown totals remain labeled unknown. No database write or collection rebuild occurs per progress callback.

The developer watchdog test observed seven progress samples over a seven-second healthy window with a three-second inactivity setting, then timed out an idle worker at the same three-second limit. This time-scaled test verifies progress renewal and inactivity expiry. Long-duration physical qualification remains a later gate.
