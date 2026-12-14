# Transfer and recovery

The approved native HTTP downloader evaluates byte ranges and has its own recovery behavior for 200, 206 and 416. The resume request does not bind existing bytes to a strong ETag. Last-Modified, a matching length and even a valid Content-Range can accompany changed content. The native HLS and DASH downloaders also lack an MTD-owned fragment identity and hash contract.

Typed VOD starts in a fresh attempt workspace and retains existing partial directories. The native process receives continuation disabled, zero HTTP/fragment retries, and HTTP chunking disabled. This avoids appending uncertain bytes across native attempts. Saved transfer fields and executable receipts remain readable. The editor labels the unavailable controls. Native retries for file access still apply. Legacy 1.4.1 transfer behavior remains a separate compatibility path, and LIVE has its own executor.

A future direct-transfer owner must bind an authenticated request scope and a strong ETag to its own prefix digest and length before sending Range with If-Range. Consume only an exact 206 with a matching strong validator and Content-Range start/total. For 200, missing or weak validators, or unexpected 416, retain the old bytes and start over. Treat 416 as complete only with independently verified bytes. A native upper layer cannot retrofit this guarantee onto an already resumed yt-dlp stream.

Publication recovery remains ahead of any new download. It verifies artifact bytes through the journal and replays History and archive updates by identity. Additional fixtures cover publication from C: to a separate NTFS D: volume, reopening after promotion with a staged checkpoint, and preserving an externally changed destination on checksum mismatch. Physical restart, per-boundary History/archive fault injection, real storage exhaustion, and DASH interruption still need qualification.

The production queue preserves the HTTP 429 failure and stops automatic retries when the native diagnostic does not carry a trusted Retry-After. A job remains available for an explicit retry. The persisted-profile fixture reopens the normal queue and runs the same job after changing a 262,144-byte origin representation without changing its URL or length. It verifies the new output, a single History row and the untouched old prefix. This is a recreation of the Windows app services over durable files, with no simulated physical power loss.

[Pinned HTTP downloader](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/downloader/http.py)
