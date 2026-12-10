using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Organizer;

internal enum OrganizerRecoveryDisposition { Ready, Conflict, Unavailable, Review, Uncertain, Recovered }

internal sealed record OrganizerRecoveryItem(Guid Id, DateTimeOffset CreatedAt, int Moves, OrganizerRecoveryDisposition Disposition,
    string? Reason = null, string? ManifestDigest = null);

public sealed partial class DownloadOrganizerService
{
    private const int RecoveryPathLimit = 200_000;

    internal Task<IReadOnlyList<OrganizerRecoveryItem>> ReviewRecoveryAsync(CancellationToken token) =>
        RunOwnedAsync(ct => ReviewRecoveryCoreAsync(verifyFiles: true, ct), token);

    internal Task<IReadOnlyList<OrganizerRecoveryItem>> RecoverReviewedAsync(IReadOnlyList<OrganizerRecoveryItem> confirmed,
        CancellationToken token) => RunOwnedAsync(async ct =>
        {
            var approved = confirmed.Where(item => item.Disposition == OrganizerRecoveryDisposition.Ready)
                .ToDictionary(item => item.Id);
            if (approved.Count == 0) return [];
            var current = (await ReviewRecoveryCoreAsync(verifyFiles: false, ct).ConfigureAwait(false)).ToDictionary(item => item.Id);
            var results = new List<OrganizerRecoveryItem>();
            foreach (var item in approved.Values.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id))
            {
                ct.ThrowIfCancellationRequested();
                if (!current.TryGetValue(item.Id, out var candidate) || candidate.ManifestDigest != item.ManifestDigest)
                {
                    results.Add(item with { Disposition = OrganizerRecoveryDisposition.Review, Reason = "Organizer.Error.Changed" });
                    continue;
                }
                if (candidate.Disposition != OrganizerRecoveryDisposition.Ready)
                {
                    results.Add(candidate);
                    continue;
                }
                try
                {
                    var (manifest, digest) = await ReadRecoveryManifestAsync(item.Id, ct).ConfigureAwait(false);
                    if (digest != item.ManifestDigest)
                        throw new IOException("Organizer.Error.Changed");
                    var journal = await ReadJournalAsync(item.Id, ct, manifest).ConfigureAwait(false);
                    await VerifyForwardRecoveryAsync(journal, ct).ConfigureAwait(false);
                    await TransferJournalAsync(journal, ct).ConfigureAwait(false);
                    results.Add(item with { Disposition = OrganizerRecoveryDisposition.Recovered });
                }
                catch (Exception error) when (IsRecoveryReadError(error))
                {
                    ct.ThrowIfCancellationRequested();
                    results.Add(Blocked(item, error));
                }
            }
            return (IReadOnlyList<OrganizerRecoveryItem>)results;
        }, token);

    private async Task<IReadOnlyList<OrganizerRecoveryItem>> ReviewRecoveryCoreAsync(bool verifyFiles, CancellationToken token)
    {
        if (!Directory.Exists(JournalDirectory)) return [];
        OrganizerPathSafety.CheckAncestors(JournalDirectory);
        var items = new List<OrganizerRecoveryItem>();
        var owners = new Dictionary<string, Guid>(OrganizerPathSafety.Comparer);
        var conflicts = new HashSet<Guid>();
        var unknownFootprint = false;
        foreach (var path in Directory.EnumerateFiles(JournalDirectory, "*.json"))
        {
            token.ThrowIfCancellationRequested();
            if (!IsManifest(path))
            {
                var name = Path.GetFileName(path);
                if (!name.EndsWith(".state.json", StringComparison.Ordinal) || !Guid.TryParseExact(name[..^11], "N", out var related) ||
                    !File.Exists(RecoveryManifestPath(related)))
                    unknownFootprint = true;
                continue;
            }

            var id = Guid.ParseExact(Path.GetFileNameWithoutExtension(path), "N");
            if (id == Guid.Empty)
            {
                unknownFootprint = true;
                continue;
            }
            JournalHeader? header = null;
            try { header = await ReadHeaderAsync(path, token).ConfigureAwait(false); }
            catch (Exception error) when (IsRecoveryReadError(error)) { }
            if (header?.State is OrganizerJournalState.Completed or OrganizerJournalState.Undone) continue;

            var item = new OrganizerRecoveryItem(id, header?.CreatedAt ?? DateTimeOffset.MinValue, 0,
                OrganizerRecoveryDisposition.Review, "Organizer.Error.Journal");
            try
            {
                var (manifest, digest) = await ReadRecoveryManifestAsync(id, token).ConfigureAwait(false);
                foreach (var footprint in RecoveryFootprint(manifest))
                {
                    var normalized = OrganizerPathSafety.LocalPath(footprint);
                    if (!owners.TryAdd(normalized, id) && owners[normalized] != id)
                    {
                        conflicts.Add(owners[normalized]);
                        conflicts.Add(id);
                    }
                    if (owners.Count > RecoveryPathLimit) throw new InvalidDataException("Organizer.Error.Limit");
                }
                item = item with { CreatedAt = manifest.CreatedAt, Moves = manifest.EntryCount, ManifestDigest = digest };
                if (header is not null && !header.IsRelink && !header.UndoRequested && !manifest.IsRelink)
                    item = item with { Disposition = OrganizerRecoveryDisposition.Ready, Reason = null };
            }
            catch (Exception error) when (IsRecoveryReadError(error))
            {
                unknownFootprint = true;
                item = Blocked(item, error);
            }
            items.Add(item);
            if (owners.Count > RecoveryPathLimit || items.Count >= MaximumPlanEntries)
                throw new IOException("Organizer.Error.Limit");
        }

        foreach (var (path, owner) in owners)
        {
            token.ThrowIfCancellationRequested();
            for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
                if (owners.TryGetValue(parent, out var other) && other != owner)
                {
                    conflicts.Add(owner);
                    conflicts.Add(other);
                }
        }
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (item.Disposition != OrganizerRecoveryDisposition.Ready) continue;
            if (conflicts.Contains(item.Id))
                items[index] = item with { Disposition = OrganizerRecoveryDisposition.Conflict, Reason = "Organizer.Recovery.Overlap" };
            else if (unknownFootprint)
                items[index] = item with { Disposition = OrganizerRecoveryDisposition.Uncertain, Reason = "Organizer.Recovery.UnknownFootprint" };
            else if (verifyFiles)
            {
                try
                {
                    var journal = await ReadJournalAsync(item.Id, token).ConfigureAwait(false);
                    await VerifyForwardRecoveryAsync(journal, token).ConfigureAwait(false);
                }
                catch (Exception error) when (IsRecoveryReadError(error)) { items[index] = Blocked(item, error); }
            }
        }
        // An orphaned state file may be the only indication that an operation exists.
        if (unknownFootprint && items.All(item => item.Disposition != OrganizerRecoveryDisposition.Uncertain))
            items.Add(new(Guid.Empty, DateTimeOffset.MinValue, 0, OrganizerRecoveryDisposition.Uncertain, "Organizer.Recovery.UnknownFootprint"));
        return items.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToArray();
    }

    private async Task VerifyForwardRecoveryAsync(OrganizerJournal journal, CancellationToken token)
    {
        if (journal.UndoRequested || journal.IsRelink || journal.State is OrganizerJournalState.Completed or OrganizerJournalState.Undone)
            throw new IOException("Organizer.Error.Changed");
        EnsureStoresAvailable();
        await RestoreLegacyIdentityEvidenceAsync(journal, token).ConfigureAwait(false);
        foreach (var match in journal.Matches)
        foreach (var file in match.Files)
        {
            token.ThrowIfCancellationRequested();
            EnsureCurrentReferences(match);
            ValidateFile(journal, match, file);
            var published = File.Exists(file.Destination);
            if (Directory.Exists(file.Destination) || published && !file.TransferStarted)
                throw new IOException("Organizer.Reason.Collision");
            if (!published && file.State != OrganizerFileState.Pending) throw new IOException("Organizer.Error.Changed");
            if (published) await VerifyAsync(file.Destination, file, token).ConfigureAwait(false);
            if (!published || file.CopyOnly || File.Exists(file.Source))
                await VerifyAsync(file.Source, file, token).ConfigureAwait(false);
        }
    }

    private string RecoveryManifestPath(Guid id) => Path.Combine(JournalDirectory, id.ToString("N") + ".json");

    private async Task<(OrganizerJournal Journal, string Digest)> ReadRecoveryManifestAsync(Guid id, CancellationToken token)
    {
        var file = RecoveryManifestPath(id);
        OrganizerPathSafety.CheckAncestors(file);
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (stream.Length > 64 * 1024 * 1024) throw new IOException("Organizer.Error.Journal");
        var journal = await JsonSerializer.DeserializeAsync<OrganizerJournal>(stream, JsonDefaults.Options, token).ConfigureAwait(false);
        if (journal is not { SchemaVersion: 1 } || journal.Id != id || journal.Matches is null ||
            journal.Matches.Count > MaximumPlanEntries)
            throw new IOException("Organizer.Error.Journal");
        stream.Position = 0;
        return (journal, Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)));
    }

    private static IEnumerable<string> RecoveryFootprint(OrganizerJournal journal)
    {
        if (journal.Relink is { } relink)
        {
            if (journal.Matches.Count != 0) throw new IOException("Organizer.Error.Journal");
            yield return relink.Original;
            yield return relink.Target;
            yield break;
        }
        if (journal.Matches.Count == 0) throw new IOException("Organizer.Error.Journal");
        foreach (var match in journal.Matches)
        {
            if (match?.Files is not { Count: >= 1 and <= 200 } || match.MediaPath is null ||
                !OrganizerPathSafety.Comparer.Equals(match.MediaPath, match.Files[0]?.Source))
                throw new IOException("Organizer.Error.Journal");
            foreach (var file in match.Files)
            {
                if (file is null) throw new IOException("Organizer.Error.Journal");
                yield return file.Source;
                yield return file.Destination;
            }
        }
    }

    private static OrganizerRecoveryItem Blocked(OrganizerRecoveryItem item, Exception error)
    {
        var reason = SafeError(error);
        var disposition = reason switch
        {
            "Organizer.Reason.Collision" => OrganizerRecoveryDisposition.Conflict,
            "Organizer.Error.DriveUnavailable" or "Organizer.Error.FolderMissing" => OrganizerRecoveryDisposition.Unavailable,
            _ => OrganizerRecoveryDisposition.Review
        };
        return item with { Disposition = disposition, Reason = reason };
    }

    private static bool IsRecoveryReadError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        System.Security.SecurityException or JsonException or ArgumentException or InvalidOperationException or FormatException;
}
