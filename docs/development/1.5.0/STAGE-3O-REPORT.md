# Windows 3O — YouTube comment order and limits

## Result

Classic and Modern Dashboard use the existing Advanced → Comments editor. Select Save comments, enable the video JSON, choose **Top comments**, enter **25** and select **2** replies per thread. The preview names the JSON and includes replies in the total. **Newest first** with **0** replies requests only roots. Disabling comments leaves ordinary video JSON available. Each of the 16 active language catalogs includes the controls, validation and explanation of provider discretion.

The controlled run on both approved Windows builds produced **21 roots and four replies** for Top. Exported entries 2 and 3 link to entry 1. Entries 5 and 6 link to entry 4. Newest produced **25 roots and no replies**. The extractor used different header continuations. These are fixture results. The live provider chooses the order and can return fewer entries. MTD never ranks locally or requests extra pages to backfill filtered replies.

## Ownership and scope

- `YtDlpCommentOptions` carries a defined order, total and per-thread limit. The output policy requires a positive comment choice and explicit JSON. Portable and local preset readers reject malformed fields. No text box accepts flags, tokens or extractor names.
- Local preparation and fresh job metadata verify public YouTube VOD, matching source and ID. Schema 12 binds the ID to the frozen override. The runner resolves the reviewed lease, composes a single mapping and validates the response identity again. See [migration](YTDLP-JOB-SNAPSHOT-MIGRATION.md) and [authentication](YTDLP-AUTHENTICATION-AND-EXTRACTORS.md).
- Batch requires a named preset and an explicit set of approved rows. The bulk action guards against an empty selection expanding to every visible row. Automatic Batch rejects the override. Direct playlist and search-list admission cannot use the override. Search and playlist analysis remain separate from retrieval.
- The ordinary media invocation has no comment flags. The comment step follows duplicate handling, archive decisions and local artifact verification. It keeps the original time, pacing, stream and byte budgets. Retries reuse the journal and the saved request. See [publication](ARTIFACT-PUBLICATION-AND-RECOVERY.md) and [public JSON](YTDLP-OUTPUT-TEMPLATES.md).
- The public entry contains only text, optional time and optional one-based link. Transient comment IDs support duplicate and thread checks. A rejected reply cannot reappear under a different parent. A missing parent leaves the link absent. The job, diagnostics, thumbnails, shortcuts and MKV attachment receive no discussion payload.
- Web Remote hides positive comment presets and rejects a direct preset ID. No raw extractor argument was enabled in ordinary arguments, Expert config, automation, LIVE, Remote or PWA. No Android, framework, version, tag, publication or GitHub issue change was made.

## Baseline and accounting

The existing `work/1.5.0` checkout began at `4ff7aba016acb2875ffb403b09db9cc7806e6dec`. Preserved 3N.1 (`7df4b87`, `9164798`, `eac23ff`, `530863d`) and 3N.2 (`e0c9ee4`, `8582d77`, `f8dd0e6`, `4ff7aba`). The pre-existing untracked maintenance instructions and 1.4.1 publication report remain outside the commits. The hotfix base on `master` and peeled `v1.4.1` remains `adb46a5961c69d270e4ed872e0a6cd383981b493`.

Reviewed [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110), [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [#116](https://github.com/ProGraMajster/ModernTubeDownloader/issues/116), [#117](https://github.com/ProGraMajster/ModernTubeDownloader/issues/117) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). This work qualifies one Windows subset of the extractor family.

| Ledger | Groups | Spellings | Integrated | Partial within integrated | Earlier baseline | Pending | Unavailable |
|---|---:|---:|---:|---:|---:|---:|---:|
| Before | 250 | 317 | 176 | 42 | 32 | 25 | 17 |
| After | 250 | 317 | 177 | 43 | 32 | 24 | 17 |

Only `--extractor-args` moves to `managed-partial`. Its keys and the existing comment switches contribute no additional groups. The [qualification record](STAGE-3O-QUALIFICATION.md) separates native behavior, MTD filtering, full transfer and recovery evidence.
