# Windows 3Q.2 · Qualification

## Release identity

Local Windows checkout on work/1.5.0, .NET SDK 11.0.101, C# 15, ModernFormsNext 1.12.1. The source for the final Release build was 823f9093644c0d90c23cdb50792d11947007bf6b. Only these reports follow. The [report](STAGE-3Q2-REPORT.md) contains the language-by-language inventory.

| Application | Module version ID | SHA-256 |
|---|---|---|
| Entry ed89bce | 9f7ccf06-cdd1-43a0-8932-e9e0ef5d5acd | C35797F6BAFEB6A5128926FDB2064496006FC093B88E9A2D28A709E52B2C8DA2 |
| Final 823f909 | 7c6b27c7-7307-4348-9561-7f0cb8033255 | FB9CF56E4AEE4E038382FF9077B7538A47313799223641F0732B3EED4B1F87DF |

Final test DLL SHA-256 was 02E2469483E59C479503F595414263F5DF43B446583B93172D1923267A7F8444. Build time was 14.67 s with zero warnings and zero errors. All final test runs used these binaries with --no-build. The receipts are retained outside Git under `%TEMP%\MTD-1.5.0-Stage3Q12-Q1`. Baseline TRX files under `%TEMP%\MTD-1.5.0-Stage3Q-Q1` were read in place.

## Failure analysis

1. The unchanged Release test LocaleResourceTests.EveryPublishedLocaleIsCompleteAndFormatsWithItsDeclaredCulture failed at Assert.Empty in q2before (0/1). The first affected locale was de-DE. Queue.MetadataUnavailable came first, followed by Queue.MetadataLoading, Tools.Storage.Reason.ReviewedProfile, Diagnostics.Center.Counters and Diagnostics.Center.StderrRows.
2. Independently parse each UTF-8 JSON object as key-value pairs before materializing a dictionary. Compare the exact key set, nonblank values, Unicode integrity, newlines and sorted format occurrences to English. Reading the individual manifest streams from ModernTubeDownloader.dll and hashing with SHA-256 matched 16/16 source files both before and after the changes. No fallback participated. The only structural differences at entry were the 3,136 missing pairs. The final 38,080 entries had zero missing, extra, duplicate, empty, Unicode, newline, composite format or argument discrepancies.
3. Before filling any gaps, q2aggregate reported all 14 affected locales together with 224 missing keys each. Existing tests reject duplicate JSON, broken braces, unknown keys, empty strings, invalid characters and wrong indices. The new synthetic test includes a missing last-locale entry, a lost repetition, a changed format and valid reordering.
4. The intermediate 88d212a build passed completeness but failed the added literal test in locales (69/70) and boundary (270/271) on Polish template guidance. The raw literal audit then identified the German JSON example. The two original values were corrected and the tests extended. These diagnostic runs are excluded from final totals.
5. The final operational test formats Expert.Result with a version, integer exit code, double elapsed seconds and integer file count. It also checks zero and five- or six-digit counts in selection and archive messages, a long byte count and Polish, Japanese, Korean and Chinese text, and a short culture-specific date/time string in History. Each dictionary is also formatted through the original full pass. Locale persistence, alias handling, change events, failed settings writes, retry, search, the language picker, the Remote catalog and 3Q/3Q.1 strings are covered.

## Control coverage

ModernFormsTestHost opened the real Classic and Modern Dashboard owners at 1200 × 900 with a 690 × 690 advanced editor. Each ran in English, Polish, German and Japanese at application text scales of 100% and 150% with the dark theme. The test measures actual text using the current style, checks the search hint, Find Next, Apply and Cancel, follows archive and header searches, checks archive mode and network labels, triggers unmatched search and invalid network feedback, verifies that validation keeps the modal open and closes it with Cancel.

The first measured run (q2ui2) exposed fit problems in 14 of 16 combinations. Examples included a 21.28 px caption in a 20 px row, a Find Next label requiring 115.72 px plus padding in a 120 px button, and a Japanese warning requiring 423.91 px in 420 px. After reflow, q2ui3 passed 16/16. The final localesQ2 run repeated all 16 successfully.

No manual native window review, OS DPI matrix, assistive technology session, physical display or native-speaker review was performed. Other dialogs, themes, layouts, languages and font fallback outside this sample still require visual assessment. A measured label fit does not certify every glyph, wrapping choice or interaction.

## Reproduction

