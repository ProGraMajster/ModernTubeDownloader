using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ModernTubeDownloader.Infrastructure;

internal static partial class DiagnosticSupportBundle
{
    private const int MaxEntries = 1056, MaxManifest = 65536;
    private const long MaxArchive = 320L << 20;
    // Older Windows exports added a carriage return to every JSONL record.
    private const long MaxEntry = 26L << 20;

    [GeneratedRegex(@"\A(?:logs|updater)/events-[0-9]{3,4}\.jsonl\z", RegexOptions.CultureInvariant)]
    private static partial Regex EventPath();

    internal static async Task<string> ReviewAsync(string file, CancellationToken token)
    {
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 32768, useAsync: true);
        await CheckDirectoryAsync(input, token).ConfigureAwait(false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long declared = 0;
        if (zip.Entries.Count > MaxEntries) throw Invalid();
        foreach (var entry in zip.Entries)
        {
            if (!SafeName(entry.FullName) || !names.Add(entry.FullName) || entry.Length < 0 ||
                entry.Length > MaxEntry || entry.Length > MaxArchive - declared)
                throw Invalid();
            declared += entry.Length;
        }
        var manifest = zip.GetEntry("manifest.json");
        if (manifest is null || manifest.Length is <= 0 or > MaxManifest) throw Invalid();
        using (var stream = manifest.Open())
        {
            var data = new byte[(int)manifest.Length];
            await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
            if (stream.ReadByte() != -1) throw Invalid();
            using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("schemaVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var schema) || schema is not (1 or 2)) throw Invalid();
        }
        var stats = new DiagnosticReadStats();
        var evidence = new DiagnosticSupportEvidence();
        var buffer = new byte[32768];
        var line = new byte[FileAppLogger.MaximumLine];
        foreach (var entry in zip.Entries.Where(entry => EventPath().IsMatch(entry.FullName)))
        {
            token.ThrowIfCancellationRequested();
            using var stream = entry.Open();
            var used = 0;
            long read = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                read += count;
                if (read > entry.Length) throw Invalid();
                for (var index = 0; index < count; index++)
                {
                    if (buffer[index] != (byte)'\n')
                    {
                        if (used < line.Length) line[used++] = buffer[index];
                        continue;
                    }
                    if (used == 0) continue;
                    if (used < line.Length && DiagnosticRecord.ReadForExport(line.AsSpan(0, used)) is { } row) evidence.Observe(row);
                    else stats.Malformed++;
                    used = 0;
                }
            }
            if (read != entry.Length) throw Invalid();
            if (used != 0) stats.Incomplete++;
        }

        var timeline = evidence.Timeline();
        return evidence.Report(timeline, evidence.Findings(timeline), stats);
    }

    private static async Task CheckDirectoryAsync(FileStream input, CancellationToken token)
    {
        const int endSize = 22;
        if (input.Length is < endSize or > MaxArchive) throw Invalid();
        var tail = new byte[(int)Math.Min(input.Length, endSize + ushort.MaxValue)];
        var start = input.Length - tail.Length;
        input.Position = start;
        await input.ReadExactlyAsync(tail, token).ConfigureAwait(false);
        for (var i = tail.Length - endSize; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != 0x06054b50) continue;
            var end = tail.AsSpan(i, endSize);
            var localCount = BinaryPrimitives.ReadUInt16LittleEndian(end[8..]);
            var total = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
            var bytes = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
            var comment = BinaryPrimitives.ReadUInt16LittleEndian(end[20..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) != 0 || localCount != total ||
                total is 0 or > MaxEntries || bytes > 1024 * 1024 ||
                (long)offset + bytes != start + i || i + endSize + comment != tail.Length)
                throw Invalid();
            // A ZIP64 locator can override the directory coordinates passed to ZipArchive.
            if (start + i >= 20)
            {
                input.Position = start + i - 20;
                var locator = new byte[4];
                await input.ReadExactlyAsync(locator, token).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt32LittleEndian(locator) == 0x07064b50) throw Invalid();
            }
            input.Position = 0;
            return;
        }
        throw Invalid();
    }

    private static bool SafeName(string name) =>
        name.Length is > 0 and <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.') &&
        name.Split('/').All(part => part.Length != 0 && part is not ("." or ".."));

    private static InvalidDataException Invalid() => new("Unsupported or invalid diagnostics archive.");
}
