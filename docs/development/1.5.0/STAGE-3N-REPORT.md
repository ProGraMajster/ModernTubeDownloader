# Windows 3N — Built-in yt-dlp presets

## Entry points

In Classic or Modern Dashboard open the command palette and select **yt-dlp Expert CLI**. Pick a reviewed runtime, search for `-t` or a preset name, and insert a pair. A pair alone is enough to inspect the expansion. For a real simulation, enter a single address after the options and select **Run**. For example, replace the placeholder with an authorized VOD source in each of these commands.

```text
-t mp4 -t mkv -- https://example.invalid/video
--preset-alias mkv --preset-alias mp4 -- https://example.invalid/video
```

The first order retains the MP4 sort and requests MKV for merge and remux. The reverse order retains the same sort and requests MP4 for both. The console displays the actual selection ID. Container work belongs to the download phase. The simulation has no video publication, queue, History or Download Archive effects.

In either shell, analyze a single ordinary VOD in **Downloads**. Open **Advanced**, switch the editor level to **Advanced** and choose **yt-dlp presets**. Searching for `--preset-alias` also locates the category. Choose a name and **Review**. Compare the field changes. Select **Apply** in that category to update the draft, then **Apply** at the bottom to accept the editor. **Cancel** discards the draft. Add the video through the normal Downloads action. Changing the picker invalidates the prior approval. A second confirmation cannot apply the same reviewed draft again.

| Name | Reviewed upstream effects | Expert execution | Single VOD projection |
|---|---|---|---|
| mp3 | `-f ba[acodec^=mp3]/ba/b -x --audio-format mp3` | Select the preferred MP3 audio, another audio track or the best combined source | Native selector and MP3 extraction, retaining a suitable source or converting as needed |
| aac | `-f ba[acodec^=aac]/ba[acodec^=mp4a.40.]/ba/b -x --audio-format aac` | Select AAC, then MP4A, then the audio or combined fallback | AAC extraction. File extension and demuxer can differ |
| mp4 | `--merge-output-format mp4 --remux-video mp4 -S vcodec:h264,lang,quality,res,fps,hdr:12,acodec:aac` | Ordered native sort and video selection | Preserve prior sort calls, append MP4 preferences and set both container fields. H.264 is a preference |
| mkv | `--merge-output-format mkv --remux-video mkv` | Video selection with existing sort. Changing the container alone does not reorder streams | Merge split streams or stream-copy a complete input to MKV |
| sleep | `--sleep-subtitles 5 --sleep-requests 0.75 --sleep-interval 10 --max-sleep-interval 20` | Extraction pacing only | All four decimal values persist. Apply media and subtitle waits in their respective invocations |

## Ownership and limitations

The checkout began at `3a98be66c67bcede5743adc0d7e54df6dfb10d27` on `work/1.5.0`, including `bcca7df`, `c89c416` and `3a98be6`. The two existing untracked files were left alone. Master and peeled v1.4.1 both resolved to `adb46a5961c69d270e4ed872e0a6cd383981b493`. No new worktree or change to the hotfix base. The work uses .NET SDK 11.0.101, C# 15 and ModernFormsNext 1.12.1.

Issue review covered [#108](https://github.com/ProGraMajster/ModernTubeDownloader/issues/108), [#110](https://github.com/ProGraMajster/ModernTubeDownloader/issues/110), [#111](https://github.com/ProGraMajster/ModernTubeDownloader/issues/111), [#112](https://github.com/ProGraMajster/ModernTubeDownloader/issues/112), [#113](https://github.com/ProGraMajster/ModernTubeDownloader/issues/113), [#115](https://github.com/ProGraMajster/ModernTubeDownloader/issues/115), [#118](https://github.com/ProGraMajster/ModernTubeDownloader/issues/118) and [#119](https://github.com/ProGraMajster/ModernTubeDownloader/issues/119). This slice addresses one public option group across those boundaries. All issues remain open.

* Core matches the spelling through the existing option catalog. The reviewed expansion data covers two exact Windows x64 releases. A new release needs a parser and binary comparison before enabling the table for that release. A new signed runtime alone cannot enable expansion. The legacy spelling catalog retains its existing identity for saved jobs.
* Expert preserves field order, source files, nested alias provenance and overrides. Repeated sort programs pass through in occurrence order. The pinned runtime gives later sort calls higher priority. The bounded exception for explicit fields covers MP4/MKV merge or remux and `res` or the exact MP4 sort. Standalone use of those fields stays blocked. Native short clusters and arbitrary explicit expansions are outside this grammar.
* Expert permits single-source simulation with approved presentation and print options. It projects only selector, sort and extraction pacing. With no explicit selector it models a merger-capable ordinary VOD using `bv*+ba/b`. It suppresses native FFmpeg discovery. No output conversion or media delay is claimed. The 45-second tree deadline, bounded capture, config review and one effective cache policy remain active.
* Downloads reads the active tool's hash and local trust without starting discovery. The review requires installed FFmpeg and FFprobe. Confirmation repeats the check and verifies that the current and proposed intents still match. Validation happens before mutation and a round-trip mismatch restores changed controls. Conflicts such as MP4 sorting on an exact ID, simultaneous audio extraction and remux, incompatible subtitle embedding or working audio prevent application.
* The editor can apply another compatible choice to the current draft. Named MTD presets remain separate, even when named `mkv` or `mp3`. The new category is absent from named preset editing, playlist and queue editing, Batch, Remote, LIVE and automation. The legacy tokenizer rejects raw preset aliases. No config, source or command is imported from Expert.
* Admission freezes existing typed fields. Schema 2 supports simple media values. The archive-enabled trials used schema 6. The existing job reader validates the saved intent, and the runner checks the actual leased runtime, FFmpeg and FFprobe on each attempt. A retry or restart has no preset name to expand. There is no new queue, archive, schema or QueueMetadata migration.

## Option accounting

| Counter | Before | After |
|---|---:|---:|
| Public groups | 250 | 250 |
| Spellings | 317 | 317 |
| Integrated | 175 | 176 |
| Partial within integrated | 41 | 42 |
| Existing baseline | 32 | 32 |
| Pending | 26 | 25 |
| Unavailable | 17 | 17 |

`-t` and `--preset-alias` share one canonical registration. The status is `managed-partial` based on real selection and verified output. Expert projects only permitted analysis effects, while VOD accepts representable typed choices. No extra count for the five names, config aliases, sort, audio, containers or pacing. See [qualification](STAGE-3N-QUALIFICATION.md), [configuration](EXPERT-CLI-CONFIG-AND-EFFECTS.md) and [the generated ledger](YTDLP-OPTION-PROGRESS.json).
