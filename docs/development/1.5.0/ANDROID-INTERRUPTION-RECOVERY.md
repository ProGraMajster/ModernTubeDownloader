# Android interruption recovery

Startup reconciles every durable active job. A Running record without a publication receipt becomes Interrupted. A previously saved cancellation request instead resolves as Cancelled. The same rule covers interruption between the SQLite claim and native launch, during transfer and during FFprobe or managed verification. Previous PID values are diagnostic facts only.

When Publishing already has a receipt, recovery checks the final and staged paths for the expected size and SHA-256. A valid final file completes the original job. A valid staged file can finish the single non-overwriting publication. A mismatch preserves both files and changes the job to Interrupted. Storage exceptions pause the scheduler with the publication receipt intact. Resume can replay a valid receipt after storage is restored.

Retry creates a new AttemptId and workspace. It checks the source, frozen format signature, tool identity, option snapshot and expected artifact contract. Previous partial files stay attached to their own attempt. Byte-range resume is deferred until the protocol and its validators can provide sufficient integrity evidence on Android.

## Worker limits

Readiness has a 45-second worker deadline. The launcher handshake has its own 15-second deadline. Analysis uses a bounded worker deadline and yt-dlp uses its own socket timeout. Queue transfer has a 90-second byte-inactivity watchdog and no default maximum duration. Post-processing has a separate bounded window. FFprobe has its own timeout. Explicit user cancellation remains distinct from deadline expiry.

The dedicated launcher thread and native parent-death signal remain in place. The managed host verifies PID, PPID, launcher TID, PGID and operation identifier before sending the request. Worker receipts correlate operations to the owning attempt. Verified group termination and child reap finish before the shared slot can claim another job. [Worker lifecycle and parent-death investigation](ANDROID-WORKER-LIFECYCLE.md)
