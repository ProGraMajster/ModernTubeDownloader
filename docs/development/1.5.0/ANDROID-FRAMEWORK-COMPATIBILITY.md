# Android Alpha framework and packaging

The NuGet graph comes from the Android project's restored assets, and the native results come from the APK's ZIP entries and ELF program headers. The Windows solution remains independent. Alpha A does not build the Runtime PoC.

| Selection | Observed project or package behavior |
|---|---|
| ModernFormsNext 1.12.1 | Managed library asset net10.0. |
| ModernFormsNext.WindowKit.Backend.Android 1.12.1 | net10.0-android36.0 .NET assembly and Android AAR selected by the net11.0-android project. A real Form ran on API 34. |
| SkiaSharp, SkiaSharp.Views and SkiaSharp.NativeAssets.Android 3.119.2 | Actual software renderer and libSkiaSharp.so packaged in the selected Android ABI. |
| SkiaSharp.HarfBuzz 2.88.7 and HarfBuzzSharp 7.3.0.1 | The resolved HarfBuzzSharp.NativeAssets.Android 7.3.0.1 supplies libHarfBuzzSharp.so. That binary has 4 KiB load alignment. The Android workload emits XA0141. |
| System.Drawing.Common 10.0.10 and System.Formats.Nrbf 10.0.10 | Managed compatibility dependencies resolved through the framework graph. The Alpha UI uses ModernFormsNext and SkiaSharp for rendering. The app does not load or reimplement Windows drawing services. |
| Release test package | .NET 11 Android workload 37.2.29 with CoreCLR, embedded managed assembly store, no fast deployment. ReadyToRun and trimming are both disabled in this candidate. |
| Separate trimming and ReadyToRun probe | x86_64 Release construction with partial trimming and ReadyToRun completed. IL2026 points to the shared metadata reader and option catalog's JSON deserializers. Runtime qualification of that separate probe and Alpha B JSON flows remains open. NativeAOT and full trimming are different gates. |

With the .NET 11 CoreCLR Android runtime, explicitly setting the historical RunAOTCompilation property to false produced XA1044. The project expresses the candidate setting with PublishReadyToRun=false. The probe uses PublishTrimmed=true, TrimMode=partial and PublishReadyToRun=true explicitly. [Android build properties](https://learn.microsoft.com/dotnet/android/building-apps/build-properties)

The artifact check uses aapt, apksigner, zipalign and the repository's Alpha verifier. It inspects actual ABI directories, native loader alignment and managed assemblies in the APK store. The HarfBuzz library prevents the packages from passing static 16 KiB ELF qualification. A successful archive alignment check does not repair the ELF program headers. The API 34 x86_64 emulator reports a 4,096-byte runtime page size. Physical ARM64 and actual 16 KiB execution are separate pending qualifications. [Android 16 KiB guidance](https://developer.android.com/guide/practices/page-sizes) · [Framework dependency tracker](https://github.com/ProGraMajster/ModernFormsNext/issues/419)
