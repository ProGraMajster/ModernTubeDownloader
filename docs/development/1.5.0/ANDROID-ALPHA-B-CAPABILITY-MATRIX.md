# Android Alpha B capability matrix

| Route | Alpha B behavior | Qualification boundary |
|---|---|---|
| Packaged CPython, yt-dlp, QuickJS-ng/EJS, FFmpeg and FFprobe | Prepares from the signed APK and verifies manifest-linked hashes, versions and an EJS challenge | Live extractor outcomes remain source-dependent |
| Credential-free HTTPS, single on-demand source | Analyze into Core metadata; show title, author/channel, duration, source, thumbnail when bounded and available; reject unsupported schemes and playlists | No credentials, account workflows, live capture or playlist jobs |
| Automatic video and stream merging | Core ranking plus the Android direct-media fallback; split streams merge to MP4 and must pass stream validation | Controlled H.264/AAC merge fixture; codec compatibility remains source-dependent |
| Exact format | Selection must be present in current analysis and valid for the chosen route; video-only stays video-only | Format IDs are passed as typed values, with no arbitrary selector or CLI editing |
| Audio extraction | Automatic or specific audio-bearing format, AAC-only M4A verified by FFprobe | No arbitrary audio codec/bitrate settings |
| Authored English subtitles | Download, convert to SRT and embed in MKV when an English authored track is available | PoC shared adapter fixture; automatic captions, language selection and other containers remain deferred |
| Transfer and post-processing | Bytes, total when supplied, speed and ETA when supplied; distinguish transfer, merge, conversion, processing and verification | One active operation; current transfer metrics can reset between separate streams |
| Cancel and deadline | Verified worker group termination, reap and separate error status | Default deadline is two minutes per worker invocation; production retry and timeout policy belong in the queue design |
| Verified result | Enforces result file name, byte count, expected container and required streams; View and Share use read-only grants | App-private storage; user-controlled export and durable publication are Alpha C or D work |
| Advanced/Expert Windows routes, remote, queue, history, background mode | Outside the Alpha B controls and runtime capability profile | Track by Android issues and the independent Windows option ledger |

The Android catalog is a parser-derived allowlist of ten options pinned to yt-dlp 2026.12.06. It admits the fixed format, merge, audio and reviewed subtitle routes. The host chooses each option through Core's version-aware resolver and the shipped tool identity.
