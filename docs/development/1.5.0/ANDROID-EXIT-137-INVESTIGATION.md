# Android exit 137 investigation

## Observed failure and controlled proof

The original Stage 2C.1 app observed exit 137 after roughly 47 and 20 seconds in two live audio attempts. The longer attempt had a visible FFmpeg child and a signal-9 Android receipt. The Activity remained alive. The records captured neither the launcher's TID lifetime nor a native parent-death receipt. `ApplicationExitInfo` did not attribute those worker deaths. LMKD, OEM limits and an app-originated signal cannot be uniquely distinguished from the historical evidence. [Original records](ANDROID-ARM64-DIAGNOSTICS.md#extended-audio-conversion-on-the-physical-candidate) · [Android exit information](https://developer.android.com/reference/android/app/ApplicationExitInfo)

The C probe exercised the original kernel pattern on the same handset. Its parent remained alive in both controls. Holding the parent process constant and terminating the spawning `pthread` after the child armed `PR_SET_PDEATHSIG` yielded `workerStatus=137`. The control held the launcher until the worker finished and yielded `workerStatus=0`. This confirms a real failure mechanism in the earlier asynchronous ownership design. It does not establish that the same signal initiated either historical audio incident. [Linux parent-thread caveat](https://man7.org/linux/man-pages/man2/pr_set_pdeathsig.2const.html)

## Qualification of the correction

Version code 4 passed long controlled work on physical ARM64. The worker exit code was 0 after the 50.7-second metadata operation and 47.6-second FFmpeg sequence. The expected 137 exits in the cancellation and timeout controls were attributed to managed group signals and remained separate from unexpected status 137. A package force-stop during verified work left zero processes under the package UID and a restart reached readiness. The real live audio replay still needs an app-side result correlated with the new lifecycle records. [Package and hardware receipts](STAGE-2C2-REPORT.md)

Keep #131 open. If a repeat produces an unexpected exit, classify it using operation ID, PID/PPID/PGID, creating TID, the native parent-death receipt, managed cause, Android process reports, and post-operation descendant state. Keep policy enforcement and the bounded probe budgets intact.
