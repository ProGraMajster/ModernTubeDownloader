# Transfer and recovery

The approved native HTTP downloader evaluates byte ranges and has its own recovery behavior for 200, 206 and 416. The resume request does not bind existing bytes to a strong ETag. Last-Modified, a matching length and even a valid Content-Range can accompany changed content. The native HLS and DASH downloaders also lack an MTD-owned fragment identity and hash contract.

Typed VOD starts in a fresh attempt workspace and retains existing partial directories. The native process receives continuation disabled, zero HTTP/fragment retries, and HTTP chunking disabled. This avoids appending uncertain bytes across native attempts. Saved transfer fields and executable receipts remain readable. The editor labels the unavailable controls. Native retries for file access still apply. Legacy 1.4.1 transfer behavior remains a separate compatibility path, and LIVE has its own executor.

A future direct-transfer owner must bind an authenticated request scope and a strong ETag to its own prefix digest and length before sending Range with If-Range. Consume only an exact 206 with a matching strong validator and Content-Range start/total. For 200, missing or weak validators, or unexpected 416, retain the old bytes and start over. Treat 416 as complete only with independently verified bytes. A native upper layer cannot retrofit this guarantee onto an already resumed yt-dlp stream.

Publication recovery remains ahead of any new download. It verifies artifact bytes through the journal and replays History and archive updates by identity. This slice exercises retained partial bytes, actual publication and the existing archive replay fixture. Physical restart, per-boundary fault injection, multi-volume publication, storage failure, DASH interruption and isolated HTTPS/SOCKS qualification remain unverified.

[Pinned HTTP downloader](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/downloader/http.py)
