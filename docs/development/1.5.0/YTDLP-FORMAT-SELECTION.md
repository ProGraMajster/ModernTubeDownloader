# Windows typed format selection

| Selection mode | Decision owner |
| --- | --- |
| Automatic MTD | Existing `FormatSelector`, quality preset and per-attempt metadata. The managed policy emits the selected stream ID or pair once. |
| Exact format ID | One reviewed ID token of at most 80 characters. The composer uses a `format_id` equality filter so an ID such as `mp4` cannot be interpreted as a container selector. |
| yt-dlp expression | Bounded stream selectors and IDs, one optional video/audio combination per fallback branch, numeric comparison filters for resolution, frame rate and bitrate, and bounded codec, language, HDR and extension filters. `/` keeps the upstream fallback order. |

Native choice uses the expression in the tool invocation as the `--format` value. The separate MTD selection and per-stream download loop stay in the legacy VOD path. A deliberate single native result fits the existing queue publication contract. Multi-output comma expressions, parenthesized arbitrary expressions and native multistreaming require independent contract work.

The sort program accepts comma-ordered fields within a call and semicolon-ordered calls in the editor. The `reset` step emits the real `--format-sort-reset`. For example `res:720; reset; +res,fps; abr` reaches the pinned parser as three `--format-sort` occurrences with one reset in the corresponding position. The parser owns append/prepend and reset semantics. Native force and free-format preferences use explicit positive/negative choices. The preview substitutes argument kinds. Runtime validation checks the actual leased executable before running.

[Pinned optparse registrations](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) · [Pinned selector implementation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/YoutubeDL.py) · [Output qualification](YTDLP-MEDIA-QUALIFICATION.md)
