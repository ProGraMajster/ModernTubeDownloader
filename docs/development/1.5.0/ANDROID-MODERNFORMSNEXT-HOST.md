# ModernFormsNext Android host

Alpha A uses the published ModernFormsNext and ModernFormsNext.WindowKit.Backend.Android packages at exactly 1.12.1. The application targets .NET 11 and Android API 37, with Android 10/API 29 as the minimum. The SDK and documentation archives and installed NuGet cache matched the owner-selected release. The Android package resolves the backend's net10.0-android36.0 asset and the common library's net10.0 asset. [ModernFormsNext release](https://github.com/ProGraMajster/ModernFormsNext/releases/tag/v1.12.1) · [Android backend package](https://www.nuget.org/packages/ModernFormsNext.WindowKit.Backend.Android/1.12.1)

Android creates AlphaApplication before MainActivity. The application initializes AndroidWindowKit using the process application context and opens the minimal UI preferences. MainActivity derives from AndroidWindowActivity. The backend attaches its Activity host, then calls OnStartApplication once. This method constructs one Form and calls ModernFormsNext.Application.Run. The marker after Run returned confirmed that the Android-owned main loop remains the event loop. There is one control tree and no app-owned UI thread.

The backend owns popup and modal Back dispatch before a close request on the main Form. The Form uses that cancellable request to leave a detail screen, return to Home or move the task to the background on Home. Content and the live URL draft belong to the process Form. The Activity sends lifecycle notifications without constructing replacement controls. Persistent state includes the selected tab, theme and language. The next process reconstructs its page from those values. [Pinned Android windowing guide](https://github.com/ProGraMajster/ModernFormsNext/blob/v1.12.1/docs/android-windowing.md)

The navigation bar reflows from the bottom in portrait to the trailing edge in compact landscape. Normal host geometry comes from the fitted Android content view. The Activity uses AdjustResize when the IME is visible, and the shorter client area remains scrollable. Text uses a bounded Android system font-scale preference, and text-heavy page rows expand for larger text. Surface size, orientation, insets and host generation are available in diagnostics.

The Android project is an independent build entry point. The Windows solution does not include it or reference its SDK. The main and Runtime PoC package IDs, lifecycles, signing keys and APKs are separate.

## Repeat the standalone build

Use the installed SDK, JDK and a dedicated output directory. Set one runtime identifier per distributable to avoid a combined APK.

    dotnet build ModernTubeDownloader.Android -c Release -r android-x64 /p:RuntimeIdentifiers=android-x64 --artifacts-path $out "/p:AndroidSdkDirectory=$sdk" "/p:JavaSdkDirectory=$jdk" -m:1
    dotnet build ModernTubeDownloader.Android -c Release -r android-arm64 /p:RuntimeIdentifiers=android-arm64 --artifacts-path $out "/p:AndroidSdkDirectory=$sdk" "/p:JavaSdkDirectory=$jdk" -m:1

Sign each unsigned APK using the local Alpha test key outside Git and Android SDK apksigner. Use the same key for local upgrades. The installed package includes the managed assembly store and the runtime it needs. Keep binlogs and inspection beside the test artifacts. [Package qualification](ANDROID-FRAMEWORK-COMPATIBILITY.md)
