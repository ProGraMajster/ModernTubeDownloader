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
| EJS | Bundled EJS and QuickJS-ng, direct provider smoke | The real EJS solver verifies a deterministic challenge. Live extractor availability is independent. |
| Publication | App-private artifact and read-only content URI | File viewer/share consent or exported diagnostic receipt. |
| Platform and other routes | Android API 29 minimum, arm64-v8a release candidate and x86_64 emulator variant. | APK signatures, static alignment and actual execution are separate gates. LIVE, playlist queueing, raw options, login, Remote and updates are outside this project. |

[Platform report](STAGE-2C-REPORT.md#validation) · [Shared option contract](YTDLP-EXECUTION-CONTRACT.md)
