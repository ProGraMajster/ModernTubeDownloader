# Android runtime performance

Stage 2C measures a small generated fixture. Its timing characterizes the tested environment and startup architecture.

| Measurement | Source and interpretation |
| --- | --- |
| APK and component footprint | APK byte length and per-file APK inspection. Runtime archive, native tool bundle and .NET runtime are measured independently. Installed storage also includes extracted native files and the Python asset archive's expanded contents. |
| Cold Activity launch | ADB `am start -W` on the isolated emulator. Runtime readiness waits for native and catalog verification, first extraction and the Python/tool check. |
| Interpreter initialization | Native monotonic elapsed time restricted to `PyConfig` and initialization. Python import timing is reported independently in the readiness frame. |
| Metadata, download and postprocessing | One worker completion per operation. The payload reports milliseconds after Python starts executing the protocol. A separate process is used for each operation. |
| Memory | Worker-reported `VmHWM`, `VmRSS` and sampled PSS when readable, plus parent process ADB meminfo when available. `getrusage` peak may include the fork/exec high-water mark and is reported as a separate field. These numbers cannot be summed into maximum simultaneous app-wide usage. |
| Lifetime | Fixture runs several downloads, cancels after observed bytes and verifies that a new operation can complete. One snapshot after each bounded run can observe residual process state. |

Detailed readings are indexed in the [stage report](STAGE-2C-REPORT.md#validation). Physical startup, thermal behavior, long downloads and peak combined memory across the app and each child remain pending. A warm persistent interpreter is a future benchmark candidate if physical startup makes the present isolated design too expensive.

| Footprint (bytes) | ARM64 | x86_64 |
| --- | ---: | ---: |
| Signed APK | 80,394,888 | 85,064,253 |
| Python, wheels and test assets archive | 18,940,868 | 19,036,382 |
| Expanded asset payload | 68,087,616 | 68,410,108 |
| FFmpeg, FFprobe, shared libav, resampling, scaling and C++ runtime as installed native files | 44,742,832 | 58,321,888 |
| CPython, OpenSSL and SQLite shared files outside the asset archive | 12,644,936 | 12,664,328 |
| QuickJS-ng CLI | 1,221,360 | 1,280,280 |

These are component lengths from the build. APK compression and file duplication between the installed package and the extracted files affect actual storage usage.

The final x86_64/API 34 fixture measured a 1,040 ms cold Activity launch, 2,033 ms package preparation, 31–59 ms per CPython initialization, 712 ms to import the readiness modules, and 3,264 ms for the first metadata operation. The fixture took 31.7 seconds from the first package-verification event to `FIXTURE_PASS`. Worker PSS samples ranged from 61,737 to 79,706 KiB, and the highest observed worker `VmHWM` was 82,280 KiB. After the run, the app's PSS was 196,378 KiB and no worker remained in the process listing. The earlier rotation run and this final run use the same test AVD. These readings were not collected on an ARM64 phone.

## Stage 2C.1 physical measurement protocol

Use the signed baseline on the [qualified handset](ANDROID-PHYSICAL-DEVICE-QUALIFICATION.md). Record the Activity launch separately from `RUNTIME_READY`. Distinguish first-run extraction, a fresh process with assets cached, and returning to the existing Activity. The runtime manifest hash binds the measurements to the APK's dependency tuple.

Use `PACKAGE_VERIFIED.preparationMs`, `PYTHON_INITIALIZED.durationMs`, `RUNTIME_READY.importsMs`, complete worker durations and timestamped fixture events. Record the observed bytes and speed at transfer cancellation. Measure postprocessing separately only where FFmpeg can be attributed to the running job and the phase boundary is captured. Sample the app's PSS with package-scoped `dumpsys meminfo`; use worker-reported RSS, `VmHWM` and PSS as separate process values. Check child process presence at a defined point after each operation. Report installed code and native sizes separately from the expanded signed asset lengths; app-private allocation requires an Android-provided measurement. Compare timings across rows using the same fixture and measurement definition.

| Observation | Physical NX769J / API 36 / 4 KiB | Stage 2C x86_64 / API 34 / 4 KiB |
| --- | ---: | ---: |
| First cold Activity `TotalTime` | 490 ms | 1,040 ms |
| Hot Activity return during a fixture | 61 ms | NOT TESTED |
| First package preparation including extraction | 548 ms | 2,033 ms |
| CPython initialization | 28 ms at readiness; 29–43 ms in the sampled fixture workers | 31–59 ms across observed workers |
| Readiness imports | 584 ms | 712 ms |
| First fixture metadata worker duration | 2,655 ms | 3,264 ms |
| Controlled cancelled transfer speed | 1,228,723 bytes/s after 523,264 observed bytes | 1,217,431 bytes/s after 523,264 observed bytes |
| Fixture worker RSS sample | 75,452–86,284 KiB | See original worker frames |
| Fixture worker PSS sample | 72,492–83,182 KiB | 61,737–79,706 KiB |
| Highest fixture worker `VmHWM` observed | 91,748 KiB | 82,280 KiB |
| App PSS sample | 221,178 KiB after readiness | 196,378 KiB after the fixture, a different lifecycle point |

The physical fixture took 21.228 seconds between its first Python event and `FIXTURE_PASS`. The earlier 31.7-second emulator figure starts at package verification and includes readiness. The installed base APK was 80,394,888 bytes and the Android-reported native `lib` directory used 97,339 KiB. The verified archive describes 68,087,616 expanded bytes. Android's shell could not measure the private extracted tree or all compiled app files. After the fixture, the package UID had only the app process. These are bounded first-run and fixture measurements for one model.

With the verified candidate assets cached, a post-stop cold Activity start took 417 ms and package preparation took 133 ms. The candidate's final app PSS after the short MDN audio test was 213,129 KiB. Separate worker samples reported 71,797 KiB PSS at the end of the successful live YouTube analysis, 64,169 KiB at the end of the corresponding video download, and 56,688 KiB after the recovery AAC output. These samples cover different processes and phases. A short baseline MDN audio job completed in 2,991 ms. The candidate's recovery audio operation took 38,498 ms end to end on the restored network. A standalone postprocessing duration remains PARTIAL because the traces did not reliably separate FFmpeg version checks from actual media conversion. [Physical lifecycle and conversion results](ANDROID-RUNTIME-REGRESSION-REPORT.md)
