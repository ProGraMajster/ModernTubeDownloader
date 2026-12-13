# Android JavaScript and EJS

The APK bundles EJS 0.9.0 from its verified Python wheel and QuickJS-ng 0.18.0 from upstream commit `d7215b0ad3fc2c562e8317fd9bca058fd4863804`. NDK r30 builds the actual upstream QuickJS-ng CLI for the selected ABI. yt-dlp is configured with the packaged QuickJS path and local scripts. Remote components, plugin discovery and runtime updates are disabled. [yt-dlp EJS guide](https://github.com/yt-dlp/yt-dlp/wiki/EJS) · [EJS 0.9.0](https://github.com/yt-dlp/ejs/releases/tag/0.9.0) · [QuickJS-ng 0.18.0](https://github.com/quickjs-ng/quickjs/releases/tag/v0.18.0)

| Candidate | Integration and trade-offs |
| --- | --- |
| QuickJS-ng | Selected. MIT-licensed C source, direct NDK build and current EJS-supported version. One small CLI process per challenge batch with no Android Java dependencies. |
| QuickJS upstream | Eligible with a supported recent release and the same CLI interface. A separate NDK port, size and performance comparison would be required to switch. |
| Deno | Already used on Windows. The Android PoC has no validated packaged Deno variant. Carrying its runtime and broader dependency/permission surface would add maintenance and package cost. |
| Node and Bun | Supported by yt-dlp on relevant platforms. No Android-specific package or on-device qualification was selected for this proof. Their higher integration scope is unnecessary for the included local EJS scripts. |

The startup test calls the real pinned `QuickJSJCP` provider. It obtains the bundled EJS core and library through the upstream provider's version and hash checks, builds the normal EJS request, launches packaged QuickJS-ng with the generated script file, and checks the structured response for an original deterministic signature challenge with Unicode input. This proves EJS execution with the actual yt-dlp provider. The synthetic preprocessed player isolates it from live provider behavior. Physical and internet-source evidence is tracked independently.

[Pinned provider implementation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/extractor/youtube/jsc/_builtin/quickjs.py) · [Test instructions](ANDROID-RUNTIME-POC-TESTING.pl.md)
