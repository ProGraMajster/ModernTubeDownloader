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

Comments, native raw info JSON, playlist sidecars, arbitrary conversion mappings and other platform shortcut formats require their own reviewed context. A missing optional sidecar is reported with the primary result. [Result contract](MULTI-ARTIFACT-CONTRACT.md)
