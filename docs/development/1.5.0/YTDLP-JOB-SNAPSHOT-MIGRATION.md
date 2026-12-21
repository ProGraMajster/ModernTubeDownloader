# yt-dlp job snapshots and settings migration

## Schema 15 · Windows 3U

Local VOD jobs using `disableAutomaticXff` or `verificationProxy` need schema 15. [3U.1](STAGE-3U1-REPORT.md) also uses that schema for an explicitly reviewed main-only job (`reviewMainOnly`). This marker cannot accompany either other control. All three live under the existing media workflow network intent. Absent values keep their earlier serialized shape. Analysis consent is never serialized. There is no upgrade of existing queue rows, migration of raw switches or external route registry. The local queue contains the literal approved endpoints. Treat that file as private data.

The separate `localRouteApproval` is a current-user DPAPI proof over a SHA-256 digest of schema, job and session IDs, source, video identity, quality, container and normalized media intent. The reader verifies both policy and proof before work. An endpoint change, changed legacy configuration, incompatible job state, missing proof or a schema downgrade requires a new review. The binding protects the saved selection. It cannot detect replacement of the network service behind an unchanged address. An existing item may be scheduled and retried. Recreate it to approve a different destination.

The schema-14 reader rejected version 15 at entry. The current reader rejects unknown future versions and preserves their JSON during normal queue saves. Discovery metadata and selections are discarded on this path. A fresh restricted metadata result excludes cookies, headers, transport URLs and generated XFF state. [Windows 3U details](STAGE-3U-REPORT.md)

### Windows 3R compatibility

Keep option schemas 11–14 and their existing readers. The optional queue flag `localJsonSource` is absent by default. Local single-video preparation records the original public source decision outside the option schema. That flag alone grants no rights. The protected publication journal must also bind the unchanged source, job/session, exact option snapshot and both verified identities. The refresh reads the original comment choice and typed route. A later preset edit has no effect on a review.

There is no background migration or inference from a filename, content match, History row or archive. Legacy jobs keep their repair path. Jobs without an archive can remain without one. A new approved revision updates only the metadata receipt and retains the original archive attribution when present. See [3R scope](STAGE-3R-REPORT.md) and [qualification](STAGE-3R-QUALIFICATION.md).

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

Stage 3K uses schema 11 for an explicit local working-audio retry choice. The canonical row carries its local approval and destination separately from the typed intent. Shared presets cannot store the choice, and queue preset application or pending-item edits skip that admitted row. Existing jobs and presets keep their saved semantics. The separate working receipt fingerprints the job identity, its media identity and URL, and the admitted snapshot before using the workspace. Publication replay takes precedence over that receipt. [Stage 3K report](STAGE-3K-REPORT.md)

## Legacy argument review

Stage 3D uses schema 7 for jobs with explicit stream, availability or scoped media policies. Earlier readers will decline such a snapshot before executing a subset that could lose tracks or change output semantics. The current reader accepts schemas 1–6 and keeps emitting their established schemas for jobs that use only earlier features. Partial/journal recovery accepts the same supported schema 7 when applicable. [Stage 3D report](STAGE-3D-REPORT.md)

Stage 3C adds schema 6 for the optional workflow payload used by selection, archive, transfer and network profiles. These features share one additive extension and keep the original policy catalog and provenance. Execution revalidates the frozen intent. Relative dates retain the captured UTC date. Network intent contains known choices, a credential-free endpoint if present and an explicit authentication preference. There is no migration that silently imports arbitrary legacy network or credential arguments. The selected engine and partial output receipts stay in Windows-owned stores outside portable options. Unknown future schemas remain fenced at execution, and snapshots are preserved for review. [Stage 3C report](STAGE-3C-REPORT.md)

Settings uses the existing guarded tokenizer with an observer that sees canonical parser registrations. Review maps bounded integer values of `--retries`, `--fragment-retries` and `--concurrent-fragments` to typed candidates. It counts retained values and identifies conflicting repeated candidates. Blocked syntax returns a reason without its argument value. Valid legacy text stays editable and continues through the established compatibility route. Stage 3C rejects a job whose typed scope overlaps its legacy aliases, including retry and network choices.

All subtitle aliases are owned by managed subtitle controls. The hidden compatibility flag `--all-subs` is blocked as well. If a local profile already contains a blocked value, keep the original text for review and reject its invocation using the existing guard. Web Remote keeps its typed request schema. It does not accept or return legacy argument strings.

