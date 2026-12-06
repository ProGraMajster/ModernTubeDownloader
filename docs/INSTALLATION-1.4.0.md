# Install and upgrade ModernTubeDownloader 1.4.0

The official stable channel and published assets are listed on GitHub Releases. Choose the Windows x64 ZIP and its matching `.sha256` for the same version. [Latest stable release](https://github.com/ProGraMajster/ModernTubeDownloader/releases/latest)

## System requirements

- Windows x64 on an x86-64-v2 or newer processor. The app declares a Windows build 17763 floor. Qualification of the oldest Windows editions, clean installs and v2-only CPUs is incomplete. The application candidate started on Windows 11 24H2 without a global .NET 11 runtime. [Supported .NET editions](https://learn.microsoft.com/en-us/dotnet/core/install/windows) · [CPU baseline](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements)
- The 1.4.0 ZIP supplies its own .NET 11 and ASP.NET Core runtime. You can run the packaged app without installing .NET globally.
- First-time managed tool setup, online updates and provider downloads need network access. The app can start offline. Windows App Runtime is optional for the corresponding notification integration.

## Install

1. Compare the ZIP's computed SHA-256 with the value in its companion file. PowerShell can show the hash with `Get-FileHash -Algorithm SHA256 <zip-path>`. Obtain both files from the same official release.
2. Extract the complete archive to a writable folder and run `ModernTubeDownloader.exe`. Retain the helper directories and DLLs.
3. Follow setup or use the existing profile. Finish initial yt-dlp, FFmpeg and Deno setup before downloading or recording.

## Upgrade and recover

Use the stable updater from Settings for an ordinary upgrade. For a side-by-side upgrade, close the app and tray, wait for the installer to finish and copy the profile to a backup. The default profile is `%LOCALAPPDATA%\ModernTubeDownloader`. A configured `MODERNTUBEDOWNLOADER_DATA_ROOT` takes precedence.

Extract the verified ZIP into a new writable directory. Launch it under the same Windows account and with the intended profile. Check settings, History, Batch sessions and the queue before changing shortcuts. Optional browser and autostart registration may need to be pointed at the new location.

If the updater reports partial or unknown recovery, retain the previous installation and the recovery journal. Use the complete side-by-side extraction and follow the recovery instructions before resuming the old installation. [Updater and recovery](../UPDATES.md)
