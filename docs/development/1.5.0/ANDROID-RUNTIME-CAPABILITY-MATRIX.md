# Android runtime capability matrix

The Android tuple is signed into the APK. The manifest binds the version of CPython, FFmpeg/FFprobe, QuickJS-ng, EJS and yt-dlp, the ABI, the packaged component hashes and the exact Android parser facts. The adapter verifies inputs and attaches the reported Android API level to its local profile. Neither Stage 2B's Windows binary SHA nor Windows functional results enable anything in this profile.

| Route | Supported PoC shape | Required evidence |
| --- | --- | --- |
| Metadata and formats | Single VOD, trusted HTTPS input, typed Core metadata and list of bounded format IDs | Actual app metadata response and Unicode. External sites remain per-source. |
| `--format` / `-f` | One listed ID or a pair from Core's automatic selector | FFprobe video-only choice and merged output. Arbitrary selector expressions are outside the UI. |
| `--extract-audio`, `--audio-format` | Audio-only M4A | AAC audio stream, no video. |
| `--merge-output-format`, `--remux-video` | MP4 for a selected stream pair, MKV for the subtitle test | FFprobe container and component streams. |
| `--write-subs`, `--sub-langs`, `--sub-format`, `--convert-subs`, `--embed-subs` | Existing manual English track, SRT output and MKV embedding | Unicode SRT and actual `subrip` stream. Automatic captions and general upstream language/format grammar need separate policy and evidence. |
| Progress, cancel and retry | Single foreground operation, periodic byte/speed events, process group cancellation and later new invocation | A throttled fixture must transfer bytes then cancel without a verified final file. |
| EJS | Bundled EJS and QuickJS-ng, direct provider smoke and reviewed YouTube proof | Synthetic readiness and separate live extraction both passed on the physical candidate. The selected live source yielded a positive local package solve receipt and verified output. Evidence is specific to the source, runtime and platform. |
| Publication | App-private artifact and read-only content URI | File viewer/share consent or exported diagnostic receipt. |
| Platform and other routes | Android API 29 minimum, arm64-v8a release candidate and x86_64 emulator variant. | APK signatures, static alignment and actual execution are separate gates. LIVE, playlist queueing, raw options, login, Remote and updates are outside this project. |

Stage 2C.1 tracks each route separately for x86_64 emulation, ARM64 translation, physical ARM64 and actual 16 KiB execution. Static package validation and the synthetic EJS solver run have their own acceptance rows. The live source receipt is correlated to its extraction and download. The app allows no remote EJS components. [Stage 2C.1 status matrix](ANDROID-RUNTIME-REGRESSION-REPORT.md) · [Platform report](STAGE-2C-REPORT.md#validation) · [Shared option contract](YTDLP-EXECUTION-CONTRACT.md)
