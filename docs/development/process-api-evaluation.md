# .NET 11 Process API evaluation

## Decision

Keep `AsyncProcessRunner` and the Windows Job Object as the owner of yt-dlp, FFmpeg and ffprobe. Use explicit disposal for the redirected readers the runner acquires. The new .NET helpers remain candidates for narrow call sites after their ownership and result contracts are demonstrated. The production change uses existing process and stream APIs. The experimental probe targets the application's pinned .NET 11 runtime.

| Call site | Decision | Evidence |
| --- | --- | --- |
| Download, LIVE and FFmpeg progress | Keep the current process owner and incremental callbacks | `ReadAllLinesAsync` supplied stream-labeled lines but leaves containment, limits, cancellation mapping and log redaction to the caller. |
| Version and short status probes | Keep the current owner. Consider quiet `RunAsync` for a future exit-status-only call. | Prior median for version output was 57.1 ms with the runner and 49.1 ms with capture. Quiet `RunAsync` returned the expected exit code, which is insufficient for probes that need version text. |
| FFprobe verification | Keep the runner's bounded capture | At a 4,096-character test cap, the runner truncated both streams and drained the pipes. One-shot capture retained 69,000 characters per stream for the same fixture. |
| Installer and long-lived helpers | Keep existing dedicated launch and shutdown owners | An owned updater launch requires its separate version, rollback and handoff contract. Process helpers alone do not provide that contract. |
| Suspended starts and safe handles | Retain as an evaluated option | The probe successfully assigned a suspended process to the existing job before resuming, read both streams and checked the retained SafeProcessHandle was closed on disposal. This would add a Windows launch branch and needs dedicated integration coverage before adoption. |

[.NET 11 Process API overview](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries) · [Capture cancellation contract](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.runandcapturetextasync?view=net-11.0) · [Process and redirected reader lifetime](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.close?view=net-11.0)

## Isolated Windows observations

Windows build 26300, SDK 11.0.100 and runtime 11.0.0. Synthetic child processes wrote simultaneous stdout and stderr, emitted an unterminated final line, held both streams open, closed both streams before waiting, or spawned a child and grandchild. Result numbers are from the headless harness. They are scoped to this machine and do not estimate download performance.

| Scenario | Current runner | .NET 11 alternative |
| --- | --- | --- |
| Concurrent output and abnormal exit | Both streams drained with a 4,096-character retained cap. Exit code 7. | Capture retained 69,000 characters per stream. Streaming reported 1,000 lines per stream. Both returned exit code 7. |
| Unterminated final line and normal exit | Final line preserved. | Final line preserved. |
| Cancellation with open pipes | Cancellation exception. | Cancellation exception. |
| Cancellation after both pipes were closed | Cancellation exception. | Returned an exit status with the cancellation flag. |
| 250 ms deadline with open pipes | Cancellation exception, 329 ms including launch and fixture handshake. | Cancellation exception, 297 ms including launch and fixture handshake. |
| Exited parent and inherited pipes in child and grandchild | Closed the owned tree in 369 ms. | Capture with `KillOnParentExit` took 3,312 ms while the synthetic grandchild retained a pipe. |

After 12 warm-up invocations, a fresh harness sampled its total process handle count after each block of 12, for 36 measured invocations. Synthetic children had exited at sampling.

| Variant | Warm baseline | After 12 | After 24 | After 36 |
| --- | ---: | ---: | ---: | ---: |
| Current runner before explicit reader disposal | 280 | 305 | 329 | 354 |
| Current runner with explicit reader disposal | 262 | 263 | 264 | 264 |
| `RunAndCaptureTextAsync` | 276 | 301 | 326 | 350 |
| `ReadAllLinesAsync` with process disposal | 292 | 312 | 333 | 357 |
| Suspended start, job assignment and line helper | 293 | 315 | 331 | 358 |
| Quiet `RunAsync`, with no redirected pipes | 240 | 240 | 240 | 241 |

The current runner's redirected readers were retained by the caller contract after they were accessed. Explicit disposal removed the measured per-invocation growth. The counts for alternative probes warrant separate investigation of their reader ownership before an app migration. The total-process measurement includes runtime and harness handles.

65 scoped Release tests passed after the disposal change. They include process-tree shutdown, credential redaction, cancellation, LIVE and VOD resilience, and bounded verification. The existing generic line-callback mode still retains captured lines. Complete #6 by checking bounded retention on long yt-dlp and FFmpeg transfers without losing format discovery, output paths or error classification.
