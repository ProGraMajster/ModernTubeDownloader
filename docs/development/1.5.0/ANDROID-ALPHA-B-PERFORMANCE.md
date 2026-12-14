# Android Alpha B performance

The x86_64 API 34 AVD used a 4 KiB kernel, 1080 × 1920 display, 420 dpi and SwiftShader. Alpha A and B started on the same AVD. These are bounded observations with different runtime state, process scheduling and memory pressure.

| Metric | Alpha A | Alpha B |
|---|---:|---:|
| Signed x86_64 APK | 45,471,052 B | 93,428,435 B |
| Signed ARM64 APK | 43,181,421 B | 88,619,812 B |
| Reported cold Activity launch, signed A-to-B upgrade run | 1,584 ms | 1,654 ms before runtime readiness |
| Main-process PSS near initial Activity launch | 253,281 KiB | 308,951 KiB during first preparation in an integration build |
| Main-process PSS during starting transfer | — | 282,711 KiB |
| Worker PSS / RSS during starting transfer | — | 70,244 / 72,676 KiB |
| Main-process PSS after verified M4A | — | 290,908 KiB |

APK deltas are 47,957,383 B for x86_64 and 45,438,391 B for ARM64. The final signed upgrade measured 1,476 ms for first extraction and verification of 91,304,930 bytes. An earlier integration run measured 3,970 ms on first preparation, 2,165 ms for warm package verification and 2,661 ms in the readiness worker. Its direct-media analysis worker reported 2,239 ms and 61,800 KiB PSS. PSS varied with activity and swap. There is no comparable series of repeated cold samples.

The worker publishes transfer progress at most every 250 ms, plus phase changes. One pending dispatcher callback reads the most recent snapshot. The slow PoC fixture recorded actual bytes and speed before cancellation. In Alpha the HTTPS sample completed on the standard emulator network, and throttled attempts kept the UI responsive to navigation and cancellation. The active Alpha captures show the transfer state before a byte sample arrived. These observations do not measure callback-to-paint latency.

## CollectionView

The Alpha B diagnostic ran the same synthetic collection mechanism as Alpha A with a slightly taller viewport. The B run used three consecutive binds, one swipe and the sixteen-update exercise on the largest dataset. The A baseline used four swipes at each size. Timings reflect both input and rendering work.

| Rows | Alpha A bind | Alpha B bind | Alpha B realized on bind |
|---:|---:|---:|---:|
| 100 | 136.0 ms | 112.6 ms | 4 |
| 1,000 | 40.3 ms | 31.8 ms | 10 |
| 10,000 | 38.1 ms | 34.3 ms | 10 |

At 10,000 rows, Alpha B ended the update exercise with 10 realized row controls, 13 created and 52 reuses. The exercise took 1,627.1 ms. The B sample contained 38 frames, with 37 classified as janky and a 117 ms median. The A results were also poor on this software-rendered AVD. These runs cannot attribute a regression to ModernFormsNext or predict physical frame time. Match the exact gesture and device conditions for physical Alpha A/B comparison. [Alpha A baseline](ANDROID-ALPHA-PERFORMANCE.md) · [ModernFormsNext #454](https://github.com/ProGraMajster/ModernFormsNext/issues/454)