Use a fresh external root, the tool variables, fixture preparation, loopback origin, existing 3P export and Invoke-SponsorQualification from [3Q reproduction](STAGE-3Q-QUALIFICATION.md#reproduction). Build once with the following command and reuse that assembly for every filter. The short check for subsequent edits is in the [maintenance section](STAGE-3Q2-REPORT.md#maintenance).

```powershell
$project = 'ModernTubeDownloader.Tests/ModernTubeDownloader.Tests.csproj'
dotnet build $project -c Release -m:1 /p:UseSharedCompilation=false --no-restore
$localeFilter = 'FullyQualifiedName~LocaleResourceTests|FullyQualifiedName~LocalePickerPresentationTests|FullyQualifiedName~RemoteLocaleRegistryTests|FullyQualifiedName~LocalizationAndAppearanceTests|FullyQualifiedName~SettingsLanguageWriteFailure|FullyQualifiedName~RepeatedSettingsReflowKeepsLanguage|FullyQualifiedName~SettingsOptionSearchTests|FullyQualifiedName~EveryPublishedLocale|FullyQualifiedName~EveryActiveLanguage|FullyQualifiedName~EveryTranslation|FullyQualifiedName~DirectSelectionResources|FullyQualifiedName~PackagingResources|FullyQualifiedName~NativeProcessorCannotReceiveSourceHeaders|FullyQualifiedName~EveryPublishedLanguage|FullyQualifiedName~ActiveLanguages|Fixture=Stage3Q2'
Invoke-SponsorQualification 'localesQ2' $localeFilter
```

Repeat the original five filters unchanged, naming boundary as boundaryQ2. Run the [3Q.1 additional cases](STAGE-3Q1-QUALIFICATION.md#reproduction) as new06 and new12 with the corresponding executable, sponsor source and replay pages. Use a separate evidence folder per invocation. Run Qualify-SponsorBlock.py check for each original final profile and Measure-DefaultSponsorBlock.py for each new profile. Keep the latter exit status separate. Stop the fixture origin through its own stop file.

To compare runs, read the TRX UnitTestResult elements and retain the entire testName attribute including theory arguments. Compare set differences within each corresponding run, compare outcomes on the intersection and then take the union across runs. Keep executable versions in the execution count even where display names repeat.

## Final Release runs

| Receipt | Compared with | Earlier passed / total | Final passed / total | TRX wall time |
|---|---|---:|---:|---:|
| boundaryQ2 | 3Q boundary | 268/269 | 271/271 | 48 s |
| prior | 3Q prior, 3O and 3P replay | 11/11 | 11/11 | 252 s |
| media | 3Q media | 16/16 | 16/16 | 288 s |
| final06 | 3Q real tools 2026.12.06 | 10/10 | 10/10 | 220 s |
| final12 | 3Q real tools 2026.12.12 | 10/10 | 10/10 | 220 s |
| **Five original filters** | **3Q** | **315/316** | **318/318** | |
| new06 | 3Q.1 newQ106 | 15/15 | 15/15 | 217 s |
| new12 | 3Q.1 newQ112 | 15/15 | 15/15 | 219 s |
| localesQ2 | Focused localization and controls | — | 70/70 | 25 s |
| **All eight runs** | | | **418/418** | |

The five filters moved from 305/306 to 308/308 distinct parameterized cases. All previous names were retained. EveryPublishedLocaleIsCompleteAndFormatsWithItsDeclaredCulture changed from failed to passed. The two additions in LocaleResourceTests are OperationalMessagesUseTheDeclaredCultureAndRealArgumentTypes and SummaryIncludesLastLocaleAndCountsRepeatedArgumentsAndFormatChanges. The other four sets have identical names and outcomes. The earlier intermittent Modern search failure from 3Q.1 did not recur here. Its root cause remains unconfirmed.

Both additional 3Q.1 sets had identical names and outcomes to their prior runs. Each includes three policy or transport tests and twelve editor cases with real tools, local replay and controlled segment responses. The localization run shares 15 cases with the other runs. Across all eight runs 378/378 distinct cases passed, zero skipped. These are targeted regressions. Wall times overlap and are rounded to whole seconds.

## Independent decoded media checks

The [3Q.1 oracle and thresholds](STAGE-3Q1-QUALIFICATION.md#decoded-media) were applied unchanged on the 24-second, 25 fps synthetic source. Both final06 and final12 returned success for the original checks, each with 12 files and 792/792 picture and tone pairs (1,584/1,584 total). Explicitly approved precise removal produced 500 frames and 20 seconds. Mark preserved the 600 video frames and encoded streams.

The native checks on the actual default-route publications returned **FAIL** (exit 1 for both tools). The results below are per executable. Passing the warning and status tests does not establish cut accuracy.

| Native publication | Video start / length (s) | Audio start / length (s) | Frames | Failed pairs |
|---|---|---|---:|---:|
| Off MP4 | 0 / 24 | 0 / 24 | 600 | 0/72 |
| Mark MKV, each interval | 0 / 24 | 0 / 24.021 | 600 | 0/72 |
| Remove MP4, 4–8 s | 0.021328 / 20 | 0 / 20.021333 | 502 | 16/60 |
| Remove MP4, 14–18 s | 0.021328 / 20 | 0 / 20.021333 | 502 | 6/60 |

The native stream-copy results exceed the 500 ±1 limit and miss boundary samples. This remains a media limitation independent of localization. The application warns about this route and leaves re-encoding under explicit user control. No media, queue, consent or option registry behavior changed in 3Q.2.

## Preservation and checks

The option progress check and Git whitespace checks passed. The inventory remains at 250 groups, 317 spellings, 179 integrations including 44 partial, 32 baseline, 22 pending and 17 unavailable. All 81 synthetic 3F.5 marker hashes matched their existing manifest. No prior receipts or user profiles were edited. Both owned fixture servers were stopped through their own stop files. The existing shared output trees were retained. The untracked AGENTS.md and 1.4.1 publication report were left alone. Master and the peeled v1.4.1 tag still point to adb46a5.

| Logical bytes | Before 3Q.1 | Before final 3Q.2 qualification | After tests, before report commit |
|---|---:|---:|---:|
| Checkout including Git | 3,450,940,121 | 3,453,556,919 | 3,454,299,965 |
| Application bin | 1,232,120,371 | 1,232,183,143 | 1,232,382,315 |
| Test bin | 990,278,703 | 990,391,435 | 990,591,139 |
| External evidence for these two steps | 0 | 51,663,052 | 85,940,230 |

The bin rows are included in the checkout. Free space on C was 584.571, 565.767 and 560.773 GiB at the three measurements. These volume readings include unrelated activity. No space recovery is claimed.
