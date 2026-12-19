# Windows 3Q.3 · Accurate cuts on the default SponsorBlock service

## Use the default service without a profile

1. Analyze a single public YouTube video in Downloads, in either Classic or Modern Dashboard. Choose MP4 or Auto. Open Advanced → SponsorBlock. Searching for `--sponsorblock-remove` also finds the processing method.
2. Keep the default https://sponsor.ajay.app destination. Select Remove → MTD · Accurate cut. For chapter marks select Mark → MTD · Mark chapters. No profile creation or address entry is needed.
3. Review the projected format and resolution. MTD uses `b[ext=mp4][vcodec^=avc1][acodec^=mp4a]` for one complete H.264 and AAC MP4. Where both heights are available, the dialog compares maximum combined and separate video heights. The combined format can be lower resolution. Actual availability is checked again after admission.
4. Approve access for this job. Removal needs a second, explicit choice to re-encode. It may cost quality, time and scratch space. Keeping the full file on eligible service failure is a third, independent choice. All start unchecked. Apply and add the job to the queue.
5. For a preferred source language set Accept-Language in Network and choose the MTD method above. The initial analysis can precede this choice. The profiled refresh and media requests carry the language. The separate segment client receives none of those headers. Use the revoke action on the built-in entry to invalidate outstanding approvals. A revoked job needs a fresh review.

## Decisions and boundaries

| User choice | Processing and publication |
|---|---|
| Off or explicit disable | No lookup. Retain the source network choices. |
| Default + yt-dlp | Initial behavior. Mark requires MKV. Native Remove carries an accuracy warning even when the process succeeds. New positive native keyframe forcing needs local approval to re-encode. |
| Default + MTD | One approved lookup after media verification. Mark writes verified MP4 chapters without re-encoding. Remove reuses the bounded FFmpeg worker on a match. |
| Saved HTTPS profile | Retains the 3Q profile revision, approval and revocation path and 3Q.1 response handling. |
| Valid no-match result | Preserve the complete source bytes, including when keep-full is off. A coherent prefix collision contributes no chapters or cuts. |
| Bad 404, malformed data, timeout or service failure | Reject by default. Keep the original with the appropriate warning only when authorized. |

Both isolated routes are for local single-video work. Maximum duration is two hours. They exclude input chapters, subtitles, ranges, conflicting conversions, unsupported selectors, arbitrary legacy arguments and incompatible routing. A change to the requested container must be explicit. The selector and upper bounds are a forecast. The worker verifies actual media before service access. Source or proof failures never qualify for keep-full.

The Windows forms share SponsorSelection, SponsorGrant and the normal queue and worker. The default destination is a code constant. There is no editable default profile. A separate local generation identifier allows revocation without changing saved profiles. Schema 14 protects new built-in choices with Windows current-user DPAPI. The 3Q.2 schema 13 grant has no processor discriminator and retains its previous serialized binding. The queue inspector does not edit an approved job in place. Presets, import, Expert, scheduling, playlists, Batch and Remote gain no approval mechanism.

The network boundary is unchanged. The service learns the connection address, timing, categories and a four-hex-digit hash prefix. This can identify a video. MTD compares the complete identifier locally and never queries a second server. The proxy checks and restrictions on cookies, credentials, DNS, TLS, redirects and payload sizes remain in effect. Native processing still rejects explicit source headers. There is no automatic forwarding workaround, rerouting or removal of user preferences.

## Why the native warning stays

The [parser](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/options.py#L1827-L1836) stores both switches in one boolean. Both [December 6](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/postprocessor/modify_chapters.py#L313-L335) and [December 12](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/modify_chapters.py#L313-L335) use the same chapter removal implementation. When enabled, [FFmpeg processing](https://github.com/yt-dlp/yt-dlp/blob/86991dfea6bcfd83eb25c29579026f60460aed13/yt_dlp/postprocessor/ffmpeg.py#L385-L425) generates a keyframe intermediate and then uses the concat demuxer with stream copy.

The source already had keyframes at 4, 8, 14 and 18 seconds. In 20 CLI trials the final flag determined whether an extra encode occurred. All 20 returned zero and produced 502 frames instead of 500 ±1. The first retained segment supplied two packets whose presentation times reached or exceeded its outpoint. Reopening the exact concat instructions reproduces the excess before the final mux. The [qualification](STAGE-3Q3-QUALIFICATION.md) records packet and decoded-frame times. The editor issued the requested flag. No binary patch or implicit keyframe option is warranted.

The accurate method instead trims decoded video and audio, resets their timestamps and concatenates the retained intervals before one encode. It uses the same worker as the custom server. The original source is retained under the existing recovery policy. An interrupted attempt may need another lookup. A journaled publication can finish without repeating the transfer, lookup or encoding.

## Release evidence

Both shells and both reviewed binaries produced 500 frames for a single four-second MTD cut and 400 for two cuts. The offset cut at 4.40–8.40 s also produced 500. The accurate cuts passed 952/952 picture and tone checks within the new 3,256/3,256 editor results. The separate unchanged 3Q checks passed 1,584/1,584. Native removal still failed with and without keyframe forcing. Its final stream-copy step remains subject to the same warning even after encoding an intermediate.

The [qualification tables](STAGE-3Q3-QUALIFICATION.md#final-release-results) cover 511/511 test executions and 433/433 distinct parameterized cases, including all 378 previous cases. The native media failure is reported independently from the application tests.

## Related contracts

- [Processing choices and limitations](YTDLP-ADVANCED-POSTPROCESSING.md)
- [Network scope and disclosure](YTDLP-NETWORK-PROFILES.md)
- [Job consent and compatibility](YTDLP-JOB-SNAPSHOT-MIGRATION.md)
- [Publication and retry](ARTIFACT-PUBLICATION-AND-RECOVERY.md)

This is additional evidence for existing option groups. No new integration credit, application release, version change, framework update or Android work. The native accuracy failure remains open. Controlled test services cannot establish current production availability, translations still need native-speaker review and the host tests do not establish native desktop rendering.
