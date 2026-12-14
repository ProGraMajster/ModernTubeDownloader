# Android artifact publication

Each attempt has a private workspace keyed by JobId and AttemptId. The runtime fixes the output file name, probes the expected container and required streams, and returns a verified candidate. The queue checks the path, size and digest, syncs file and directory data, then commits the publication intent. A completed file lives under an application-owned directory keyed by JobId.

The publisher moves the prepared file without overwrite on the same filesystem and verifies the resulting bytes. It syncs the destination directories before the terminal SQLite commit. If the process ends after the file exists but before Completed, recovery authenticates the existing final file against the original receipt and commits the same attempt. A mismatch or collision preserves the files. A SQLite transaction covers the record changes and the filesystem move is a separate operation.

The durable output uses Core's `DownloadArtifact` contract. Alpha C publishes one primary result, including embedded subtitles when selected. The remaining sidecar and partial files stay in the attempt workspace for future recovery policy. Removing a queue record leaves the media bytes in place. A subsequent intentional download gets a different JobId and output directory.

View and Share require a completed record, an exact file identity and a size and digest check. The Android provider resolves a fixed media leaf under the app-owned result directory and issues temporary read grants through the system chooser. A missing or changed result can be checked again after restart. Public storage and multi-file publication are future uses of the same receipt boundary. [Android secure file sharing](https://developer.android.com/training/secure-file-sharing/share-file)
