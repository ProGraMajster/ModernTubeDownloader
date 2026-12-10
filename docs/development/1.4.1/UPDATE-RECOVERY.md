# Recover a blocked Windows installation

If ModernTubeDownloader reports that the installation cannot be verified, keep the installation folder, including its hidden `.mtd-update-backup` and journal. Keep the existing profile as well. If the installer is still visibly working, wait for its result before attempting to open the app again. A retry in a working copy can recover an interrupted transaction with valid original-file hashes. A backup from an unfinished older transaction may lack those hashes.

1. Exit ModernTubeDownloader and its updater if they are open. Make a separate backup of the existing profile while the app is closed. Standard installations use `%LOCALAPPDATA%\ModernTubeDownloader`. If you configured `MODERNTUBEDOWNLOADER_DATA_ROOT`, back up that profile instead.
2. Obtain the complete Windows x64 ZIP and its matching `.zip.sha256` file from the same official release. Use the x64 application archive. [Official releases](https://github.com/ProGraMajster/ModernTubeDownloader/releases)
3. Check that the ZIP matches the published SHA-256 before extraction. Use the actual downloaded filenames.

   ```powershell
   $zip = 'C:\Downloads\ModernTubeDownloader-<version>-win-x64.zip'
   $expected = ((Get-Content -Raw -LiteralPath "$zip.sha256").Trim() -split '\s+')[0]
   if ($expected -notmatch '^[0-9a-fA-F]{64}$' -or
       (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expected) {
       throw 'The downloaded ZIP does not match the published checksum.'
   }
   ```

4. Extract the entire ZIP into a new, empty, writable directory. Launch `ModernTubeDownloader.exe` from that directory with the usual account. Keep the desktop shortcut and startup path pointed at the new executable only after confirming that it opens the expected History, Queue and Batch sessions.
5. If Batch flags a damaged session, open Batch Recovery, inspect the reason and export the verified rows to a separate file if that option is available. The recovered export does not authorize reassignment of existing jobs.

Keep the original installation and profile backup until the new copy is verified. For a support request use the app's sanitized diagnostic export and the relevant operation code. The installer's result and diagnostic records can distinguish a checksum failure, installation lock, rollback and restart failure.

For the original field failure, first collect the prior and intended versions, Windows build, local timestamp with time zone, last visible update step, message, free space and drive type. Preserve the stopped source installation and the corresponding profile's Updates directory. The useful files, when present, are `.mtd-update-backup/journal.json`, any write markers and backup hashes, the update state, the matching runner's result and sanitized diagnostics. Include the attempted archive's SHA-256 if the ZIP still exists. Keep private paths, raw request arguments, account details and the complete profile local. Share the sanitized ZIP privately first. If more evidence is necessary, share only relevant redacted values from those preserved files.

If the earlier installation or runner artifacts are unavailable, record which evidence is missing and proceed with the remaining candidate checks on the isolated installation. Preserve any surviving originals. A newly reproduced unsafe recovery has its own release impact. The absence of evidence about the historical incident does not by itself block the release. [Polish checklist and reporting template](USER-TESTING.pl.md)
