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

## Legacy argument review

Settings uses the existing guarded tokenizer with an observer that sees canonical parser registrations. Review maps bounded integer values of `--retries`, `--fragment-retries` and `--concurrent-fragments` to typed candidates. It counts retained values and identifies conflicting repeated candidates. Blocked syntax returns a reason without its argument value. Valid legacy text stays editable and continues through the established compatibility route. Candidate transport/retry values are review data until their policies are activated in a later slice, so there is no second application of the same option.

All subtitle aliases are owned by managed subtitle controls. The hidden compatibility flag `--all-subs` is blocked as well. If a local profile already contains a blocked value, keep the original text for review and reject its invocation using the existing guard. Web Remote keeps its typed request schema. It does not accept or return legacy argument strings.

[Resolver and context ownership](YTDLP-OPTION-ENGINE.md) · [Compatibility decisions](YTDLP-RUNTIME-COMPATIBILITY.md)
