using System.Globalization;
using System.Runtime.CompilerServices;

namespace ModernTubeDownloader.Infrastructure;

internal sealed record DiagnosticFilter(DiagnosticLevel? Level = null, DiagnosticModule? Module = null,
    DateTimeOffset? From = null, DateTimeOffset? Until = null, ushort? EventId = null, string? EventName = null,
    Guid? Operation = null, Guid? Session = null, DiagnosticOutcome? Outcome = null, DiagnosticError? Exception = null,
    int? HResult = null, string? Search = null, DiagnosticLevel? MinimumLevel = null)
{
    internal bool Matches(DiagnosticRecord row)
    {
        if (Level is { } level && row.LogLevel != level || MinimumLevel is { } minimum && row.LogLevel < minimum ||
            Module is { } module && row.Module != module || From is { } from && row.Timestamp < from ||
            Until is { } until && row.Timestamp >= until || EventId is { } id && row.EventId != id ||
            EventName is { Length: > 0 } name && !row.EventName.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            Operation is { } operation && row.OperationId != operation && row.ParentOperationId != operation ||
            Session is { } session && row.ApplicationSessionId != session || Outcome is { } outcome && row.Outcome != outcome ||
            Exception is { } error && row.ExceptionType != error || HResult is { } hr && row.HResult != hr)
            return false;
        if (string.IsNullOrWhiteSpace(Search)) return true;
        return row.EventName.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
            row.EventId.ToString(CultureInfo.InvariantCulture).Equals(Search, StringComparison.Ordinal) ||
            (row.ExceptionType?.ToString().Contains(Search, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (row.HResult is { } result && $"0x{result:X8}".Contains(Search, StringComparison.OrdinalIgnoreCase)) ||
            (row.OperationId?.ToString("D").Contains(Search, StringComparison.OrdinalIgnoreCase) ?? false) ||
            row.ApplicationSessionId.ToString("D").Contains(Search, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class DiagnosticReadStats
{
    internal int UnavailableFiles { get; set; }
    internal long Malformed { get; set; }
    internal int Incomplete { get; set; }
}

internal sealed record DiagnosticLogSource(FileInfo File, bool Installer);
internal sealed record DiagnosticPage(IReadOnlyList<DiagnosticRecord> Events, bool HasMore, DiagnosticReadStats ReadStats);

internal sealed class DiagnosticLogReader(AppPaths paths)
{
    internal DiagnosticLogSource[] List(DiagnosticReadStats? stats = null) =>
        DiagnosticLogFiles.List(paths.LogDirectory, stats is null ? null : () => stats.UnavailableFiles++)
            .Where(file => DiagnosticLogFiles.IsEventFile(file.Name))
            .Select(file => new DiagnosticLogSource(file, false))
            .Concat(InstallerLogs(paths.RootDirectory, stats).Select(file => new DiagnosticLogSource(file, true)))
            .OrderByDescending(source => source.File.LastWriteTimeUtc).ThenByDescending(source => source.File.Name, StringComparer.Ordinal)
            .Take(1024).ToArray();

    internal static FileInfo[] InstallerLogs(string profile, DiagnosticReadStats? stats = null)
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(profile, "Updates"));
            var attributes = File.GetAttributes(root.FullName);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            { if (stats is not null) stats.UnavailableFiles++; return []; }
            return root.EnumerateDirectories("runner-*")
                .Where(directory => directory.Name.Length == 39 && Guid.TryParseExact(directory.Name[7..], "N", out _) &&
                    !directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(directory => new FileInfo(Path.Combine(directory.FullName, "request.json.diagnostics.jsonl")))
                .Where(file => file.Exists && file.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-14) &&
                    !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(64).ToArray();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception error) when (IsStorageError(error)) { if (stats is not null) stats.UnavailableFiles++; return []; }
    }

    internal async Task<DiagnosticPage> PageAsync(DiagnosticFilter filter, int offset, int size, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        size = Math.Clamp(size, 1, 200);
        var rows = new List<DiagnosticRecord>(size);
        var stats = new DiagnosticReadStats();
        var hasMore = false;
        await foreach (var row in QueryAsync(filter, stats, token).ConfigureAwait(false))
        {
            if (offset > 0) { offset--; continue; }
            if (rows.Count == size) { hasMore = true; break; }
            rows.Add(row);
        }
        return new(rows, hasMore, stats);
    }

    internal async IAsyncEnumerable<DiagnosticRecord> QueryAsync(DiagnosticFilter filter, DiagnosticReadStats stats,
        [EnumeratorCancellation] CancellationToken token)
    {
        foreach (var source in List(stats))
            await foreach (var row in ReadAsync(source.File, stats, token).ConfigureAwait(false))
                if (filter.Matches(row)) yield return row;
    }

    // Read the captured file prefix from the end, keeping a single bounded record
    // and a fixed-size I/O buffer. Rotation may unlink an open handle without shifting it.
    internal static async IAsyncEnumerable<DiagnosticRecord> ReadAsync(FileInfo file, DiagnosticReadStats stats,
        [EnumeratorCancellation] CancellationToken token)
    {
        using var input = TryOpen(file, stats);
        if (input is null) yield break;
        long remaining;
        try { remaining = input.Length; }
        catch (Exception error) when (IsStorageError(error)) { stats.UnavailableFiles++; yield break; }
        if (remaining > new DiagnosticLogLimits().FileBytes) { stats.UnavailableFiles++; yield break; }
        var buffer = new byte[32768];
        var record = new byte[FileAppLogger.MaximumLine];
        int used = 0;
        bool findEnd = true;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            var count = (int)Math.Min(remaining, buffer.Length);
            remaining -= count;
            try
            {
                input.Position = remaining;
                await input.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            catch (Exception error) when (IsStorageError(error)) { stats.UnavailableFiles++; yield break; }
            for (var i = count - 1; i >= 0; i--)
            {
                if (buffer[i] != (byte)'\n')
                {
                    if (used < record.Length) record[used++] = buffer[i];
                    continue;
                }
                if (!findEnd && Decode() is { } row) yield return row;
                if (findEnd && used > 0) stats.Incomplete++;
                findEnd = false;
                used = 0;
            }
        }
        if (!findEnd && Decode() is { } first) yield return first;
        if (findEnd && used > 0) stats.Incomplete++;

        DiagnosticRecord? Decode()
        {
            if (used == 0) return null;
            token.ThrowIfCancellationRequested();
            if (used < record.Length)
            {
                Array.Reverse(record, 0, used);
                var span = record.AsSpan(0, used);
                if (used >= 3 && record[0] == 0xef && record[1] == 0xbb && record[2] == 0xbf) span = span[3..];
                if (DiagnosticRecord.ReadForExport(span) is { } value) return value;
            }
            stats.Malformed++;
            return null;
        }
    }

    private static FileStream? TryOpen(FileInfo file, DiagnosticReadStats stats)
    {
        try
        {
            if (File.GetAttributes(file.FullName).HasFlag(FileAttributes.ReparsePoint)) { stats.UnavailableFiles++; return null; }
            return new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.RandomAccess);
        }
        catch (Exception error) when (IsStorageError(error)) { stats.UnavailableFiles++; return null; }
    }

    private static bool IsStorageError(Exception error) => error is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
