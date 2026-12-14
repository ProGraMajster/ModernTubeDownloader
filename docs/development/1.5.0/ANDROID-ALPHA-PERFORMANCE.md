# Android Alpha A performance

The signed x86_64 Alpha ran on the existing API 34 AVD with a 4 KiB kernel, 1080 × 1920 display, 420 dpi, and SwiftShader emulator graphics. ModernFormsNext used its software-rendered Skia surface. The fixture supplied synthetic strings and used the production CollectionView. Each sample bound one dataset, performed four 300 ms swipes, moved selection and viewport to three positions, and replaced the last item sixteen times. The probe recorded creation and reuse counters and queried Android memory and frame statistics for the app process only.

| Synthetic rows | Bind to UI callback | Realized after updates | Row controls created | Reuse counter after updates | Update exercise | Process PSS after sample |
|---:|---:|---:|---:|---:|---:|---:|
| 100 | 136.0 ms | 9 | 12 | 52 | 1,662.7 ms | 276,199 KiB |
| 1,000 | 40.3 ms | 9 | 12 | 69 | 1,622.8 ms | 277,484 KiB |
| 10,000 | 38.1 ms | 9 | 12 | 69 | 2,090.0 ms | 281,934 KiB |

Realized counts include the viewport cache. Created counts are the actual row containers reported by ModernFormsNext. The bind timing includes generating the synthetic rows, assigning the list and the post to the UI dispatcher. Update duration includes intentional pacing of at least 468 ms and dispatcher/layout work. A single bind sample does not establish a scaling curve.

The app's Android gfxinfo classified all sampled swipe frames as janky (23, 18 and 23). Median frame times were 150, 250 and 150 ms. The 95th percentiles were 150, 450 and 150 ms. This run failed a smooth-scrolling expectation on the software-rendered emulator. It does not isolate a framework regression or predict physical frame time. At 10,000 items the container count remained bounded despite the poor frame timing.

The empty History start was 249,868 KiB PSS. After leaving the 10,000-row screen and waiting 1.5 seconds, the app recorded the disposal event and 277,199 KiB PSS. Returning to History produced the normal empty state. PSS includes managed, native and shared resident memory. The process did not return to its initial PSS during this short sample. Longer cache attribution is a separate task.

For comparison with a subsequent framework version, use the same APK configuration, emulator renderer and gestures. Reset Android gfxinfo for this package immediately before the swipes. Capture per-run dumpsys meminfo, framestats and the HISTORY_CASE and HISTORY_DISPOSED events. Keep physical GPU, display refresh rate, Android version and page size as separate dimensions. [Results and artifacts](ANDROID-ALPHA-A-REPORT.md)
