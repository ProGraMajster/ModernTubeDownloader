# Stage 3D qualification

All real fixtures use approved Windows x64 yt-dlp executables with PATH excluding global FFmpeg. The Windows test build refreshes FakeTool from the same build. Source data, profiles, native output, TRX reports and rendered snapshots use isolated fixture directories.

| Slice | Evidence |
|---|---|
| 3D.0 | 24 focused tests, including a real VOD retention/publication check, archive/journal recovery and storage safety. |
| 3D.1 | 12 focused checks with 2026.12.12, including a real multistream MKV. The real media case also passed with 2026.12.06. FFprobe showed the requested video order and two audio streams. Their compressed audio hashes matched the original tracks in order. |
| 3D.2 | 17 focused checks for native argument resolution, extension policy, the existing reviewed network fixture and subtitle behavior. |
| 3D.3 | Headless Classic and Modern scenarios covered language/theme, category switching, alias search and draft retention. Portable presets verify that the local destination is omitted. |
| 3D.4 | 20 focused checks on the Expert policy, real utility/source cases and the catalog/preset regressions. Real utility cases used both approved runtimes. Help/version, format listing, JSON, optional-backend reporting, utility exit codes, cancellation and explicit export were exercised. An all-format probe for one input format made two HTTP requests. |

The integration run passed 353 targeted Windows checks and 12 portable Core checks, with production queue, archive, journal, storage, LIVE, Organizer, Batch Import, Remote, authentication, process output and preset coverage. The recovery fixture reopened the persisted application profile, retained its old prefix and published the new 262,144-byte representation after the URL served changed bytes of the same length. Publication copied a verified artifact from C: to a separate NTFS D: volume.

The supplemental suites passed four transport/UI checks and four final UI/command-palette checks. Both stable runtimes reached a local IPv6 origin from ::1 and used the expected SOCKS5 binary IPv4 address and SOCKS5h hostname. The UI tests cover isolated Expert preview, PL/EN rendering including 100% and 225%, and English fallback for the new labels across all 16 published locales. Strict full resource coverage still has inherited gaps. The final Release test build succeeded with zero warnings and errors. Native physical UI, installers and release qualification are independent.

## Evidence still required

- Strong-validator byte reuse, reliable fragmented-origin identity, corrupt and missing DASH cases, physical disk exhaustion, rate/concurrency measurements, and complete interruption coverage across History/archive/queue commits.
- Isolated HTTPS proxy trust and late interface removal. Controlled HTTP/SOCKS and IPv6 loopback cases verify specific routes.
- Multiple output containers/codecs and additional language/default/subtitle disposition checks. A single-format availability probe does not establish a general catalog request budget.
- Complete per-option Basic/Advanced metadata, translations outside PL/EN and native keyboard/DPI qualification.
- Config and alias effect planner, portable file grants, credential inputs and unsafe native options. See [Expert security contract](EXPERT-CLI-SECURITY.md).
