# Stage 3F qualification

The evidence root is `%TEMP%\MTD-1.5.0-Stage3F-20261215`. It holds isolated profiles, synthetic media, per-case observations, origin requests, command outputs, and TRX results. The test host was Windows 11 x64 build 26300 with .NET SDK 11.0.100. FFmpeg and FFprobe reported `N-126435-gf93cd72dde-20260906`. Deno reported 2.9.8 x64. The copied tools were checked against their inputs. The test environment excluded FFmpeg from PATH.

| Runtime | SHA-256 of Windows x64 yt-dlp |
|---|---|
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` |

## Results

| Test selection | Outcome | Evidence |
|---|---|---|
| Focused Windows Release recovery, transfer, storage, and snapshot tests | 44 of 44 passed on each runtime. Each run includes 18 separate-process cases. | `qualification-06.trx`, `qualification-12.trx` |
| Classic and Modern editor, persisted and portable presets, and localized resources | 8 of 8 passed. | `ui-final.trx` |
| Existing real-media VOD integration | Passed on 2026.12.06. | `recheck-06.trx` and `media-06/` |
| Portable Core | 31 of 31 passed. | `core.trx` |
| Expert and signed runtime policy | 14 passed. The two live EJS cases failed the solver activity criterion. | `final-expert.trx` |
| Offline EJS provider | Both controlled cases passed. | `ejs-offline/<version>/result.txt` |

The Release build completed with zero warnings and zero errors. Early fixture attempts exposed different failure assumptions around History write obstruction, and Windows path handling in the DASH fixture. The final runs used the corrected fixtures. The isolated Expert live failure is separate from Release recovery qualification.

## Process and persistence

The test DLL has a separate executable entry point named `Stage3FProcessHost`. It starts the production AppServices graph, including queue persistence, QueueProcessor, DownloadJobExecutor, managed HTTP and native yt-dlp, local FFmpeg and FFprobe, DownloadArtifactPublisher, History, and Download Archive. Kestrel in the controller serves synthetic media and reports request counts. The host enables the in-process observer and acknowledges a checkpoint with its PID through a current-user named pipe. The controller checks that the message belongs to the child it started, captures descendants, and terminates that child. It checks observed descendant handles for exit. For the active native worker case, the server signals the controller after flushing the first bytes of a stalled media response.

| Cut or obstruction | Evidence collected |
|---|---|
| Durable HTTP prefix | Exact suffix request and the first generation's complete SHA-256 on the matching response. Same-size ETag replacement yields the second generation's SHA-256 and retains the old prefix. |
| Bytes beyond the checkpoint | No range request on retry. The full response is stored separately and the unverified piece is unchanged. |
| Active native yt-dlp response | For both runtimes, the controller observed four active descendants and verified their exit after killing the host. An explicit retry starts at byte zero, and the final bytes match the source. |
| Journal persisted and destination staged | Retry uses verified workspace data. A file created at the destination after staging is preserved, and the job remains unsuccessful. |
| Renamed before `Published` | Retry checks matching final bytes and records completion without requesting media again. A byte change at the same length is refused. Also verified with Archive disabled. |
| Companion published first | Recovery restores the missing primary from the journal. Both metadata and required original-video companions are exercised. Moving the required video away blocks recovery. |
| Artifacts published before History, History before Archive, Archive before Completed | The first recovery under a blocked History write records failure. Retry after removing the obstruction completes with zero origin requests. The History and Archive boundaries leave one matching entry each. A matching saved History row retains its completion timestamp, and the Archive row retains its identity and recorded time. |

Each recovery asserts the same job and session IDs, the outcome on another open, output bytes or hashes, History and Archive counts, and origin requests after the cut. For supported publication, the request count after the cut is zero. The test asserts a fresh request only when transfer is still required. The same-process Stage 3E fault tests cover persistence failures as an independent layer. The executable host exercises the production service graph independently of the desktop shell. Full desktop process termination, an OS crash, and physical power loss remain unqualified.

On each runtime, 14 publication cases made zero origin requests after the cut, including the cases that safely rejected damaged or occupied destinations. The three direct HTTP cases each made one request. The active native case made one origin page request and one full media request. The evidence folders contain each case's observation and an `observation-summary.csv` with these counts.

## Media and JavaScript

- `Fixture=Stage3EHttp` and `Fixture=Stage3DRecovery` exercise exact 206, validators, 200 after replacement, malformed ranges, 416, prefix corruption, and redirects. `Fixture=Stage3FFragments` uses real HLS and DASH fragments on loopback with cancellation at the second segment and an explicit retry. The interrupted bytes stay in their prior workspace. The replacement starts with the first fragment and all frame hashes match the replacement source.
- For each reviewed binary, the raw command was `yt-dlp --ignore-config --no-playlist --no-simulate -f b -x --audio-format m4a -P <empty-directory> -o source.%(ext)s --ffmpeg-location <fixture-ffmpeg> <flags> <loopback-mp4>`. The six flag sequences were empty, `-k`, `--keep-video`, `--no-keep-video`, `-k --no-keep-video`, and `--no-keep-video -k`. The resulting file counts were 1, 2, 2, 1, 1, and 2. Original MP4 hashes matched the input.
- Queue coverage adds FFprobe stream checks, collision with a pre-existing original, failure with a missing required original, and a replacement source after publication of the companion. A destination space probe allows the source size but denies the combined result size and reserve. That run and the cancellation run keep the verified workspace source and publish no output or History row.
- The authorized online Expert run was read-only and used the build's managed Deno setting without credentials. Both exact executables reported Deno 2.9.8 and printed formats. Neither reported a Deno solve. The live acceptance test remained failed.
- For the offline test, the release zipimports were checked against the upstream SHA-256 manifests. The fixture ran each version's unmodified upstream Deno provider with EJS 0.9.0, an original preprocessed input, an empty isolated cache, and no remote components. The solver returned the expected transformed Unicode value. The selected EJS core and library SHA-256 matched the resources in both exact Windows executables. The location is `ejs-offline/<version>/result.txt`. This is a local provider result. Online player extraction and an Expert-originated solve require separate evidence. [2026.12.06 release](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) [2026.12.12 release](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12)

## Reproduction

Set `MTD_STAGE3A_YTDLP`, `MTD_STAGE3A_FFMPEG`, `MTD_STAGE3A_FFPROBE`, and `MTD_STAGE3A_DENO` to isolated verified copies. Set `MTD_STAGE3F_EVIDENCE`, `MTD_STAGE3D_RECOVERY`, `MTD_STAGE3A_EVIDENCE`, and `MTD_STAGE3D_UI` to separate temporary evidence directories per run. Optional Expert fixture inputs are `MTD_STAGE3D_OLD`, `MTD_STAGE3D_NEW`, `MTD_STAGE3D_EXPERT`, `MTD_STAGE3E_EXPERT`, and `MTD_STAGE3E_YOUTUBE`. Use a source authorized for this test.

```powershell
dotnet build ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release --no-build --filter 'Fixture=Stage3FProcess|Fixture=Stage3FFragments|Fixture=Stage3FKeepVideo|Fixture=Stage3EHttp|Fixture=Stage3DRecovery|Fixture=Stage3EDurability'
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~Stage3FOriginalVideo|FullyQualifiedName~Stage3DOptionsKeepValuesAcrossLevels|FullyQualifiedName~Stage3EFeaturesHaveExplicitResources|FullyQualifiedName~NamedPresetsAndQueueBatchRenderInBothShells|Fixture=Stage3ARealMedia'
dotnet test ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj -c Release --no-build --filter 'Fixture=Stage3EExpert|Fixture=Stage3DExpert|Fixture=Stage3EExpertLive|FullyQualifiedName~SignedRuntimeProfileTests'
dotnet test ModernTubeDownloader.Core.Tests/ModernTubeDownloader.Core.Tests.csproj -c Release -m:1 /p:UseSharedCompilation=false
& "$evidence/ejs-offline/python312/python.exe" -I scripts/Test-YtDlpBundledEjs.py "$evidence/ejs-offline/$version" "$evidence/tools/$version/yt-dlp.exe" "$evidence/tools/deno/deno.exe"
```
