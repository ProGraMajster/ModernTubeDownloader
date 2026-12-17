# Stage 3L — Open video metadata and export shortcuts on Windows

Open **yt-dlp Expert CLI** from the command palette in Classic or Modern Dashboard, then choose **Open video metadata**. The Windows file picker opens a saved MTD video JSON or a supported single-video yt-dlp info JSON. Inspect or copy the title, channel, uploader, video ID, upload date, duration and validated source URL from the read-only preview. The selected file can be moved or renamed independently of the media. A valid preview with an ambiguous, missing or ineligible source explains why shortcut export is unavailable.

Select **.webloc**, **.desktop** or both, choose a local destination, and use **Review shortcuts**. Check the planned paths and canonical URL before choosing **Export shortcuts**. A competing destination file is preserved. The result lists each file separately and **Retry missing shortcuts** reattempts the unsuccessful format at its reviewed path. Opening another input starts a new preview and cancels the previous read.

| Group | Before | After | Qualified Windows effect |
| --- | --- | --- | --- |
| `--load-info-json` | Pending | Managed partial | Inspect approved fields from both JSON sources. The app reads the input as bounded, local data. Full native replay, refresh, credentials and arbitrary extractor output remain outside this route. |
| `--write-webloc-link` | Pending | Managed representative | Write a UTF-8 property list containing a single canonical URL to a newly published file. |
| `--write-desktop-link` | Pending | Managed representative | Write a UTF-8 Desktop Entry with `Type=Link`, one display name and one canonical URL. |

The file reader caps input at 2 MiB, nesting at 32 levels and processing at 160,000 JSON tokens, with an eight-second read and parse deadline. It rejects duplicate keys, playlists and malformed input. The existing public video field representation is shared with the MTD export and the sanitized MKV attachment. The local preview captures only the reviewed facts and canonical watch identity. Extra input fields, including commands, authentication, transient URLs, thumbnails, paths and comments, never become a tool invocation or part of these shortcuts. Native info JSON must name the YouTube extractor, declare public availability and match the YouTube watch or share URL to its video ID. The MTD projection may identify the provider by its supported watch URL and video ID, since its public JSON has no provider or availability flag. The offline check verifies the file's declarations and URL identity. Current source availability is outside this check.

The exporter retains the video ID in the filename even when it shortens a title using the shared Windows naming policy. It stages each shortcut in a fresh private Expert session, writes and verifies the copy on the destination volume, and publishes with a no-replace rename. Desktop Entry text escapes backslash and line controls and uses only the required fields. Each format has its own outcome. Preview and export share the same in-memory representation, so a change to the input after preview cannot redirect approval.

The Expert dialog owns the new admission and no queue record, History entry or archive receipt results. There is no new Web Remote endpoint, automation action, Batch path or preset option. The guarded additional-argument parser now rejects both raw portable shortcut flags and their unambiguous aliases. It already rejects native `--load-info-json`. The built-in VOD `.url` exporter retains its existing output, and Stage 3K jobs retain schema 11 and publication protections.

The starting point was `work/1.5.0` at `e02bd1b754593a15fde07a6f512692381a806ec3`, following `7148c63`, `92197f9` and `abdabd6`. The independent hotfix base remains available at `master` and `v1.4.1`, both resolving to `adb46a5961c69d270e4ed872e0a6cd383981b493`. Build settings use .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1. The audit covered the Stage 3I, 3J.1 and 3K file, execution and recovery contracts, and roadmap issues [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110), [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116), [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119).

| Registry | Before | After |
| --- | ---: | ---: |
| Public groups / names | 250 / 317 | 250 / 317 |
| Integrated | 170 | 173 |
| Partial, included in integrated | 38 | 39 |
| Existing baseline | 32 | 32 |
| Pending | 31 | 28 |
| Unavailable | 17 | 17 |

`--write-link` and `--write-url-link` retain their existing accounting. `--no-force-overwrites` remains pending with its Stage 3K evidence. See the [qualification report](STAGE-3L-QUALIFICATION.md) for native/runtime observations and the limits of Windows creation evidence.
