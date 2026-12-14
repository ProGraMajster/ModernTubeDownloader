# Android framework issues from Alpha A

| Observation | Attribution and next evidence |
|---|---|
| libHarfBuzzSharp.so built for 4 KiB load alignment | Confirmed in both Android binaries from the transitive 7.3.0.1 native assets and reported as XA0141 by the .NET 11 Android workload. Existing rendering issue #419 already covers the Android page-size dependency review. |
| Clipboard | The application uses an Android text clipboard read on the explicit Paste action. The general clipboard abstraction remains tracked by #57. |
| IME geometry and system UI | The framework supplies the canonical text bridge, and the Alpha host uses Android AdjustResize and fitted geometry. The general occlusion service is #402 and configurable bar appearances are #496. |
| Accessibility | The Android virtual accessibility tree can be inspected with UI Automator. Spoken TalkBack, hardware/vendor-specific input and full safe-area coverage require further native testing, tracked under #59 and the app's Android qualification issues. |
| Scroll timing | The x86_64 software/emulator run showed janky frames with a bounded realized list. A comparison on a physical device is needed to distinguish app geometry and software emulation from a backend issue. Shared scroll qualification is tracked in #454. |
| ReadyToRun/trimming | Core JSON reflection warnings belong to ModernTubeDownloader.Core. They are tracked as an Alpha B integration concern. The tested host candidate uses an untrimmed embedded assembly store. |

### Reproduce the native alignment finding

Build the standalone app or a minimal net11.0-android project referencing the published ModernFormsNext 1.12.1 Android package on .NET Android workload 37.2.29. Select a single ABI. Run the package verifier and examine libHarfBuzzSharp.so, or inspect its PT_LOAD headers with llvm-readelf. For 16 KiB compatibility every PT_LOAD alignment must be at least 16,384, with aligned addresses and file offsets. The actual dependency's minimum is 4,096. A regression should inspect both Android ABIs and install the released package on a device with an actual 16 KiB kernel.

The existing framework issues cover the package and platform work. The application-specific layout and dynamic accessibility labels were handled in the Alpha app. [#419](https://github.com/ProGraMajster/ModernFormsNext/issues/419) · [#57](https://github.com/ProGraMajster/ModernFormsNext/issues/57) · [#402](https://github.com/ProGraMajster/ModernFormsNext/issues/402) · [#496](https://github.com/ProGraMajster/ModernFormsNext/issues/496) · [#59](https://github.com/ProGraMajster/ModernFormsNext/issues/59)
