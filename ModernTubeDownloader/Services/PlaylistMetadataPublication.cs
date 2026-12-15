using System.Collections.Concurrent;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Settings;
using SkiaSharp;

namespace ModernTubeDownloader.Services;

internal sealed partial class PlaylistMetadataPublication(AppPaths paths, QueueStorageSafety? storage)
{
    private static readonly AtomicJsonFile.PathGateRegistry Gates = new();
    private readonly ConcurrentDictionary<Guid, byte> completed = new();
    internal sealed record Plan(Guid Id, string Destination, string BaseName, string[] Suffixes, FileConflictBehavior Conflict);

    internal static Plan? Preview(PlaylistMetadata playlist, IReadOnlyList<DownloadQueueItem> items,
        YtDlpOutputIntent? output, AppSettings settings)
    {
        if (output?.PlaylistMetafiles != true || items.Count == 0) return null;
        var files = new List<string>();
        if (output.Metadata ?? items[0].OutputOptions?.WriteSidecar ?? settings.SaveMetadataJsonSidecar)
            files.Add("json");
        if (output.Description == true && DownloadOutputArtifacts.PublicText(playlist.Description) is not null)
            files.Add("description");
        if ((output.Thumbnail == true || output.AllThumbnails) && playlist.ThumbnailUrl is not null)
            files.Add(output.ThumbnailExtension());
        if (files.Count == 0) return null;

        var directories = items.Select(item => DownloadOutputPolicy.NormalizeDirectory(item.OutputDirectory ?? settings.FinalOutputDirectory))
            .Distinct(OrganizerPathSafety.Comparer).ToArray();
        if (directories.Length != 1 || output.Template.Contains('/')) throw new ArgumentException("Playlist.MetadataDestination");
        var rendered = YtDlpOutputPolicy.Render(new("%(title)s [%(id)s] playlist.%(ext)s",
            RestrictNames: output.RestrictNames, SegmentLength: output.SegmentLength),
            new Dictionary<string, string?> { ["title"] = PublicValue(playlist.Title), ["id"] = PublicId(playlist.Id) }, "json");
        var name = Path.GetFileNameWithoutExtension(rendered);
        if (Path.Combine(directories[0], name + "." + files.MaxBy(value => value.Length)).Length > 240)
            throw new ArgumentException("Playlist.MetadataDestination");
        var conflict = settings.ConflictBehavior == FileConflictBehavior.Fail ? FileConflictBehavior.Fail : FileConflictBehavior.Rename;
        return new(Guid.NewGuid(), directories[0], name, [.. files], conflict);
    }

    internal async Task PrepareAsync(Plan plan, PlaylistMetadata playlist, IReadOnlyList<DownloadQueueItem> items,
        ThumbnailCacheService thumbnails, CancellationToken token)
    {
        var workspace = Workspace(plan.Id);
        using var folder = OrganizerPathSafety.HoldDirectory(workspace, create: true, "Playlist.MetadataDestination");
        foreach (var suffix in plan.Suffixes)
        {
            token.ThrowIfCancellationRequested();
            var file = Path.Combine(workspace, "metadata." + suffix);
            if (suffix == "json")
            {
                var document = new
                {
                    id = PublicId(playlist.Id),
                    title = PublicValue(playlist.Title),
                    channel = PublicValue(playlist.Channel),
                    entries = items.Select(item => new
                    {
                        id = PublicId(item.VideoId), title = PublicValue(item.Title), playlist_index = item.PlaylistIndex
                    })
                };
                await AtomicJsonFile.WriteRawJsonAsync(file, JsonSerializer.Serialize(document, JsonDefaults.Options), token).ConfigureAwait(false);
            }
            else if (suffix == "description")
                await AtomicJsonFile.WriteRawJsonAsync(file, PublicValue(playlist.Description)!, token).ConfigureAwait(false);
            else
            {
                using var bitmap = await thumbnails.GetExportCopyAsync(playlist.ThumbnailUrl!, token).ConfigureAwait(false)
                    ?? throw new IOException("Playlist.MetadataThumbnail");
                var format = suffix switch
                {
                    "png" => SKEncodedImageFormat.Png,
                    "webp" => SKEncodedImageFormat.Webp,
                    _ => SKEncodedImageFormat.Jpeg
                };
                using var encoded = bitmap.Encode(format, 90) ?? throw new IOException("Playlist.MetadataThumbnail");
                await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                encoded.SaveTo(target);
                target.Flush(true);
            }
        }
        await AtomicJsonFile.WriteRawJsonAsync(Path.Combine(workspace, "intent.json"),
            JsonSerializer.Serialize(plan, JsonDefaults.Options), token).ConfigureAwait(false);
        foreach (var item in items)
        {
            item.OutputDirectory = plan.Destination;
            item.PlaylistPublicationId = plan.Id;
        }
    }

    internal async Task PublishAsync(Guid id, CancellationToken token)
    {
        if (completed.ContainsKey(id)) return;
        var workspace = Workspace(id);
        var intentFile = Path.Combine(workspace, "intent.json");
        using var gate = await Gates.AcquireAsync(intentFile, token).ConfigureAwait(false);
        if (completed.ContainsKey(id)) return;
        using var folder = OrganizerPathSafety.HoldDirectory(workspace, create: false, "Playlist.MetadataDestination");
        await using var intent = QueueMetadataStore.OpenRead(intentFile);
        var plan = await JsonSerializer.DeserializeAsync<Plan>(intent, JsonDefaults.Options, token).ConfigureAwait(false);
        if (plan is null || plan.Id != id || plan.Suffixes.Length is 0 or > 3 ||
            plan.Suffixes.Distinct(StringComparer.Ordinal).Count() != plan.Suffixes.Length ||
            plan.Suffixes.Select(Kind).Distinct().Count() != plan.Suffixes.Length)
            throw new InvalidDataException("Playlist.MetadataDestination");
        OrganizerPathSafety.ValidateName(plan.BaseName);
        var owner = new DownloadQueueItem { Id = id, JobSessionId = id };
        var publisher = new DownloadArtifactPublisher(paths, storage);
        var lead = Kind(plan.Suffixes[0]);
        if (await publisher.ResumeAsync(owner, token, lead: lead).ConfigureAwait(false) is null)
        {
            var inputs = plan.Suffixes.Select(suffix => new ArtifactInput(Kind(suffix), suffix,
                Path.Combine(workspace, "metadata." + suffix), Required: true)).ToArray();
            await publisher.PublishAsync(owner, workspace, plan.Destination, plan.BaseName + "." + plan.Suffixes[0],
                inputs, false, plan.Conflict, token, lead: lead).ConfigureAwait(false);
        }
        completed.TryAdd(id, 0);
    }

    private string Workspace(Guid id) => Path.Combine(paths.RootDirectory, "PlaylistPublications", id.ToString("N"));
    private static DownloadArtifactKind Kind(string suffix) => suffix switch
    {
        "json" => DownloadArtifactKind.Metadata,
        "description" => DownloadArtifactKind.Description,
        "jpg" or "png" or "webp" => DownloadArtifactKind.Thumbnail,
        _ => throw new InvalidDataException("Playlist.MetadataDestination")
    };

    private static string? PublicId(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_') ? value : null;

    private static string? PublicValue(string? value)
    {
        var text = DownloadOutputArtifacts.PublicText(value);
        if (text is null) return null;
        return LocalPath().Replace(text, "[redacted]");
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)(?:\b[A-Z]:[\\/]|\\\\)[^\r\n]+",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex LocalPath();
}
