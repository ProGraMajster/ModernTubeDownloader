# Windows typed format selection

| Selection mode | Decision owner |
| --- | --- |
| Automatic MTD | Existing `FormatSelector`, quality preset and per-attempt metadata. The managed policy emits the selected stream ID or pair once. |
| Exact format ID | One reviewed ID token of at most 80 characters. The composer uses a `format_id` equality filter so an ID such as `mp4` cannot be interpreted as a container selector. |
| yt-dlp expression | Bounded stream selectors and IDs, one optional video/audio combination per fallback branch, numeric comparison filters for resolution, frame rate and bitrate, and bounded codec, language, HDR and extension filters. `/` keeps the upstream fallback order. |

Native choice uses the expression in the tool invocation as the `--format` value. The separate MTD selection and per-stream download loop stay in the legacy VOD path. A deliberate single native result fits the existing queue publication contract. Multi-output comma expressions, parenthesized arbitrary expressions and native multistreaming require independent contract work.

The sort program accepts comma-ordered fields within a call and semicolon-ordered calls in the editor. The `reset` step emits the real `--format-sort-reset`. For example `res:720; reset; +res,fps; abr` reaches the pinned parser as three `--format-sort` occurrences with one reset in the corresponding position. The parser owns append/prepend and reset semantics. Native force and free-format preferences use explicit positive/negative choices. The preview substitutes argument kinds. Runtime validation checks the actual leased executable before running.

[Pinned optparse registrations](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py) · [Pinned selector implementation](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/YoutubeDL.py) · [Output qualification](YTDLP-MEDIA-QUALIFICATION.md)

## One direct MP4 without dimensions

Local Windows Downloads can offer **Original • resolution unknown** for the single, provisional GenericIE result described in [3N.2](STAGE-3N2-REPORT.md). The choice carries its actual format ID and requires local verification. A stored height ceiling or audio-only preference leaves the choice unselected until you explicitly pick Original. Use Auto for the unchanged video. A forced MP4 or WebM stream-copy choice still requires codec evidence. An exact ID must match the source. A native selector keeps its own filters and fallback order.

The queue stores `original` as a contextual quality. It is absent from the general preset list. Automatic MTD selection emits `b*[format_id=mp4]`. The download checks the extractor, direct flag, format and address again. A changed identity needs fresh analysis. A result containing zero formats gives no Original choice. [Admission and publication evidence](STAGE-3N2-QUALIFICATION.md)

## Built-in presets for one local VOD

After analyzing a single ordinary video in Downloads, select **Advanced → yt-dlp presets**, choose a name and select **Review**. Check the old and new values. The first **Apply** changes draft fields. The editor's **Apply** accepts them. Cancel discards the draft. With automatic MTD selection, MP4 and MKV explicitly offer the upstream merger-capable video selector. An existing native expression remains in place. MP4 appends its sort. An exact ID cannot represent that sort and blocks application. MP3 and AAC explicitly replace the selector. [All five policies](STAGE-3N-REPORT.md)
