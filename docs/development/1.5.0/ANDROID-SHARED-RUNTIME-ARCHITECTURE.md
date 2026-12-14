# Android shared runtime architecture

`ModernTubeDownloader.Android.Runtime` is an Android-targeted library consumed by the ModernFormsNext Alpha and the native diagnostic PoC. The Alpha's application object owns its runtime session for the process lifetime. The PoC uses the same session and keeps its native Android diagnostic UI. Each APK retains its package identifier, private storage, content-provider authority and session state.

| Layer | Responsibility |
|---|---|
| ModernTubeDownloader.Core | Media metadata, availability and subtitle projections, format selection, typed option resolver, catalog schema and diagnostic reasons |
| Android runtime | Manifest and hash verification, private preparation, version and embedded EJS challenge checks, typed Android capability profile, JSONL protocol, process supervision, FFprobe, verified-output grants |
| Android Alpha | ModernFormsNext navigation, application lifetime, input validation feedback, metadata and format presentation, thumbnail ownership, one current-operation view, Android chooser |
| Runtime PoC | Native diagnostic control surface, generated media fixture, worker-lifetime suite and redacted diagnostic report |

Both executables import `RuntimePackaging.targets` and package a single ABI from the same output of `scripts/Prepare-AndroidRuntimePoc.py`. The historical script filename remains a build entry point. The script reuses the Stage 2C input hashes, verifies the yt-dlp parser used to generate the Android subset and builds the moved native worker. The two apps can consume identical prepared bytes. The runtime validates native libraries and the catalog on process initialization. On first preparation it verifies the bundled ZIP, enforces entry and expansion limits and checks the canonical extraction path. It writes the completion marker after extraction. On warm starts it checks the marker and critical payload entry points, then repeats the executable version and EJS readiness checks. The verified byte count is lower on a warm start because the private payload is reused.

The managed launcher creates Java `ProcessBuilder` on a dedicated thread and keeps that thread alive through child reap. The native worker sets its process group and `PR_SET_PDEATHSIG`. Managed code accepts the handshake only when the operation ID, PID, PPID, expected launcher TID and live group match. Cancellation and deadline expiry terminate the verified group. The JSONL receipts distinguish a requested stop, timeout, normal exit and an unexpected worker exit. The protocol keeps yt-dlp output and stderr out of the diagnostics stream. [Stage 2C.2 investigation](ANDROID-EXIT-137-INVESTIGATION.md)

The shared session admits one operation at a time and publishes state snapshots. Each executable launches the runtime in its own sandbox. Only a verified media leaf with a matching completion marker can be served by its nonexported, read-only provider. The provider grants a single selected file to an Android chooser. [Android secure file sharing](https://developer.android.com/training/secure-file-sharing/share-file)

## Reproduce the local build

```powershell
py -3.10 scripts/Prepare-AndroidRuntimePoc.py --abi x86_64 --input $inputs --output $prepared --ndk $ndk --fixture-ffmpeg $hostFfmpeg
dotnet build ModernTubeDownloader.Android/ModernTubeDownloader.Android.csproj -c Release -r android-x64 -m:1 `
  /p:UseSharedCompilation=false "/p:AndroidPreparedRuntime=$prepared" "/p:AndroidSdkDirectory=$sdk" "/p:JavaSdkDirectory=$jdk"
```

For ARM64 use `arm64-v8a` with the preparer and `android-arm64` with MSBuild. Build the PoC by pointing the same command at its project. The Android projects remain independent of the Windows solution. The fixtures and third-party notices travel with the shared payload. Alpha accepts public HTTPS input through the product UI. The built-in fixture modes are invoked by the PoC diagnostic controls.
