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
