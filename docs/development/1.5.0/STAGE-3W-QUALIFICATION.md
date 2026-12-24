# Windows 3W qualification

Evidence root `%TEMP%/MTD-1.5.0-Stage3W-Q1`. Baseline `6596f8b`, Windows x64, SDK 11.0.101, runtime 11.0.1, ModernFormsNext 1.12.1, RichTextKit 0.4.167. Synthetic sources only. Isolation uses the [3V lab procedure](STAGE-3V-QUALIFICATION.md) with the matching copies of FFmpeg, FFprobe, Deno, Python and the two executables. AppContainer results apply to the child lab. The production process is not an OS sandbox.

| Windows yt-dlp | SHA-256 | Source |
| --- | --- | --- |
| 2026.12.06 | `ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5` | `8e2116f51251506f0f041f089695a375b528ed4b` |
| 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | `86991dfea6bcfd83eb25c29579026f60460aed13` |

## Independent controls

- Run `py -3.10 -I -B scripts/Qualify-ExpertPresentation.py source <tree>` on each reviewed source tree. The recorder covered disabled, enabled terminal, Win32 fallback and no console. Simulation sent terminal state controls with the option enabled. The progress control separately exercised a known 37% and title. Source observations are in the two yt-dlp revision JSONL files.
- Owner probe SHA-256 `0942b6def1e27c2ee622ba9fb590f2fd4adc82a7ac7259ea2c723797ebf7e195`. In each 3w-*.json the three version reads passed. Each of four baseline and four title simulations per tool made one GET with the exact title, identical stdout/stderr and no terminal sequences or media request. Each of four POSIX workaround runs exited 1 with ModuleNotFoundError for termios via pty before HTTP. The source attempts bidiv then fribidi only after the pty setup.
- Copy the repository script to local-lab. Within the isolated lab run `py310/python.exe -I -B Qualify-ExpertPresentation.py console y06.exe` and likewise for y12. Earlier console attempts failed to allocate or observe a title with detached handles. With a private hidden console and CONOUT$ stderr, console7-*.jsonl recorded two GETs (prefix and transfer), 524,288 matched bytes per case and the target title only when enabled. One prefix disconnect was reported as ConnectionAbortedError. The harness now accepts reset or abort only on the prefix request.
- [3U.1 repeat](STAGE-3U1-QUALIFICATION.md) covers the 12 network sequences and 20 decoded jobs independently.

## Application evidence

Use one fresh server lane per test. Follow the [3V commands](STAGE-3V-QUALIFICATION.md) replacing the fixture with Stage3WReal or Stage3VReal, starting Qualify-ExpertPages.py for each and setting MTD_3U_LANE and MTD_STAGE3J_EVIDENCE. Check each test result and the stop file. Names use 06/12 for version and a/b for Classic/Modern.

- Entry2 and ui1 each passed 47 tests at their respective stages. Initial compilation lacked imports. The first isolated output lacked dependencies. Visual-2 caught two ordering failures and four missing automation identifiers. The plain TextBox and raw RichTextKit repro is recorded in [#864](https://github.com/ProGraMajster/ModernFormsNext/issues/864).
- Release joint1 product SHA-256 `BB1848311FF2D533D662BB6E48E4F27184012098D5F897D575B9246DD1AE1155`, tests `235C381BD1240A3B7DB6DB3CB9410578016B3857852A1BC17D6BEC04991882A8`. All w06a1 through w12b1 and v06a1 through v12b1 passed individually. Each W lane observed the actual window Text before, during the server wait and after completion, with default, title only, direction only, both and reset. The five successful runs used equal argv after session-path normalization and identical output. Export added no GET. One error and one cancellation followed. The V lanes also preserved both same-URL responses A and B, checked private outputs, and completed an ordinary queue job. No human desktop or native clipboard test.
- Joint1's separate aggregate had one oversized request connection failure and a skipped stale theory without a lane. IsoJoint2 passed all 283 selected tests with the missing environment restored and the connection fix. Wfinal1 added Polish cross-language discovery and glyph-position checks. Its 94 passes and one failure identified a nonprinting LF in a glyph assertion. Visual-3 rechecked the line break separately and all 27 Stage3W, Stage3WStale and Stage3X cases passed using the wfinal1 product `22876C59D0266FD71C9C71723D4F9E0C2226FA88686F71BDFA6B5CD2C9768439`. The two panes matched all four ICU 76 and FriBidi reference paragraphs in Auto, LTR and RTL by glyph cluster and hit test. Additional cases covered combining marks, emoji, multiple lines, terminal controls, 16 languages, both shells and 100/150% text. A controlled clock exercised the 44/45 second boundary and a delayed result. These are separate builds, never a cumulative pass count.

## Targeted regressions

The [3V regression procedure](STAGE-3V-QUALIFICATION.md) uses the original tool paths and a fresh synthetic preset origin. Use the same filter names. The first server was stopped after regst06 failed. The continuation used origin2 and fresh output names. Each TRX below is a separate measurement with zero reported skips. The first four used wfinal1. The continuation used auth1, product SHA-256 `1E25A18F38BC8F04F9E139A53D9DF8064F8D0C8C789B190FBBC6E83EB8605EC0` and tests `570290D6EEEB9032C1A2F18D51A67665F2580C5394416F1C438DA18433A8E4C0`. Both builds had zero warnings and matching FakeTool binaries. These are development builds with concurrent work in other areas, not final candidate evidence.

| TRX | Passed | Observation |
| --- | ---: | --- |
| regsimple | 271 | Restricted config, raw arguments, utilities, metadata, shortcuts, cache, policies, presets and priority |
| regutils | 14 | Includes both explicit real-tool utility variants with print evidence |
| regexpert06 | 4 | 3S and 3T replay |
| regst06 | 3 of 4 | Changing version during a client listing reported cancellation instead of requesting a fresh listing. Restored the dedicated message and retained the late-result guard. |
| regstop06, regstop12 | 4 each | 3S stop and 3T guards after the message fix |
| regexpert12 | 4 | 3S and 3T replay |
| regp06, regp12 | 4 each | 3P replay |
| regimported06, regimported12 | 1 each | Re-import from the corresponding Classic export |

Generated the registry with `py -3.10 scripts/Update-YtDlpOptionProgress.py --output docs/development/1.5.0/YTDLP-OPTION-PROGRESS.json`, then verified with `--check`. The no-output invocation prints to stdout and left the first check stale. Catalog regression also passed with the retained Stage 3C parser-2026.12.06 capture and YTDLP-CAPABILITY-POLICY.json. The 250 public groups now include 189 integrations (48 partial), 32 baseline, 12 pending and 17 unavailable.
