# Stage 6A.3-B — Contextual troubleshooting

The shared Diagnostics Center opens at the exact recorded operation. The existing diagnostic reader selects that operation and its direct children. The user can review those events, copy a typed summary, or explicitly export the selected scope using the existing ZIP exporter. Legacy records without reliable correlation show an explicit message without opening unrelated evidence. The application never infers an operation from an adjacent timestamp, job URL or tool name.

| Failure source | Diagnostic context and guarded actions |
| --- | --- |
| VOD | The failed job keeps its existing classifier, attempt facts and queue-owned retry, credential and storage controls. |
| LIVE | Session details can open the latest failed availability check or recording attempt. Failed parts expose their own capture or recovery operation and direct tool events. Stop and resume still follow the session's existing eligibility. The session keeps the latest failure and up to 64 part entries. |
| Batch Import | An unsuccessful preparation action opens its actual failure. A failed, authentication-required or unsupported entry opens its own evidence when available. Linked failed VOD jobs open the queue job context. Analysis retains the first 256 actionable row failures per invocation. |
| Batch recovery | A selected record links to the scan, repair or export that produced its recovery finding. A storage exception at the recovery boundary links to that action. Continue, Repair and Export retain their original admission rules. |
| Tool setup and updates | Settings selects the affected tool explicitly. Validation, provisioning, update and pending activation failures retain their own operation. Retry setup, tool checks and tool configuration still use their existing Settings actions. |
| Application Update Service and installer | Application checks and transfers can open their exact service events. The installer action opens the terminal result at the owned request identity or uses an uncorrelated fallback for a legacy request. Persisted failure and unconfirmed restart outcomes survive a subsequent check or process restart. |

Reason keys must be present in the localized catalog and recognized by the shared dialog. Evidence copies contain typed module/stage, ID, timestamp and bounded numeric facts. The scoped ZIP uses the existing redaction and storage controls. Raw stdout/stderr, paths, request URLs and credentials are excluded from the new summary and structured records.

Both desktop shells share these views. All 16 locale catalogs include the legacy/uncorrelated state. The focused service cases cover LIVE polling, failed tool provisioning, Batch recovery scans and persisted installer correlation. TestHost covers the existing scoped VOD export in both shells and the legacy fallback. Final native accessibility and isolated installer acceptance remain in the release checklist. The new installer evidence does not establish the historical access-denial cause in #23.

The first hosted candidate exposed a Settings regression. The two contextual update controls were direct children of the primary actions panel. They now occupy a separate conditional group. At all three existing text-scale and viewport combinations the original seven actions, visibility and layout assertions still pass. The same test also verifies that the installer evidence action fits its group when a failure is present.