[Resolver and context ownership](YTDLP-OPTION-ENGINE.md) · [Compatibility decisions](YTDLP-RUNTIME-COMPATIBILITY.md)

Stage 3N needs no schema bump. Applying a built-in choice produces ordinary job-level media and network fields. Media-only values can use schema 2. Archive or network options use schema 6 unless other selected fields require a later schema. No built-in name, CLI or config is serialized for replay. A replacement runtime must satisfy the saved typed policies. Schema 11 working audio and QueueMetadata storage keep their existing readers and ownership. [Restart tests](STAGE-3N-QUALIFICATION.md)

Windows 3N.1 applies the packaging decision to the typed target only when preparing a new publication. The schema, existing paths and historical records stay unchanged. Eligible schema 2 and 3 jobs now also check for a committed publication before starting a transfer. Existing schema 11 retry choices still validate the working audio and original MP4 receipts. [Compatibility evidence](STAGE-3N1-QUALIFICATION.md)

## Windows 3O

Schema 12 binds an explicit `media.output.commentOptions` record to `commentVideoId`. The order is an enum, the total is 1–100 and replies per thread are 0–5. All three are required together with affirmative Comments and Metadata choices. Validate the settings, source and ID again on read. Reject a mismatched version, missing field, duplicate property, unknown option member or changed identity. The previous job reader ignored unknown members of existing versions. Its upper bound of 11 rejects the new schema, protecting a reduced total or disabled replies.

Untouched defaults retain the 3I command and schema 10 for an explicit comment switch. Ordinary metadata alone can still use schema 4. Schema 11 keeps the working-audio contract, including its exclusion of positive comments. Portable and named preset readers already reject unknown members and keep version 1. A preset describes future choices. Queue admission freezes them against a specific video. Neither discussion text nor a command line belongs to that snapshot. See [compatibility tests](STAGE-3O-QUALIFICATION.md).

## Windows 3Q

Only an approved custom server creates schema 13. The upper bound in 3P was 12, so earlier readers refuse these snapshots before a new invocation. Existing jobs, including schema 11 working audio and schema 12 comments, retain their versions. There is no queue-wide conversion. Schema 13 can include the schema 12 comment binding. Native SponsorBlock stays Off. The existing snapshot carries the profile revision and the queue row carries a small local grant. The URL lives only in the profile store.

A Windows current-user DPAPI proof covers the grant (including origin digest, mode, categories, title and full-file failure policy), queue and session IDs, source, video ID, quality, container and frozen media plan. Verify at admission and read. A missing grant, changed identity, downgraded schema, enabled native mode, schedule or conflicting media fails closed. For an incompatible profile or Windows account, review the server and add a newly approved job. A copied queue does not transfer authorization to another user. DPAPI does not protect against arbitrary code running as the same Windows account. Responses are excluded from QueueMetadata.

A profile edit, even with its old name, creates a new revision. Delete revokes pending use. Recovery of a journaled publication and repair of its optional comment export do not require a live profile.

## Schema 14 · Windows 3Q.3

A new local job needs schema 14 for either an isolated built-in request or explicit positive native keyframe forcing with SponsorBlock removal. Both require the displayed service approval. Removal additionally requires re-encoding permission. The current-user proof covers the processor as part of the grant. An isolated grant persists native Off. A native keyframe grant instead verifies Remove, the selected categories and the positive keyframe option. Unknown discriminators, mismatches and attempts to downgrade a bound grant fail validation. No portable channel can create the proof.

The constant origin is https://sponsor.ajay.app. Only a random generation identifier is stored in sponsor-consent.json in the Windows profile. The revoke button rotates it for all outstanding built-in approvals. Missing generation data fails closed during execution. Re-approve a new job after revocation. A same-user rollback of all local state is outside the protection of a local generation file. The legacy profile grant omits the new discriminator from serialization, preserving the original DPAPI input. Old native jobs keep their existing option semantics. There is no bulk rewrite of versions 11–13.

The [qualification](STAGE-3Q3-QUALIFICATION.md) exercises the actual 3Q.2 reader against a new isolated job and checks an archived 3Q.2 custom grant with the current reader. Existing publication journals remain authoritative for completing already published bytes.
