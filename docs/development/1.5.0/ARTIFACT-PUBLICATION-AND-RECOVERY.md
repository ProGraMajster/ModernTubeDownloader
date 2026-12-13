# Artifact publication and recovery

The Windows VOD publisher holds the destination directory chain and rejects reparse points, unsafe names and network volumes. It serializes name resolution within the application, checks case-insensitive collisions across the output group and uses non-overwriting file renames. A concurrent external writer wins its own filename. The publisher preserves that file and fails or awaits recovery for the affected artifact.

1. Verify and hash sources in the attempt workspace, then write the publication journal under the existing profile. The journal binds the queue ID and job session to an exact set of source and destination paths.
2. Copy each required or available optional file into an owned staging file on the destination volume. Flush and verify the bytes before checkpointing `Staged`.
3. Rename the staging file within that volume and verify the final file. Persist `Published` for that artifact. Publish the primary last.
4. Save the existing History record, then mark the queue job complete. Recovery can reconstruct the History and queue facts from the same publication journal without running yt-dlp again. Source cleanup follows the normal queue policy after all required publications have been verified and checkpointed.

A crash after rename and before checkpoint can be recovered when the staged name is gone and the exact final path matches the recorded size and digest. A crash before the staged checkpoint can leave a partial copy. Replay uses a fresh staging name and preserves the earlier file. A checkpoint that references missing or different bytes fails closed. A staged operation on a missing or locked volume remains recoverable once access returns. A move per file is atomic on the destination volume. The complete result set can be temporarily partial between those moves.

The current implementation retains journal receipts so a delayed queue checkpoint cannot invite a duplicate publication. Organizer's existing move and undo journal can relocate a declared, unchanged bundle and update both canonical references. Profile retention and an operator-facing repair workflow for ambiguous external collisions are future work. The targeted test simulates a saved staged checkpoint and reopens the publisher. Physical power loss, removable-drive interruption and a second physical volume still need qualification.
