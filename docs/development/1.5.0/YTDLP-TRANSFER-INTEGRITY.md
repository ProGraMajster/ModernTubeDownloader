# Transfer integrity and recovery

The Windows VOD queue uses verified continuation only for an explicit `Continue` request with Direct routing, no credentials, the single native `b` selection, and a full direct HTTP(S) media URL. The URL must use a supported file extension and have no userinfo, query or fragment. Clip selection, additional workflow options, subtitles, SponsorBlock and legacy arguments keep the job on the native path. The adapter owns the response stream and writes the file that the queue subsequently probes and publishes through the Publication Journal.

| Origin evidence | Attempt |
|---|---|
| Matching strong ETag and prefix hash, exact 206 range, length and identity encoding | Append to the confirmed generation |
| HTTP 200 after conditional range | Save a fresh generation, retaining the old partial |
| HTTP 416 or invalid 206 | Request a fresh representation and retain the old partial |
| Weak or missing ETag, wrong prefix length/hash, unreadable recovery record | Start without a byte range |
| Redirect | Only the same origin is allowed. Restart at byte zero without carrying range or authorization across hops |

The client uses ordinary platform TLS and disables proxies, cookies and decompression for this route. The durable receipt contains the original URL's SHA-256, byte length, total length, strong ETag, partial generation and prefix SHA-256. Flush the bytes before committing a receipt. A hard exit can leave bytes beyond the last exact checkpoint. A later attempt preserves the incomplete file and starts fresh in that case. The part is also preserved when revalidation fails. Application restart reuses the saved job session. A strong ETag is an assertion by the origin. A misconfigured origin which reuses a validator for different content violates the continuation contract.

Unqualified native VOD, including legacy jobs, uses a new workspace per attempt with native continuation, HTTP retries and fragment retries disabled. The zero HTTP chunk argument can inherit extractor defaults. [Windows 3R.1](STAGE-3R1-REPORT.md) removes the YouTube HTTP chunk default before the native transfer. Earlier partial files remain recovery data. LIVE retains its separate capture and recovery rules. HLS and DASH still use their qualified whole-attempt fallback. Manifest revisions, immutable fragment identities, encryption and byte ranges need separate protocol-specific evidence before fragment reuse or retry can be enabled. Existing partial publication restrictions still apply when missing fragments are allowed.

The loopback suite varies validator, range, status, prefix integrity and redirect behavior. The queue integration fixture recreates application services using the saved profile and compares the output and retained same-length partial byte for byte. This recovery test exercises application service restart. It does not kill a running executable or simulate a power loss.
