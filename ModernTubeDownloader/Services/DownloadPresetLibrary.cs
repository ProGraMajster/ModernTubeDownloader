using System.Text.Json;
using System.Text.Json.Serialization;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal sealed class DownloadPresetLibrary(AppPaths paths)
{
    private const int MaxPresets = 100;
    private const int MaxBytes = 256 * 1024;
    private readonly string path = Path.Combine(paths.RootDirectory, "download-presets.json");
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly JsonSerializerOptions ReadOptions = new(JsonDefaults.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 12
    };

    internal async Task<IReadOnlyList<DownloadPreset>> ReadAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { return await ReadCoreAsync(token).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    internal async Task<DownloadPreset> SaveAsync(Guid? existing, string name, DownloadPresetOptions options,
        CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var items = await ReadCoreAsync(token).ConfigureAwait(false);
            name = name.Trim();
            if (name.Length is < 1 or > 80 || name.Any(char.IsControl))
                throw new InvalidDataException("Preset.Invalid");
            if (items.Any(item => item.Id != existing && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Preset.DuplicateName");
            var index = existing is { } id ? items.FindIndex(item => item.Id == id) : -1;
            if (existing is not null && index < 0) throw new InvalidDataException("Preset.Changed");
            if (existing is null && items.Count >= MaxPresets) throw new InvalidDataException("Preset.Invalid");
            ValidateOptions(options);
            if (options.Subtitles is { Enabled: false })
                options = options with { Subtitles = new SubtitleOptions() };
            if (options.SponsorBlock is { Mode: SponsorBlockMode.Off })
                options = options with { SponsorBlock = new SponsorBlockOptions() };
            if (options.Directory is { } folder)
                options = options with { Directory = DownloadOutputPolicy.NormalizeDirectory(folder) };
            var value = new DownloadPreset(existing ?? Guid.NewGuid(), name, 1, options);
            if (index < 0) items.Add(value);
            else items[index] = value;
            await WriteCoreAsync(items, token).ConfigureAwait(false);
            return value;
        }
        finally { gate.Release(); }
    }

    internal async Task RemoveAsync(Guid id, CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var items = await ReadCoreAsync(token).ConfigureAwait(false);
            if (items.RemoveAll(item => item.Id == id) != 1) throw new InvalidDataException("Preset.Changed");
            await WriteCoreAsync(items, token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    internal static async Task<DownloadPreset> ReadPortableAsync(string source, CancellationToken token)
    {
        await using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (file.Length is < 2 or > MaxBytes) throw new InvalidDataException("Preset.Invalid");
        var entry = await JsonSerializer.DeserializeAsync<PortablePreset>(file, ReadOptions, token).ConfigureAwait(false);
        if (entry is not { SchemaVersion: 1, Name.Length: > 0 and <= 80, Options: { } options } ||
            entry.Name.Any(char.IsControl) || options.Directory is not null || options.Media?.Workflow?.Network is not null)
            throw new InvalidDataException("Preset.Invalid");
        ValidateOptions(options);
        return new(Guid.Empty, entry.Name, 1, options);
    }

    internal static async Task WritePortableAsync(string destination, DownloadPreset entry, CancellationToken token)
    {
        if (entry.Options.Media?.Workflow?.Network is not null) throw new InvalidDataException("Preset.LocalProfile");
        var options = entry.Options with { Directory = null };
        ValidateOptions(options);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new PortablePreset(1, entry.Name, options), ReadOptions);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Preset.Invalid");
        await using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true);
        await file.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    private sealed record PortablePreset(int SchemaVersion, string Name, DownloadPresetOptions Options);

    private async Task<List<DownloadPreset>> ReadCoreAsync(CancellationToken token)
    {
        FileStream stream;
        try { stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true); }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        await using (stream)
        {
            if (stream.Length is < 2 or > MaxBytes) throw new InvalidDataException("Preset.Invalid");
            var items = await JsonSerializer.DeserializeAsync<List<DownloadPreset>>(stream, ReadOptions, token).ConfigureAwait(false);
            if (items is null || items.Count > MaxPresets) throw new InvalidDataException("Preset.Invalid");
            var ids = new HashSet<Guid>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                if (item is null || item.SchemaVersion != 1 || item.Id == Guid.Empty || !ids.Add(item.Id) ||
                    item.Name is not { Length: > 0 and <= 80 } || item.Name != item.Name.Trim() ||
                    item.Name.Any(char.IsControl) || !names.Add(item.Name) || item.Options is null)
                    throw new InvalidDataException("Preset.Invalid");
                ValidateOptions(item.Options);
            }
            return items;
        }
    }

    private Task WriteCoreAsync(List<DownloadPreset> items, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(items, ReadOptions);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("Preset.Invalid");
        return AtomicJsonFile.WriteRawJsonAsync(path, json, token);
    }

    internal static EffectiveDownloadPreset Resolve(AppSettings settings, DownloadPreset preset, MediaTimeRange range,
        string? explicitQuality = null, PreferredVideoContainer? explicitContainer = null, SubtitleOptions? explicitSubtitles = null,
        SponsorBlockOptions? explicitSponsorBlock = null, string? explicitDirectory = null,
        YtDlpMediaIntent? explicitMedia = null, bool hasExplicitMedia = false)
    {
        var options = preset.Options;
        ValidateOptions(options);
        var preferences = DownloadPreferenceResolver.Resolve(
            new(QualityPreset.Find(settings.DefaultQualityPresetId), settings.PreferredVideoContainer,
                settings.SubtitleDefaults, settings.SponsorBlockDefaults, new(settings.StoreMetadataJson,
                    settings.SaveMetadataJsonSidecar, settings.SetFileCreationTimeFromMediaPublishDate, settings.DownloadThumbnail)),
            new(options.Quality, options.Container, options.Subtitles, options.SponsorBlock, options.StoreMetadata,
                options.WriteSidecar, options.UsePublishDate, options.IncludeThumbnail),
            new(explicitQuality, explicitContainer, explicitSubtitles, explicitSponsorBlock), range);
        var directory = DownloadOutputPolicy.NormalizeDirectory(explicitDirectory ?? options.Directory ?? settings.FinalOutputDirectory);
        return new(preset.Name, preferences.Quality, preferences.Container, preferences.Subtitles,
            preferences.SponsorBlock, directory, preferences.Output)
        {
            SubtitleLevel = explicitSubtitles is not null ? YtDlpConfigurationLevel.Job
                : options.Subtitles is not null ? YtDlpConfigurationLevel.Preset : YtDlpConfigurationLevel.Global,
            Media = YtDlpMediaPolicy.Freeze(hasExplicitMedia ? explicitMedia : options.Media),
            MediaLevel = hasExplicitMedia ? YtDlpConfigurationLevel.Job : YtDlpConfigurationLevel.Preset
        };
    }

    private static void ValidateOptions(DownloadPresetOptions options)
    {
        if (options.Quality is { } quality && !QualityPreset.All.Any(item => item.Id == quality) ||
            options.Container is { } container && !Enum.IsDefined(container) ||
            options.Directory is { } directory && (directory.Length > 240 || !Path.IsPathFullyQualified(directory)) ||
            options.Subtitles is { } subtitles && (subtitles.AdditionalData is not null ||
                subtitles.Languages is null || subtitles.Languages.Count > 20 || subtitles.Languages.Any(code => code is null || code.Length > 48)) ||
            options.SponsorBlock is { } sponsor && (sponsor.AdditionalData is not null || sponsor.Categories is null ||
                sponsor.Categories.Count > 12 || sponsor.Categories.Any(category => category is null || category.Length > 32)))
            throw new InvalidDataException("Preset.Invalid");
        options.Subtitles?.Validate();
        options.SponsorBlock?.ToYtDlpCategories();
        if (YtDlpMediaPolicy.Freeze(options.Media) is { WorkingAudio: not null } or { Workflow.Network.RequiresRouteReview: true })
            throw new InvalidDataException("Preset.Invalid");
    }
}
