# Windows 3F.4 qualification

The work started at `d025552` on `work/1.5.0`. It used Windows x64, .NET SDK 11.0.100, C# 15, and ModernFormsNext 1.12.1. The v1.4.1 hotfix base remains `adb46a5961c69d270e4ed872e0a6cd383981b493`. Evidence is outside Git in `%TEMP%\MTD-1.5.0-Stage3F4-20261215`.

## A. Queue

The previous startup deserialized the VOD queue during the legacy LIVE check and again when initializing the queue service. Startup now passes the validated snapshot from the same persistence instance to that service. It rereads after a completed migration changes the queue file, and after a migration write error where either store may have changed. A load failure blocks queue writes. A successfully committed LIVE destination can survive failure to replace the source. Explicit reopening completes that migration using the same stable identity.

The actual queue serializer generated a control profile with 8 jobs and 12 History records, and a large profile with 350 VOD jobs and 3,723 History records. The large queue was 259,738,007 bytes (247.71 MiB) and History was 2,304,933 bytes. The UTF-8 bytes of the encoded `RawMetadataJson` values totalled 259,332,887 bytes (99.84%). The minimum, median, and maximum encoded value lengths were 415,467, 740,969, and 1,066,481 bytes. The fixture varies format lists, descriptions, and identifiers. The share of metadata applies to the fixture. The field log supplied the private queue's total size.

Medians of three fresh Release startup processes per cell appear below. Each used a fresh profile copied from the same fixture bytes. The baseline uses the original startup code plus the measurement observer. Measurements begin after copying and exclude generation, shutdown, and tool initialization after the measured service startup. Allocation is the process-wide managed allocation delta. Peak working set is the OS process high-water mark queried at the end of startup. File opens and complete JSON deserializations were observed at their respective calls.

| Profile | Full opens and deserializations, before → after | Startup, ms | Managed allocations, bytes | OS peak working set, bytes |
|---|---:|---:|---:|---:|
| 8 jobs | 2 → 1 | 372.23 → 363.15 | 8,946,616 → 8,819,856 | 67,989,504 → 67,895,296 |
| 350 jobs | 2 → 1 | 2,065.83 → 1,036.98 | 1,066,824,728 → 546,283,048 | 1,132,150,784 → 609,353,728 |

The write fixture admits seven jobs into the real queue, then uses its real scheduler and a controlled executor to commit the first job's History and observe the second job's durable start. It waits for the scheduled phase saves to settle, so the sequence and the redundant write can be attributed. Each measured write had 357 entries. The before/after runs each had 3,724 History entries when the second job started.

| Checkpoint | Before (revision / bytes / ms) | After (revision / bytes / ms) |
|---|---:|---:|
| Batch admission | 7 / 259,811,573 / 1,095.98 | 7 / 259,811,573 / 1,088.29 |
| First job, durable start | 9 / 259,811,643 / 1,042.47 | 9 / 259,811,643 / 705.95 |
| Video phase | 10 / 259,811,643 / 918.70 | 10 / 259,811,643 / 506.88 |
| Audio phase | 11 / 259,811,643 / 505.98 | 11 / 259,811,643 / 496.73 |
| Finalizing | 12 / 259,811,643 / 508.35 | 12 / 259,811,643 / 508.20 |
| Completed after History | 13 / 259,811,689 / 504.09 | 13 / 259,811,689 / 497.60 |
| Clearing already-empty failure fields | 14 / 259,811,689 / 503.29 | — |
| Second job, durable start | 16 / 259,811,759 / 514.13 | 15 / 259,811,759 / 490.63 |
| Total | 8 writes / 2,078,493,282 bytes / 5,593.00 ms | 7 writes / 1,818,681,593 bytes / 4,294.29 ms |

The attempt initialization now relies on its mandatory pre-start write. The scheduler skips the separate completion mutation when there are no failure fields to clear. Admission, phase checkpoints that can include metadata and attempt paths, and terminal publication remain durable. Durations are storage work for this one controlled before/after sequence.

Regression cases cover absence, a valid empty queue, malformed JSON, access refusal, duplicate identities, stable unknown fields, schema 9, and both successful and interrupted legacy LIVE migration. The tests reopen the profile and count actual deserializations. The interrupted migration test verifies an unchanged source while the destination is already durable.

## B. VOD diagnostics

Advanced logging now emits phase changes and 15-second attempt samples. A sample carries the attempt number, job correlation, and links to current tool operations. Transfer counters report observations within the attempt. The estimator distinguishes a baseline, a measured zero, a missing sample, a counter reset, and a stream change. Managed HTTP counts newly written payload and excludes the saved prefix. Native tooling records ages for stdout and stderr activity without recording content. The runner reports confirmed exit while readers are pending, then reports drain completion. Transfer activity does not schedule queue checkpoints.

