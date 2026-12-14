# Android Local Queue architecture

`AlphaApplication` owns one `LocalDownloadQueue` and one shared `RuntimeSession` for the process. The queue is the authority for durable jobs. The runtime prepares pinned tools, reuses the Core option resolver, owns the native process and verifies media with FFprobe. ModernFormsNext binds queue snapshots to Downloads. The diagnostic PoC consumes the same runtime.

| Layer | Responsibility |
|---|---|
| ModernTubeDownloader.Core | Local execution target, attempt identity, job transitions, transfer metrics, metadata, option resolution and artifact contract |
| LocalQueueStore | Transactional ordering, admission, claims, attempt history, terminal outcomes and publication records |
| LocalDownloadQueue | One runtime slot, explicit retry, application lifecycle, startup recovery and progress projection |
| RuntimeSession | Immutable Android plan from analyzed metadata, runtime lease and catalog, fresh analysis against the expected source and formats, bounded execution, FFprobe |
| Alpha | Setup, queue filters, selection and actions, Android content grants |

The existing Windows queue retains its desktop status model, snapshot migrations and JSON store. The Android store has its own schema. Both use the Core execution target, typed yt-dlp resolver and artifact shape. The Android queue keeps a reduced versioned intent because its supported operation is one on-demand local download. Configuration values in that snapshot come from the Android catalog and the specific user selection.

A foreground Activity permits the scheduler to claim work. Losing foreground stops new claims while Android may allow an existing attempt to finish. On Activity recreation the application still owns the same attempt. On process creation the service reconciles durable records before exposing them. Waiting jobs restored from the database require Resume. The app registers no background service or boot trigger.

The setup screen can enqueue more work from its existing analysis while a job is active. Fresh analysis and worker execution use the same runtime slot. The download operation refreshes extractor metadata, compares media identity, validates the frozen format signature and resolves options again against the leased runtime. A changed runtime or changed format produces a recoverable failed request. The user can analyze again and create a deliberate new job.
