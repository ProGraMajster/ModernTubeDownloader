using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal enum HistoryLocationStatus { Present, Missing, DriveUnavailable, AccessDenied, Unconfirmed }
internal sealed record HistoryLocationCandidate(string Path, bool? MatchesRecordedSize);
internal sealed record HistoryLocationResult(DownloadHistoryEntry Entry, HistoryLocationStatus Status,
    IReadOnlyList<HistoryLocationCandidate> Candidates);
internal sealed record HistoryLocationReport(IReadOnlyList<HistoryLocationResult> Rows, bool SearchIncomplete);

internal static class HistoryLocationAudit
{
    internal const int MaximumRecords = 10_000;
    internal const int MaximumRoots = 5;
    private const int MaximumVisitedEntries = 20_000;
    private const int MaximumDepth = 8;
    private const int MaximumCandidatesPerRecord = 5;

    internal static HistoryLocationReport Run(IReadOnlyList<DownloadHistoryEntry> records, IReadOnlyList<string> roots,
        IProgress<int>? progress, CancellationToken token)
    {
        if (records.Count > MaximumRecords) throw new ArgumentOutOfRangeException(nameof(records));
        if (roots.Count > MaximumRoots) throw new ArgumentOutOfRangeException(nameof(roots));
        var results = new HistoryLocationResult[records.Count];
        var missingByName = new Dictionary<string, List<int>>(OrganizerPathSafety.Comparer);
        for (var index = 0; index < records.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var entry = records[index];
            var status = Check(entry.FinalPath);
            results[index] = new(entry, status, []);
            if (roots.Count > 0 && (status is HistoryLocationStatus.Missing or HistoryLocationStatus.DriveUnavailable) &&
                Path.GetFileName(entry.FinalPath) is { Length: > 0 } name)
            {
                if (!missingByName.TryGetValue(name, out var candidates)) missingByName.Add(name, candidates = []);
                candidates.Add(index);
            }
            if ((index + 1) % 100 == 0) progress?.Report(index + 1);
        }
        progress?.Report(records.Count);
        if (missingByName.Count == 0) return new(results, false);

        var found = new Dictionary<string, CandidateFiles>(OrganizerPathSafety.Comparer);
        foreach (var (name, indices) in missingByName)
            found.Add(name, new CandidateFiles(indices.Select(index => results[index].Entry.FileSizeBytes)));
        var incomplete = false;
        var visited = 0;
        var visitedRoots = new HashSet<string>(OrganizerPathSafety.Comparer);
        foreach (var requestedRoot in roots)
        {
            token.ThrowIfCancellationRequested();
            string root;
            try { root = OrganizerPathSafety.DirectoryPath(requestedRoot, mustExist: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { incomplete = true; continue; }
            if (!visitedRoots.Add(root)) continue;
            Scan(root, 0);
            if (visited >= MaximumVisitedEntries) { incomplete = true; break; }
        }

        foreach (var (name, matches) in found)
        {
            token.ThrowIfCancellationRequested();
            foreach (var index in missingByName[name])
            {
                var row = results[index];
                results[index] = row with { Candidates = matches.ForSize(row.Entry.FileSizeBytes) };
            }
        }
        return new(results, incomplete);

        void Scan(string directory, int depth)
        {
            try
            {
                if (OrganizerPathSafety.CheckAncestors(directory, directoriesOnly: true) is null)
                { incomplete = true; return; }
                foreach (var child in Directory.EnumerateFileSystemEntries(directory))
                {
                    token.ThrowIfCancellationRequested();
                    if (visited >= MaximumVisitedEntries) { incomplete = true; return; }
                    visited++;
                    try
                    {
                        var attributes = File.GetAttributes(child);
                        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                        { incomplete = true; continue; }
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            if (depth < MaximumDepth) Scan(child, depth + 1);
                            else incomplete = true;
                            continue;
                        }
                        var name = Path.GetFileName(child);
                        if (found.TryGetValue(name, out var matches))
                            incomplete |= matches.Add(child, new FileInfo(child).Length);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { incomplete = true; }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { incomplete = true; }
        }
    }

    private sealed class CandidateFiles(IEnumerable<long?> sizes)
    {
        private readonly Dictionary<long, List<string>> matching = sizes.OfType<long>().Distinct()
            .ToDictionary(size => size, _ => new List<string>());
        private readonly bool hasUnknownSize = sizes.Contains(null);
        private readonly List<(string Path, long Bytes)> sample = [];

        internal bool Add(string path, long bytes)
        {
            var sampleContainsPath = sample.Any(candidate => OrganizerPathSafety.Comparer.Equals(path, candidate.Path));
            var sampleOverflow = !sampleContainsPath && sample.Count == MaximumCandidatesPerRecord;
            if (!sampleContainsPath && !sampleOverflow)
                sample.Add((path, bytes));

            var matchOverflow = false;
            if (matching.TryGetValue(bytes, out var matches) && !matches.Contains(path, OrganizerPathSafety.Comparer))
            {
                matchOverflow = matches.Count == MaximumCandidatesPerRecord;
                if (!matchOverflow) matches.Add(path);
            }

            return matchOverflow || (hasUnknownSize && sampleOverflow);
        }

        internal HistoryLocationCandidate[] ForSize(long? size)
        {
            if (size is null)
                return sample.Select(file => new HistoryLocationCandidate(file.Path, null)).ToArray();

            var compatiblePaths = matching[size.Value];
            return compatiblePaths.Select(path => new HistoryLocationCandidate(path, true))
                .Concat(sample.Where(file => file.Bytes != size.Value)
                    .Take(MaximumCandidatesPerRecord - compatiblePaths.Count)
                    .Select(file => new HistoryLocationCandidate(file.Path, false)))
                .ToArray();
        }
    }

    internal static HistoryLocationStatus Check(string path)
    {
        var full = "";
        try
        {
            full = OrganizerPathSafety.LocalPath(path);
            var attributes = OrganizerPathSafety.CheckAncestors(full);
            if (attributes is null) return HistoryLocationStatus.Missing;
            if ((attributes.Value & FileAttributes.Directory) != 0) return HistoryLocationStatus.Unconfirmed;
            using var opened = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return HistoryLocationStatus.Present;
        }
        catch (UnauthorizedAccessException) { return HistoryLocationStatus.AccessDenied; }
        catch (IOException error) when (IsDriveUnavailable(error)) { return HistoryLocationStatus.DriveUnavailable; }
        catch (IOException error) when (full.Length > 0 && error is FileNotFoundException or DirectoryNotFoundException)
        {
            try { OrganizerPathSafety.RecheckVolumeOnMissing(full, error); return HistoryLocationStatus.Missing; }
            catch (UnauthorizedAccessException) { return HistoryLocationStatus.AccessDenied; }
            catch (IOException unavailable) { return IsDriveUnavailable(unavailable) ? HistoryLocationStatus.DriveUnavailable : HistoryLocationStatus.Unconfirmed; }
        }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException)
        { return HistoryLocationStatus.Unconfirmed; }
    }

    private static bool IsDriveUnavailable(IOException error) =>
        error.Message == "Organizer.Error.DriveUnavailable" || (error.HResult & 0xFFFF) is 15 or 21 or 55 or 1117;
}
