# yt-dlp runtime compatibility

The approved Stage 2B profile is the official Windows x64 `yt-dlp.exe` version `2026.12.06` with SHA-256 `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5`. The reviewed subtitle catalog was derived from parser commit `8e2116f51251506f0f041f089695a375b528ed4b`. The version string alone cannot activate the profile. The same bytes have the same capabilities when selected through a custom path. [Release assets and checksums](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.06) · [Pinned parser](https://github.com/yt-dlp/yt-dlp/blob/8e2116f51251506f0f041f089695a375b528ed4b/yt_dlp/options.py)

| Evidence | Decision |
| --- | --- |
| Exact reviewed asset and reported version | Enable the reviewed subtitle policy, including explicit native write negations and application-owned embedding. |
| Newer or older managed release | Keep established operations available. For typed subtitles, emit only the historical baseline switches advertised by the active executable. |
| Same-version different digest, unrecognized version format or custom build | Apply the same bounded compatibility route. Record the observed executable architecture, managed/custom origin and digest. |
| Help omits a required historical switch or a probe fails | Fail the saved subtitle operation with a stable compatibility reason. The queue menu opens the existing Desktop preparation and options review. |
| Required tool cannot be acquired | Use existing readiness checks before admission. Fail a typed invocation with a components reason if an acquired dependency disappears or is unavailable when needed. |
| Source has no matching tracks | Preserve the established completion warning. This is a source limitation, distinct from a missing runtime option. |

## Lease and cache

The Stage 3A format/audio/merge/remux profile activates on the exact reviewed Windows executable tuple shown above. A help-compatible custom build, older/newer version, or a replaced executable cannot activate the typed media plan. The runner reports a saved-option runtime gate and holds the verified executable through execution. Existing subtitle fallback applies only to its own policy. FFmpeg encoder and muxer lists are inspected under the current tool lease for the requested conversion. FFprobe verifies actual result streams after the run. [Windows media qualification](YTDLP-MEDIA-QUALIFICATION.md)

Stage 3B uses a registry keyed by version, PE architecture, variant and SHA-256. A registered release must explicitly allow the saved policy. Runtime evidence and composition both check the selected identity. The registry currently contains one qualified Windows binary. If ToolManager activates an unreviewed newer release after leases drain, baseline operations keep their existing routes and saved typed media remains blocked with a compatibility reason. The queue retains intent and can resume when a compatible executable is selected. Automatic per-job selection of a retained reviewed binary and a second qualified profile remain follow-up work. [Qualification](STAGE-3B-QUALIFICATION.md)

`YtDlpRuntimeVerifier` opens a read-sharing handle after `ToolManager` issues the lease and holds it through the subtitle invocation. The handle prevents writes and replacement while its bytes are inspected and executed. A bounded cache is indexed by the leased path, managed/custom origin, Windows volume and file ID, creation/write/change timestamps and length. A different file, in-place content change or path change misses the cache. Where the filesystem does not supply these identity fields, the verifier hashes again under the lease. Single/playlist metadata, ordinary VOD, source preview and LIVE do not run the subtitle probe on their own. [Windows file ID](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info) · [Windows file timestamps](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_basic_info)

On a cache miss the verifier identifies the executable and runs `--ignore-config --version`. It runs bounded `--ignore-config --help` for fallback only. Both probes run through the Windows process owner, use a shared 15-second deadline, and carry no source, user options, credentials or application config. Advertised spellings in fallback establish syntax eligibility only. The profile does not infer general semantic equivalence from help or activate newly discovered options.

## Refresh a reviewed profile

The embedded Windows registry admits the exact stable x64 2026.12.06 and 2026.12.12 executables for the reviewed policies. An eligible typed job uses a retained runtime if the active tool cannot fulfill the policy. A bound typed partial workspace also requires the same yt-dlp digest. Signed updates of policy metadata are designed separately from application code. [Multi-version runtime](YTDLP-MULTI-VERSION-RUNTIME.md)

Capture the actual release and immutable parser files using the [matrix reproduction procedure](YTDLP-CAPABILITY-MATRIX.md#reproduce-and-refresh). Review the generated diff, alias/arity changes, post-parse validation, interactions and defaults. Export the candidate parser facts to a disposable directory:

```powershell
py -3.10 scripts/Update-YtDlpOptionCatalog.py $inventory --format runtime-subtitles --output (Join-Path $root 'subtitle-facts.json')
```

Compare the candidate to `ReviewedSubtitleOptions.json`, update the explicit executable tuple and policy only after review, and run the focused fake and real qualification. The generation command cannot activate a profile. Maintain old snapshot policies while supported jobs reference them, or add an explicit intent-preserving migration and review path before changing the catalog identity. An Android runtime uses a distinct build and qualification profile based on the packaged interpreter, native dependencies, ABI and Android version. [Stage 2C plan](ANDROID-RUNTIME-POC-PLAN.md)
