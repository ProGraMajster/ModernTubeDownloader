# Stage 3E qualification

The scoped Release build used .NET 11, C# 15, ModernFormsNext 1.12.1 and freshly built FakeTool. Real loopback media tests used the two exact reviewed Windows x64 yt-dlp builds. The test PATH excluded global FFmpeg; the fixtures supplied explicit FFmpeg/FFprobe and Deno paths. Queue, archive, History and Expert files lived under disposable profiles. Evidence, TRX files and media payloads remained in the isolated test directory outside the checkout.

| Slice | Result and boundary |
|---|---|
| Signed runtime trust | 6 passed. Test-key publication/rotation, expiry and offline withdrawals, rollback, altered signatures, rejected policy IDs, interrupted-write recovery and lease behavior. The maintainer file-based CLI generated, signed and verified a test envelope and rejected its replaced payload. Qualification also fixed the CLI's dependency on reflection-based JSON serialization in file-based runs. Production activation awaits the owner-approved public trust set. |
| Direct and native transfer | 19 passed with 2026.12.06 and 19 with 2026.12.12. Strong/weak validators, same-length representation replacement, malformed range, 416, prefix corruption and redirect. The direct and native queue paths reconstructed AppServices from persisted state and checked the retained prefix and eventual artifact. |
| Real Windows media | The compound media fixture passed once per runtime. It probed real JPEG, PNG and WebP output, subtitle sidecars and media operations, including sorted HLS, recode/extraction, MKV track order, audio language/default markers, and encoded stream integrity. Non-MKV multistream combinations, forced subtitle dispositions and interrupted muxing remain unqualified. |
| Expert local execution | 24 passed in the Stage 3E.3 run. The later combined run passed 25, comprising 13 Expert cases and 12 durability/compatibility cases. Native report creation, intent validation, config hashes, alias resolution, blocked effects, cancellation and scoped format listing were exercised. Cases repeated across the two runs are counted separately here. |
| Expert live JavaScript | Partial. Both approved binaries reported the owned Deno runtime. On the final attempt 2026.12.06 printed a format table without starting the solver, and 2026.12.12 asked for bot confirmation, before any solve. The live test failed its solver criterion for both. The initial attempt also did not provide solver evidence. No private credentials or eligibility changes were used. |
| Publication and replay | Stage 3E tests used a completed publication and blocked History and Download Archive writes in disposable directories, plus a controlled queue checkpoint failure. Reopened services replayed by job ID without another publication and preserved one History row and one Archive record where applicable. Existing staged and after-promotion journal fixtures separately replayed the publication. Actual application process kill or power loss was not executed. |
| Snapshot and settings | Serialized and reopened schemas 1–8 through queue persistence. 29 legacy settings, preset and locale-alias cases passed in the combined migration run. This used synthetic profiles and did not update an installed 1.4.1 profile. |
| UI and locales | 6 scoped headless tests passed, including explicit values for 20 Stage 3E keys in all 16 locales. The strict whole-catalog test failed. The fourteen locales other than English and Polish each have 222 pre-existing missing keys, down from 226 at the Stage 3D baseline. Physical Windows focus, assistive technology, resizing, text scale and desktop DPI qualification remain outstanding. |
| Portable Core and catalog | 12 Core tests passed. The pinned catalog regression and generated progress join passed. The two captures have byte-identical help and parser files. No Android device run or release qualification was performed. |

The final focused rebuild passed with zero warnings and zero errors. Its 19 durability, profile and headless checks passed after the configuration re-review and appearance fixes.

## Selected versus all-format probing

The test served an eight-variant HLS catalog on loopback. One playlist returned 404 and one added a 350 ms delay. Counts are variant playlist requests, including repeated requests to a variant. Duration includes the yt-dlp process startup. This is one small run per build, so the timings do not establish an upstream or production latency budget. All-format probing remains explicit.

| Windows yt-dlp | Selected check | All-format check |
|---|---:|---:|
| 2026.12.06 | 2 requests, 1,380 ms | 9 requests, 1,859 ms |
| 2026.12.12 | 2 requests, 2,663 ms | 9 requests, 2,186 ms |

## Reproduce the gates

Run the Release filters `SignedRuntimeProfileTests`, `Fixture=Stage3EHttp`, `Fixture=Stage3DRecovery`, `Fixture=Stage3ARealMedia`, `Fixture=Stage3DExpert`, `Fixture=Stage3EExpert` and `Fixture=Stage3EDurability`. Set the runtime and evidence environment variables called out by the test fixtures. Also run the focused desktop tests in `Stage3DOptionsUiTests.cs`, legacy settings/preset tests and portable Core. The opt-in `Fixture=Stage3EExpertLive` requires an authorized current source and records only classified evidence. Do not equate an enabled JavaScript engine with a successful solve. [Test strategy](TEST-STRATEGY.md)
