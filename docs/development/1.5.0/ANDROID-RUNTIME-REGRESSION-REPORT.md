# Android runtime regression report

PASS means the expected outcome was observed. FAIL means the executed gate diverged. PARTIAL means the available receipt covers only part of the gate. BLOCKED means a required device, permission, source or observation was unavailable. NOT TESTED means the scenario did not run in that environment. [Physical protocol](ANDROID-PHYSICAL-DEVICE-QUALIFICATION.md)

| Scenario | Stage 2C x86_64, API 34 / 4 KiB | Stage 2C.1 physical ARM64, API 36 / 4 KiB |
| --- | --- | --- |
| Signed baseline verification | PASS | PASS (host package verification). |
| Clean install and `Runtime ready` | PASS | PASS. Exact signed APK, native ARM64 and expected runtime tuple. |
| Bundled QuickJS/EJS synthetic solver | PASS | PASS. The packaged provider emitted `ejs-challenge-verified` during readiness. |
| Unicode title/format list and exact H.264 video-only MP4 | PASS | PASS. Unicode fixture title and FFprobe video-only H.264. |
| Separate H.264/AAC stream merge and M4A extraction from muxed HLS | PASS | PASS. FFprobe verified merged video/audio and AAC-only M4A. |
| WebVTT conversion to Unicode SRT and SubRip in MKV | PASS | PASS. Expected Unicode sidecar and embedded SubRip. |
| Transfer progress, speed, cancellation, no child left, successful reuse | PASS | PASS. Observed 523,264 bytes, verified no published artifact and completed another analysis. UID process listing after the fixture contained only the app. |
| Entire offline fixture | PARTIAL. The fixtures were in-app and used loopback. Full offline radio state was not captured. | PASS. `FIXTURE_PASS` with no active default network. The external HTTPS negative control failed while the local suite completed. |
| Embedded HTTPS and direct MDN analysis, MP4 and M4A with FFprobe | PASS | PASS on the original physical APK. HTTPS verified independently and packaged FFprobe verified both artifacts. |
| Live, authorized YouTube extractor, solve result, format and verified media | NOT TESTED | PASS on the Stage 2C.1 candidate. The same operation reported bundled EJS core and library, one solved challenge and FFprobe verification for the selected video. |
| Repeated launches and same-source analysis | PARTIAL. Startup and analysis ran multiple times. A controlled same-source restart sequence was not recorded. | PASS. Repeated fixture and internet analysis succeeded across cold launches and the signed update. |
| Multiple sequential downloads | PASS. Four distinct artifacts in one fixture run. | PASS. Four artifacts per successful fixture run, repeated. |
| Cancel during analysis | NOT TESTED | PASS. Timed cancel followed `PYTHON_INITIALIZED` in the fixture's initial metadata analysis. `CANCELLED` preceded a metadata result. The UID listing contained only the app. |
| Cancel during postprocessing | NOT TESTED | PARTIAL. Cancellation followed an observed FFmpeg child during a live audio job. A retry requiring the FFmpeg media-input invocation ended in `WORKER_EXIT_137` before a phase-specific cancellation could be verified. |
| Network loss during external operation | NOT TESTED | PASS. The owner reported disconnecting during transfer. The app reported `WORKER_DownloadError`, published no new artifact and reaped the worker. Android reported no default network after the fault. The network later returned and a fresh analysis completed. |
| Rotation while active | PASS | PARTIAL. The owner performed a physical rotation and the candidate completed its fixture in landscape. The sampled Android orientation did not capture a transition between the first Python event and `FIXTURE_PASS`. |
| Background, return, process stop during work and restart | NOT TESTED | PASS. The original APK completed its active fixture after returning to the same Activity. The candidate force-stop removed all processes under the package UID and a new process reached `RUNTIME_READY`. |
| Open verified output | NOT TESTED | PARTIAL. The system Open chooser opened. Playback acknowledgement was not recorded. |
| Share output and export diagnostics | PARTIAL. Read-only system choosers opened. Receipt by a consuming app was not recorded. | PARTIAL. The physical Share chooser and the candidate's diagnostics export chooser opened. A consuming-app receipt was not captured. |
| Complete a longer live audio conversion | NOT TESTED | FAIL. One run reached FFmpeg and returned `WORKER_EXIT_137`. The phase-specific cancellation retry also returned 137 before the targeted conversion. No orphaned worker or verified output was observed after either exit. |

ARM64 translation on x86_64 had a Stage 2C install PASS and startup FAIL before runtime readiness. All later runtime cases there were BLOCKED by startup. The actual 16 KiB execution matrix is BLOCKED by unavailable environment. Both decisions are tracked separately in [ARM64 diagnostics](ANDROID-ARM64-DIAGNOSTICS.md). Production durable queue and background scheduling are #132 acceptance work.

Stage 2C.2 passed a controlled physical 4 KiB lifecycle suite, including a real FFmpeg-phase cancel, delayed analysis and paced processing beyond the earlier retirement interval, timeout, and a forced package stop with a live worker. The two previous live audio failures remain independently recorded. [Stage 2C.2 receipts](STAGE-2C2-REPORT.md)
