using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class SavedListService
{
    internal const int MaximumItems = 50_000;
    private const int MaximumSeen = 100_000;
    private const int MaximumBytes = 64 * 1024 * 1024;
    private const string Invalid = "Discovery.InvalidResult";
    private static readonly JsonSerializerOptions Format = new(JsonDefaults.Options)
    {
        WriteIndented = false, MaxDepth = 12, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict, AllowDuplicateProperties = false
    };
    private static readonly AtomicJsonFile.PathGateRegistry Files = new();
    private static string PathFor(AppPaths paths) => Path.Combine(paths.RootDirectory, "saved-lists.json");

    internal static async Task<SavedListDocument> ReadDocumentAsync(AppPaths paths, CancellationToken token = default)
    {
        var path = PathFor(paths);
        using var access = await Files.AcquireAsync(path, token).ConfigureAwait(false);
        if (OrganizerPathSafety.CheckAncestors(path) is null) return new(1, []);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (file.Length is < 2 or > MaximumBytes) throw new InvalidDataException(Invalid);
        var document = await JsonSerializer.DeserializeAsync<SavedListDocument>(file, Format, token).ConfigureAwait(false);
        Validate(document ?? throw new InvalidDataException(Invalid));
        return document;
    }

    internal static async Task WriteDocumentAsync(AppPaths paths, SavedListDocument document, CancellationToken token = default)
    {
        Validate(document);
        var path = PathFor(paths);
        using var access = await Files.AcquireAsync(path, token).ConfigureAwait(false);
        OrganizerPathSafety.CheckAncestors(path);
        var json = JsonSerializer.Serialize(document, Format);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new InvalidDataException(Invalid);
        await AtomicJsonFile.WriteRawJsonAsync(path, json, token).ConfigureAwait(false);
    }

    internal static SavedListDocument ValidateImport(SavedListDocument document)
    {
        Validate(document);
        static SavedListItem[]? Clean(SavedListItem[]? rows) => rows?.Select(row => row with
            { Title = ProfileBackupService.PublicLabel(row.Title, row.MediaId) }).ToArray();
        // Keep the accepted snapshot for manual review. A portable file can
        // never supply a live consent, an in-flight page or an overdue timer.
        return new(1, document.Sources.Select(source => source with
        {
            Options = source.Options with
            {
                Enabled = false, Paused = false, AutoAdd = false, Approval = null,
                Archive = ProfileBackupService.PublicLabel(source.Options.Archive, "default")
            },
            ApprovalDigest = null, NextAttempt = null, LastAttempt = null, RetryAfter = null, Failures = 0,
            Title = ProfileBackupService.PublicLabel(source.Title, source.Id.ToString("N")),
            Status = source.HasBaseline ? SavedListStatus.Baseline : SavedListStatus.Pending,
            Pending = null, Lookahead = null, ExpectedCount = null, Current = Clean(source.Current), Previous = Clean(source.Previous)
        }).ToArray());
    }

    private static void Validate(SavedListDocument document)
    {
        if (document is not { SchemaVersion: 1, Sources.Length: <= 100 }) throw new InvalidDataException(Invalid);
        var ids = new HashSet<Guid>();
        var urls = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in document.Sources)
        {
            if (source is null || source.Id == Guid.Empty || source.Revision == Guid.Empty || !ids.Add(source.Id) ||
                !urls.Add(source.Url) || SavedListDiscovery.Normalize(source.Url) != source.Url ||
                !ValidLabel(source.Title) || !Enum.IsDefined(source.Status) || source.Failures is < 0 or > 16 ||
                source.Options is not { IntervalMinutes: >= 15 and <= 10080, MaxItems: >= 1 and <= MaximumItems,
                    TimeoutSeconds: >= 10 and <= 1800, AutoLimit: >= 1 and <= 30 } options ||
                options.PresetId == Guid.Empty || !YtDlpArchivePolicy.IsName(options.Archive) ||
                options.Enabled && !source.HasBaseline || !options.Enabled && (options.Paused || options.AutoAdd) ||
                options.AutoAdd != (source.ApprovalDigest is not null) ||
                source.ApprovalDigest is { } digest && (digest.Length != 64 || !digest.All(char.IsAsciiHexDigitUpper)) ||
                source.IsWatching != source.NextAttempt.HasValue ||
                source.Seen is not { Length: <= MaximumSeen } || source.Seen.Any(id => !SavedListDiscovery.IsVideo(id)) ||
                source.Returned is not { Length: <= MaximumItems } || source.Returned.Any(id => !SavedListDiscovery.IsVideo(id)) ||
                source.Current is null && source.Previous is not null ||
                source.Pending is null && source.ExpectedCount.HasValue || source.ExpectedCount < source.Pending?.Length ||
                source.Lookahead is { } next && (source.Pending is null || !ValidSnapshot([next])) ||
                !ValidSnapshot(source.Previous) || !ValidSnapshot(source.Current) || !ValidSnapshot(source.Pending))
                throw new InvalidDataException(Invalid);
            var seen = source.Seen.ToHashSet(StringComparer.Ordinal);
            if (seen.Count != source.Seen.Length || source.Returned.Any(id => !seen.Contains(id)) ||
                seen.Count < MaximumSeen && source.Current?.Any(item => !seen.Contains(item.MediaId)) == true)
                throw new InvalidDataException(Invalid);
        }

        static bool ValidLabel(string? text) => text is { Length: > 0 and <= 160 } && !text.Any(char.IsControl);
        static bool ValidSnapshot(SavedListItem[]? items) => items is null || items.Length <= MaximumItems &&
            items.All(item => item is not null && ValidLabel(item.Title) && SavedListDiscovery.IsVideo(item.MediaId) &&
                !(item.Unavailable && item.PublicVod));
    }

    internal async Task<IReadOnlyList<SavedListSource>> ReadAsync(CancellationToken token = default) =>
        (await ReadDocumentAsync(paths, token).ConfigureAwait(false)).Sources;

    private static SavedListSource Find(SavedListDocument document, Guid id) =>
        document.Sources.SingleOrDefault(value => value.Id == id) ?? throw new InvalidDataException(Invalid);

    private Task CommitAsync(SavedListDocument document, SavedListSource updated, CancellationToken token) =>
        WriteDocumentAsync(paths, new(1, document.Sources.Select(item => item.Id == updated.Id ? updated : item).ToArray()), token);

    internal async Task<SavedListSource> SaveAsync(string url, SavedListOptions options, CancellationToken token = default)
    {
        url = SavedListDiscovery.Normalize(url.Trim());
        using var hold = await EnterAsync(token).ConfigureAwait(false);
        var document = await ReadDocumentAsync(paths, token).ConfigureAwait(false);
        var source = new SavedListSource(Guid.NewGuid(), url, url, options) { Revision = Guid.NewGuid() };
        await WriteDocumentAsync(paths, new(1, [.. document.Sources, source]), token).ConfigureAwait(false);
        return source;
    }

    internal async Task<SavedListSource> ConfigureAsync(Guid id, SavedListOptions options, CancellationToken token = default)
    {
        Cancel(id);
        using var hold = await EnterAsync(token).ConfigureAwait(false);
        var document = await ReadDocumentAsync(paths, token).ConfigureAwait(false);
        var source = Find(document, id);
        string? digest = null;
        if (options.AutoAdd)
        {
            if (options.Approval is null && source.Options.AutoAdd && source.Options == (options with { Paused = source.Options.Paused }))
                digest = source.ApprovalDigest;
            else
            {
                if (options.Approval is null ||
                    Describe(source, options, await ResolveAsync(options, token).ConfigureAwait(false)) != options.Approval)
                    throw new InvalidDataException("Preset.Changed");
                digest = options.Approval.Digest;
            }
        }
        var due = clock.GetUtcNow().AddMinutes(Math.Clamp(options.IntervalMinutes, 15, 10080));
        var updated = source with
        {
            Revision = Guid.NewGuid(), Options = options with { Approval = null }, ApprovalDigest = digest,
            NextAttempt = !options.Enabled || options.Paused ? null : source.RetryAfter > due ? source.RetryAfter : due
        };
        await CommitAsync(document, updated, token).ConfigureAwait(false);
        Wake();
        return updated;
    }

    internal async Task RemoveAsync(Guid id, CancellationToken token = default)
    {
        Cancel(id);
        using var hold = await EnterAsync(token).ConfigureAwait(false);
        var document = await ReadDocumentAsync(paths, token).ConfigureAwait(false);
        Find(document, id);
        await WriteDocumentAsync(paths, new(1, document.Sources.Where(value => value.Id != id).ToArray()), token).ConfigureAwait(false);
        Wake();
    }
}
