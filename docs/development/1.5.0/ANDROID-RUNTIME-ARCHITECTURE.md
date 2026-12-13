# Android standalone runtime architecture

`ModernTubeDownloader.Android.Runtime.Poc` is a separate `net11.0-android` and C# 15 project. The Android workload is needed only for this project. The desktop solution keeps its existing inputs. The PoC uses native Android widgets, a package ID dedicated to the experiment and the portable Core. The app owns one foreground test operation at a time.

| Boundary | Ownership |
| --- | --- |
| Common intent and decisions | Core supplies local `ExecutionTarget`, operation contracts, metadata and subtitle projections, format selection, availability rules, diagnostic reasons, the capability profile and typed option resolver. |
| Immutable runtime | The signed APK contains the runtime manifest, Python payload, Android parser facts, component inventory and native tools. Startup verifies the catalog and native binaries and verifies the bundled archive before first extraction. Its manifest SHA-256 binds the Android option profile to the exact component tuple. |
| Native worker | Android `ProcessBuilder` starts the packaged PIE from `ApplicationInfo.NativeLibraryDir`. It links the bundled CPython and starts one isolated interpreter per operation. The managed host sends one UTF-8 request and reads bounded JSONL result frames. |
| Media tools | The worker invokes the packaged FFmpeg, FFprobe and QuickJS-ng with argv from the package-managed directory. CPython's signed stdlib assets, including modules loaded through its extension mechanism, are prepared in app-private storage as described by its embedding guide. |
| Lifecycle | Activity recreation reattaches to the foreground session in the app process. The worker starts its own process group. Cancel and timeout kill that group. A Linux parent-death signal covers loss of the Java parent process. Each new operation starts a fresh worker and receives a private directory. |
| Output | The host exposes a verified completed file through a private, read-only content provider with a URI grant for the target viewer or share app. A failed or cancelled attempt never gets the verification marker. Diagnostics export uses the same content-provider boundary. |

Embedding CPython in the UI process could amortize imports. It would also keep native heap state and subprocess ownership tied to the UI lifetime. The per-operation worker provides a bounded failure and cancellation boundary without a production background service. Its cost is measured separately. WorkManager, long user-initiated transfers, durable queue and MediaStore/SAF publication remain part of the production design under #132.

The worker receives only app-composed options and one approved source. External input accepts HTTPS without embedded credentials. Generated test content uses an in-worker loopback server and explicit in-app test commands. The Android profile allows the small set listed in the [capability matrix](ANDROID-RUNTIME-CAPABILITY-MATRIX.md). Authentication, plugins, external raw CLI, paired hosts and runtime downloads are outside this PoC.

[Runtime plan](ANDROID-RUNTIME-POC-PLAN.md) · [Platform adapter contracts](PLATFORM-ADAPTER-CONTRACTS.md) · [Android 10 executable policy](https://developer.android.com/about/versions/10/behavior-changes-10#execute-permission)
