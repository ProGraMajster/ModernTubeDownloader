# Android download job state machine

| Durable state | Permitted successors | Meaning |
|---|---|---|
| Queued | Running, Cancelled | Ordered and eligible for an explicit foreground scheduler |
| Running | Publishing, Failed, Cancelled, Interrupted | An AttemptId owns the worker slot or is between claim and launch |
| Publishing | Completed, Interrupted | A verified result and publication receipt are durable |
| Completed | — | Verified result has a published receipt |
| Failed | Queued | A fresh attempt can be explicitly requested |
| Cancelled | Queued | User cancellation is durable and a fresh attempt can be explicitly requested |
| Interrupted | Queued | A lost attempt or inconsistent publication requires a decision |

Preparing, analyzing, downloading, merging, converting and verifying are runtime phases shown over Running. The runtime keeps transfer bytes, total, speed and ETA only while the matching attempt runs. The latest progress snapshot is attached to a JobId and AttemptId. Claiming a new attempt changes the owner. Terminal callbacks and progress from a previous attempt cannot mutate its replacement.

Cancel is a durable request once a job is Running. The owner checks it after interruption and before the publication transaction. A request received after entry to Publishing cannot revoke a committed handoff. Failure kinds and stable error codes distinguish timeout, explicit cancellation, interruption, incompatibility, output integrity and storage errors.
