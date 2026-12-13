# ModernTubeDownloader 1.5.0 Stage 2C.2

Stage 2C.2 started at `1aeb0d7` on `work/1.5.0`. The physical handset was the owner-approved nubia REDMAGIC 9 Pro (`NX769J`), Android 16/API 36, native ARM64 and 4 KiB pages.

| Check | Result |
| --- | --- |
| Historical audio exits | OPEN. Stage 2C.1 had two unexplained status-137 exits. Its evidence cannot identify the signal sender. |
| Spawning-thread mechanism | PASS. A bounded native probe returned 137 when the launcher thread exited with the parent process alive, and 0 when it stayed alive until the operation ended. |
| Stable worker owner | PASS. The managed launcher now remains alive until the native child is reaped. The kernel parent-death mechanism and grouped cancellation remain active. |
| Physical local workload | PASS. Readiness, delayed analysis (50,694 ms), slow-transfer cancellation, sustained FFmpeg (47,616 ms), FFmpeg-phase cancellation, timeout, reuse, and package stop/relaunch. No app-UID worker remained after the suite or the forced stop. |
| Original live audio retry | PARTIAL. The fixed package was installed and the attempt was prepared. USB subsequently dropped during remote input and log retrieval. See the [investigation](ANDROID-EXIT-137-INVESTIGATION.md) for the evidence boundary. |
| Actual 16 KiB, larger FFmpeg distribution work, and Android queue/UI | Existing issues retain their previous scope. This stage qualified the physical 4 KiB runtime only. |

The original Stage 2C and Stage 2C.1 APKs remain in their evidence locations. Stage 2C.2 version code 3 (`dcae88242de4a80952fc64d6c301900758e6bd2a826a6fdac275bd79f678aee0`) exposed a startup mistake: the child treated a restricted `/proc/<pid>/task/<tid>` lookup as a dead launcher. Version code 4 removes the lookup and keeps the parent process check and dedicated thread. The signed 80,394,689-byte version code 4 APK has SHA-256 `544935436607f6d880d4c29b7df984b508e8265bf3a754d1d6abf84b97b3d07f`. It is stored at `%TEMP%\MTD-1.5.0-Stage2C-20261212\stage-2c2\artifacts-v4\ModernTubeDownloader-Android-Runtime-PoC-Stage2C2-arm64-v8a.apk` beside the signature and package verification receipts. Both APKs used the existing test key. The pinned inputs were reused and only the native worker and Python fixture assets changed.

The private Stage 2C.2 workspace contains `device-parent-probe.txt`, `device-ready-v4.jsonl`, `device-lifetime-fixture-v4.jsonl`, `device-lifetime-processes-after-v4.txt`, `device-force-stop-before.txt`, `device-force-stop-after.txt` and `device-relaunch-v4.jsonl`. The corrected APK has its own `package.json`, `SHA256SUMS` and signing receipt in `artifacts-v4`. [Worker lifecycle](ANDROID-WORKER-LIFECYCLE.md) · [Exit investigation](ANDROID-EXIT-137-INVESTIGATION.md)

USB was unavailable for final remote cleanup. The exact test-owned path known to have been written on the handset is `/data/local/tmp/mtd-stage2c2-parent-probe`.
