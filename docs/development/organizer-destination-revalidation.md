# Stage 6A.4-B — Preserve source analysis across destination edits

The stable and development forms previously cleared the entire plan from the destination edit handler. The new path revokes destination approval immediately and keeps the read-only source evidence. Each row keeps its stable ID, original source outcome, selected candidate and file fingerprints. Changing source scope or identity rules still requires a new analysis.

Destination validation runs through the existing Organizer gate after a short debounce. It validates each path and volume, retargets the main file and all recorded companions, checks collision and Already Organized state, and estimates free space required by cross-volume moves and copies. An invalid target leaves the current page and source evidence visible. The form only accepts the response for its current edit and preserves rows still eligible in the new selection.

Moving still verifies the exact approved plan, storage, canonical references, current paths and source file fingerprints before writing the existing Organizer journal. The review captures the IDs before the dialog opens. Returning from a stale or revoked review cannot authorize a move.

The targeted tests exercise a destination collision, a malformed target, Already Organized, a valid retarget, unchanged copy and sidecar fingerprints, and rejection of the old approval or an edited media file. TestHost exercises the invalid/recovered target without changing the existing visible page or creating a destination during review.
