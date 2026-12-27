using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Services;

internal sealed partial class ProfileBackupService
{
    internal const int EntryLimit = 64 * 1024 * 1024;
    private const int ArchiveLimit = 128 * 1024 * 1024;
    private static readonly string[] Exclusions =
    [
        "credentials", "private-headers", "private-urls", "cookies", "raw-metadata", "tools", "output-directories",
        "advanced-options", "playback-artifacts", "remote", "automatic-approvals", "pending-scans", "media", "extensions"
    ];

    private sealed record ArchivePart(string Name, int Version, long Size, string Sha256);
    private sealed record Manifest(int SchemaVersion, string ApplicationVersion, DateTimeOffset Created, string Computer,
        ProfileCategory Categories, string[] Exclusions, int ExcludedRows, ArchivePart[] Entries);
    private sealed record Archive(Manifest Header, Snapshot Snapshot, string Digest);

    // Tests inject only into their instance. The production probes use the actual destination volume.
    internal Action<string>? Observe { get; init; }
    internal Func<string, long?> Available { get; init; } = WindowsStorageVolume.Available;
    private static string Computer => Hash(Environment.MachineName);
    private static string EntryName(ProfileCategory category) => category.ToString().ToLowerInvariant() + ".json";

    private async Task<ProfileBackupResult> ExportAsync(ProfileBackupOptions value, CancellationToken token)
    {
        var index = ReadIndex(paths);
        Require(index.Items.Length < 1024);
        var data = await CaptureAsync(value.Categories, token).ConfigureAwait(false);
        Require(!data.Active && MissingDependencies(data, value.Categories, token) == 0);
        using var held = OrganizerPathSafety.HoldDirectory(value.Directory, true, "ProfileBackup.Invalid");
        var name = Guid.NewGuid().ToString("N");
        string path = Path.Combine(value.Directory, name + ".mtdbackup");
        ArchiveStamp stamp;
        using (var file = ToolCleanupFile.CreateExclusive(Path.Combine(value.Directory, "." + name + ".partial")))
        {
            var handle = file.SafeFileHandle;
            var published = false;
            try
            {
                var entries = new List<ArchivePart>();
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var category in Stores.Where(c => value.Categories.HasFlag(c)))
                    {
                        token.ThrowIfCancellationRequested();
                        object payload = category switch
                        {
                            ProfileCategory.Settings => data.Settings!,
                            ProfileCategory.Presets => data.Presets,
                            ProfileCategory.Queue => data.Queue,
                            ProfileCategory.History => data.History,
                            ProfileCategory.Batch => data.Batch,
                            ProfileCategory.Live => data.Live,
                            ProfileCategory.Lists => data.Lists,
                            _ => throw new InvalidDataException("ProfileBackup.Invalid")
                        };
                        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Strict);
                        var entry = new ArchivePart(EntryName(category), 1, bytes.Length, Hash(bytes));
                        entries.Add(entry);
                        Write(entry.Name, bytes);
                    }
                    Write("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new Manifest(1,
                        AppBranding.Version, DateTimeOffset.UtcNow, Computer, value.Categories, Exclusions, data.Excluded,
                        [.. entries]), Strict));

                    void Write(string entryName, byte[] bytes)
                    {
                        Require(bytes.Length <= EntryLimit && file.Position + bytes.Length + 65536 < ArchiveLimit);
                        if (!(Available(value.Directory) >= bytes.Length + 65536L)) throw new IOException("ProfileBackup.Space");
                        using var stream = zip.CreateEntry(entryName, CompressionLevel.NoCompression).Open();
                        stream.Write(bytes);
                        StoreWriteTrace.Observer?.Invoke("profile-backup.pending", bytes.Length);
                        Observe?.Invoke("EntryWritten");
                    }
                }
                file.Flush(true);
                var archive = Verify(file, token);
                Require(ToolCleanupFile.HasSingleLink(handle));
                stamp = new(path, file.Length, archive.Digest, PublicationFileIdentity.Read(handle) ??
                    throw new IOException("ProfileBackup.Invalid"), File.GetLastWriteTimeUtc(handle), archive.Header.Created, value.Categories);
                Observe?.Invoke("Verified");
                token.ThrowIfCancellationRequested();
                published = PublicationFileIdentity.TryRename(handle, path);
                if (!published) throw new IOException("ProfileBackup.Invalid");
            }
            finally
            {
                if (!published && ToolCleanupFile.HasSingleLink(handle)) ToolCleanupFile.MarkForDeletion(handle);
            }
        }
        // Windows finalizes the last-write timestamp on closing the write handle.
        stamp = stamp with { LastWriteUtc = File.GetLastWriteTimeUtc(path) };
        Require(Matches(stamp));
        await RememberAsync(index, stamp, value.Keep).ConfigureAwait(false);
        return new(path, stamp.Bytes, data.Count(value.Categories), data.Excluded);
    }

    private static Archive ReadArchive(string path, CancellationToken token)
    {
        path = OrganizerPathSafety.LocalPath(path);
        using var held = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path)!, false, "ProfileBackup.Invalid");
        using var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: false);
        Require(ToolCleanupFile.HasSingleLink(handle));
        using var file = new FileStream(handle, FileAccess.Read);
        return Verify(file, token);
    }

    private static Archive Verify(FileStream file, CancellationToken token)
    {
        try { return VerifyContents(file, token); }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException or
            InvalidOperationException or NotSupportedException or OverflowException)
        { throw new InvalidDataException("ProfileBackup.Invalid"); }
    }

    private static Archive VerifyContents(FileStream file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Our format writes a small, single-disk directory without ZIP64 or a comment.
        // Bound its size before ZipArchive allocates entry objects.
        Require(file.Length is >= 22 and <= ArchiveLimit);
        file.Position = file.Length - 22;
        Span<byte> end = stackalloc byte[22];
        file.ReadExactly(end);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        var central = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
        Require(BinaryPrimitives.ReadUInt32LittleEndian(end) == 0x06054b50 &&
            BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) == 0 && count is >= 2 and <= 8 &&
            BinaryPrimitives.ReadUInt16LittleEndian(end[8..]) == count && central <= 65536 &&
            BinaryPrimitives.ReadUInt32LittleEndian(end[16..]) + (long)central == file.Length - 22 &&
            BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) == 0);
        file.Position = 0;
        var digest = Convert.ToHexString(SHA256.HashData(file));
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        Require(zip.Entries.Count == count && zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == count);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            Require(entry.Length is > 0 and <= EntryLimit && entry.CompressedLength == entry.Length &&
                (total += entry.Length) <= ArchiveLimit);
        }
        var manifest = zip.GetEntry("manifest.json");
        Require(manifest is { Length: <= 65536 });
        var header = Decode<Manifest>(Read(manifest!));
        ValidateCategories(header.Categories);
        var expected = Stores.Where(c => header.Categories.HasFlag(c)).ToArray();
        Require(header.SchemaVersion == 1 && header.Entries.Length == expected.Length && count == expected.Length + 1 &&
            header.ApplicationVersion is { Length: > 0 and <= 120 } && header.Created != default && IsDigest(header.Computer) &&
            header.ExcludedRows >= 0 && header.Exclusions.SequenceEqual(Exclusions));
        var data = new Snapshot { Excluded = header.ExcludedRows };
        foreach (var category in expected)
        {
            token.ThrowIfCancellationRequested();
            var name = EntryName(category);
            var part = header.Entries.SingleOrDefault(e => e.Name == name);
            var entry = zip.GetEntry(name);
            Require(part is { Version: 1 } && entry is not null && entry.Length == part.Size);
            var bytes = Read(entry!);
            Require(Hash(bytes) == part!.Sha256);
            switch (category)
            {
                case ProfileCategory.Settings:
                    data.Settings = Decode<Preferences>(bytes);
                    data.Settings.Apply(new AppSettings());
                    break;
                case ProfileCategory.Presets:
                    data.Presets = Decode<Preset[]>(bytes);
                    Require(data.Presets.Length <= 100 &&
                        data.Presets.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == data.Presets.Length);
                    Unique(data.Presets.Select(p => p.Id));
                    foreach (var p in data.Presets) p.Expand();
                    break;
                case ProfileCategory.Queue:
                    data.Queue = Decode<Queued[]>(bytes);
                    Unique(data.Queue.Select(q => q.Info.Id));
                    foreach (var q in data.Queue) q.Expand();
                    break;
                case ProfileCategory.History:
                    data.History = Decode<Past[]>(bytes);
                    Require(data.History.Length <= 250000 &&
                        data.History.Select(h => (h.Info.Id, h.Part)).Distinct().Count() == data.History.Length);
                    foreach (var h in data.History) h.Expand();
                    break;
                case ProfileCategory.Batch:
                    data.Batch = Decode<BatchGroup[]>(bytes);
                    Require(data.Batch.Length <= 4096);
                    Unique(data.Batch.Select(g => g.Id));
                    foreach (var group in data.Batch)
                    {
                        group.Expand();
                        Unique(group.Rows.Select(r => r.Id));
                        for (int i = 0; i < group.Rows.Length; i++) group.Rows[i].Expand(i + 1);
                    }
                    break;
                case ProfileCategory.Live:
                    data.Live = Decode<Recording[]>(bytes);
                    Unique(data.Live.Select(l => l.Id));
                    foreach (var l in data.Live) l.Expand();
                    break;
                case ProfileCategory.Lists:
                    data.Lists = ProjectLists(Decode<SavedListDocument>(bytes), header.Categories);
                    Require(JsonSerializer.SerializeToUtf8Bytes(data.Lists, Strict).AsSpan().SequenceEqual(bytes));
                    break;
            }
        }
        Require(MissingDependencies(data, header.Categories, token) == 0);
        return new(header, data, digest);

        static void Unique(IEnumerable<Guid> ids)
        {
            var seen = new HashSet<Guid>();
            foreach (var id in ids) Require(id != Guid.Empty && seen.Add(id) && seen.Count <= 250000);
        }

        static T Decode<T>(byte[] bytes) where T : class =>
            JsonSerializer.Deserialize<T>(bytes, Strict) ?? throw new InvalidDataException("ProfileBackup.Invalid");

        static byte[] Read(ZipArchiveEntry entry)
        {
            using var source = entry.Open();
            var buffer = new byte[(int)entry.Length];
            source.ReadExactly(buffer);
            Require(source.ReadByte() == -1);
            return buffer;
        }
    }
}