Selected fields from the actual fixture records appear below. Null interval bytes represent missing measurement. The managed HTTP sample observed 196,608 new bytes after reopening a 65,536-byte prefix. The test clock advanced beyond the previous support capture. Advanced samples remained available. The final partial-log fixture reports `EndUnconfirmed`.

| Fixture | Recorded fields |
|---|---|
| Slow native transfer, unknown total | `measurement=Measured, intervalBytes=8, totalKnown=false` |
| Repeated counter | `measurement=Measured, intervalBytes=0, lastProgressMs=30000` |
| Missing new counter | `measurement=Unknown, lastCounterMs=30000, lastProgressMs=45000` |
| Counter reset, then stream change | `measurement=CounterReset, resets=1` then `measurement=StreamChanged, streamChanges=1` |
| Managed HTTP resume | `transport=ManagedHttp, totalObservedBytes=196608, totalKnown=true` |
| Native exit before read completion | `process=Exited, stdoutPending=true, stderrPending=false` then `process=Drained, stdoutPending=false` |
| Partial log tail | `status=EndUnconfirmed, incomplete=1` |

New tool completion events report stderr line counts separately from exit status. The inspector interprets the historical `errors` field as a line count for tool run events. The fixture reads schemas 1 and 2, exports schema 2 through the real diagnostic export, and records successful execution with 40 stderr lines and exit code 0. The evidence from December 12, 2026 still lacks a final tool result and payload progress. Its transfer outcome is unresolved.

## C. Batch recovery

Two starts on the same isolated profile each opened four prepared sessions and reported four missing manifests under the same correlated summary. The recovery screen showed four healthy sessions and four needing attention. A missing-manifest folder with a readable record offered export and location. Neither repair nor continuation was offered. Export recovered the known row ID. Both starts left eight directories, identical source file hashes, and an empty queue.

A separate fixture exposed a summary discrepancy. Startup correctly reported three issues, but opening the recovery scan raised the count to five by including valid cancelled and rejected marker rows. The scan and the shared recovery view now use the same attention predicate. Valid terminal rows remain visible for inspection and eligible row export, while the verified malformed manifest, denied directory, and torn `entries.tmp` require attention. The readable prefix was exported without changing source files or admitting jobs.

## Reproduction

The focused Windows Release run passed 129 tests, including the 3F.4 fixtures and the relevant queue, Batch, diagnostics, transfer, and same-process durability regressions. The selected Stage 3F process recovery run passed 12 tests. The results are `focused-release-final.trx` and `process-recovery.trx`.

Build and run the focused Release fixtures. For the process recovery selection, set the verified Stage 3F tool paths and `MTD_STAGE3F_EVIDENCE` before running. For component and diagnostic evidence, set `MTD_STAGE3F4_EVIDENCE` to an isolated directory.

```powershell
dotnet build ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release --no-build --filter 'Fixture=Stage3F4Queue|Fixture=Stage3F4Vod|Fixture=Stage3F4Batch|Fixture=Stage3EHttp|Fixture=Stage3EDurability'
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release --no-build --filter 'Fixture=Stage3FProcess&(DisplayName~ArtifactRenamed|DisplayName~HistorySaved|DisplayName~ArchiveSaved|DisplayName~ArtifactsPublished|DisplayName~HttpPrefixSaved|DisplayName~HttpBeyondPrefix|DisplayName~JournalSaved)'
$dll = 'ModernTubeDownloader.Tests/bin/Release/net11.0-windows10.0.26100.0/ModernTubeDownloader.Tests.dll'
dotnet $dll --stage3f4-queue generate $fixture large
# Copy queue.json, history.json and synthetic-queue.json from the fixture into each separate profile.
dotnet $dll --stage3f4-queue startup $profile example-large-trial
dotnet $dll --stage3f4-queue writes $writeProfile example-write-trial
```

The recorded before and after trials are `before-*.json` and `after-*.json`. Use `small` for the control generator. A fresh process and a separate copy of the input profile are required for each trial. The 24 duplicate startup input files were removed after their SHA-256 values matched the retained fixtures. These copies represented 1,572,419,772 summed logical bytes. The distinct write profiles, raw numeric results, and generated event samples were retained.

The Stage 3F crash fixture executes a Windows service host with real queue persistence, loopback media, and the reviewed yt-dlp 2026.12.06 Windows x64 executable. Full graphical process and physical power-loss qualification remain separate.
