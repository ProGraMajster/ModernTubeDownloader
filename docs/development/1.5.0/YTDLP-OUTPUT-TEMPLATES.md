# Windows VOD output templates

Advanced Download Options and named presets use a bounded, MTD-rendered subset of yt-dlp's output template syntax. Use one to four slash-separated name segments and finish with `.%(ext)s`. Placeholder tokens are `%(title)s`, `%(id)s`, `%(uploader)s`, `%(channel)s`, `%(upload_date)s`, `%(playlist_title)s`, `%(playlist_index)s`, `%(width)s`, `%(height)s`, `%(vcodec)s`, `%(acodec)s`, `%(fps)s` and `%(ext)s`. The final four stream properties come from FFprobe after the media operation. The preview uses metadata already available to the editor and a provisional extension. Fields that depend on the result use the configured placeholder in that preview. The chosen destination remains the existing queue or preset destination.

Absolute paths, traversal, formatting modifiers, unreviewed fields, device namespaces and literal Windows-invalid characters are rejected. Values are sanitized and Unicode-normalized separately from template syntax, so a title cannot introduce directories or an alternate data stream. Windows naming rules are always enforced. ASCII mode and a per-segment character limit are explicit settings. A collision uses a numbered name unless the current policy is Fail. Typed publication never uses the global overwrite setting.

| yt-dlp capability | Windows route |
| --- | --- |
| `-o`, `-P`, `--output-na-placeholder` | MTD renders relative final names and grants the existing destination. The native process still receives an app-owned work directory and constant template. |
| `--restrict-filenames`, `--no-restrict-filenames`, `--windows-filenames`, `--trim-filenames` | Managed ASCII/Unicode naming, platform validation and segment length bound. MTD measures UTF-16 characters and preserves full surrogate pairs. |
| `--mtime`, `--no-mtime` | The typed native invocation sets the chosen flag; the publisher can carry the downloaded modification time to the final primary file. |
| Description, clean info JSON and negations | Managed sanitized description and JSON projection. The JSON sidecar uses existing application JSON writing and the conventional `.json` companion name. Raw extractor output, stream URLs, cookies and header fields are excluded. |
| Thumbnails | Native single or all thumbnails converted to JPEG in the attempt workspace. Validate image type and dimensions. Publish at most 32 with deterministic numbering. |
| `--write-link`, `--write-url-link` | One MTD-generated Windows shortcut for a recognized public YouTube watch ID. It uses a canonical URL with only the media ID. Other sources result in an optional warning. |

The public video JSON exposes video ID, title, uploader, channel, upload date, duration, optional playlist title and position, and a canonical supported YouTube watch URL. The public JSON produced by legacy VOD jobs uses this projection too. Private QueueMetadata retains compatible non-comment extractor metadata. No previously published files are rewritten by this change.

In **Advanced → Comments**, choose whether to include a comment section. **Enable the JSON file** is an explicit action. The preview shows the resolved or provisional companion name and the limits. A named preset can be applied to approved Batch rows. Only the local approved job initiates retrieval, and the standalone playlist JSON remains comment-free. [Stage 3I report](STAGE-3I-REPORT.md)

The optional `comments` object records `status`, the exported `count`, optional `limited`, and `entries`. Each entry contains `text`, an optional Unix-seconds `timestamp`, and an optional one-based `replyTo` index within the exported array. A missing parent, time or completeness fact stays absent. Review comment text before sharing it because it may contain information entered by authors. The status distinguishes zero rows with a successful response, an explicitly disabled source, an unsupported route, unknown completeness, and a bounded result. Transport and time failures leave a retryable missing optional JSON and a queue warning.

To retry a missing comment sidecar, open the completed item's menu and choose **Retry JSON export**. Recovery verifies the recorded primary artifact, reuses validated staged bytes when available and uses the existing publication journal. It preserves a competing destination file and the original History identity. [Result contract](MULTI-ARTIFACT-CONTRACT.md)
