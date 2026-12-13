# yt-dlp job snapshots and settings migration

New VOD admissions on the Windows host store an additive `ytDlpOptionSnapshot` on the canonical queue row. Its schema, policy ID, parser catalog identity, local target (no paired host ID), subtitle context, normalized non-secret values and their provenance travel with the queue ID. It records required tool roles, expected artifacts and an opaque revision reference for active legacy arguments. Runtime version and credentials are acquired per attempt. The snapshot contains no raw arguments, cookie path, signed URL or other source URL.

| Event | Behavior |
| --- | --- |
| New Desktop, Batch or approved Remote job | The canonical admission service freezes the accepted options. Batch validates options before journaling the intent and preserves the existing intent → queue checkpoint → linked journal ordering. |
| Retry, cancellation, recovery or restart | The existing queue transitions retain the snapshot. A retry resolves today’s runtime against the saved intent. An unavailable or incompatible option produces a stable reason. |
| Global subtitle settings or preset edited/deleted | The saved selection and provenance stay in the job. The next admission resolves preferences again. |
| User explicitly edits a queued job or applies a preset | The accepted edit replaces the subtitle snapshot in the same queue update. A failed job can reopen the normal preparation flow with **Review options and add again**. The user confirms the new job. |
| Saved job from 1.4.1 | A missing snapshot keeps the existing serialized subtitle preferences and guarded behavior. There is no automatic conversion at load. |
| Unknown or inconsistent schema/policy | Preserve the raw payload using the queue serializer. The executor rejects unsupported intent and lets the user review the source and options. Other saved jobs remain available. |

The subtitle snapshot covers this typed family. Other job properties keep their existing persistence rules. For legacy arguments, an opaque settings revision distinguishes app-mediated edits while avoiding a raw-value hash or copy in each queue item. If the admitted job used legacy arguments and their revision or active state changes, the user reviews and adds the job again or explicitly applies new options. Empty legacy settings carry no executable options. Direct edits of settings JSON that deliberately retain an existing revision are outside this change-detection contract. Preserve an isolated pre-upgrade profile for any binary rollback to 1.4.1. A down-level writer does not implement Stage 2B intent enforcement.

Stage 3A adds schema 2 for rows with selected media options. It retains the schema-1 subtitle fields and adds the normalized media choice, its policy ID and its winning job or preset layer. Existing schema-1 rows remain readable and legacy rows stay unchanged at load. Preset deletion or edits cannot change an admitted media plan. Explicit queue edits replace intent on the same row and keep the queue ID. VOD resume workspaces include the media intent in their format key so different conversion choices do not reuse an incompatible partial. Unknown schemas remain opaque in the persistent store. [Stage 3A scope](STAGE-3A-REPORT.md)

Stage 3B uses schema 3 for recode and expanded containers, schema 4 for typed output and schema 5 for advanced post-processing. Each schema revalidates the intent and rejects fields that belong only to a later schema. Additive fields preserve the original subtitle and media provenance. The granted absolute destination stays on the Windows queue row. The portable intent carries only the relative naming policy. The per-job publication journal binds the immutable job/session IDs to verified file paths, hashes and transitions so a restart can finish publication before another tool run. [Publication recovery](ARTIFACT-PUBLICATION-AND-RECOVERY.md)

## Legacy argument review

Settings uses the existing guarded tokenizer with an observer that sees canonical parser registrations. Review maps bounded integer values of `--retries`, `--fragment-retries` and `--concurrent-fragments` to typed candidates. It counts retained values and identifies conflicting repeated candidates. Blocked syntax returns a reason without its argument value. Valid legacy text stays editable and continues through the established compatibility route. Candidate transport/retry values are review data until their policies are activated in a later slice, so there is no second application of the same option.

All subtitle aliases are owned by managed subtitle controls. The hidden compatibility flag `--all-subs` is blocked as well. If a local profile already contains a blocked value, keep the original text for review and reject its invocation using the existing guard. Web Remote keeps its typed request schema. It does not accept or return legacy argument strings.

[Resolver and context ownership](YTDLP-OPTION-ENGINE.md) · [Compatibility decisions](YTDLP-RUNTIME-COMPATIBILITY.md)
