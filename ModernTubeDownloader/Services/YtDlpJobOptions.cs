using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Services;

internal enum YtDlpJobOptionError { SnapshotUnsupported, LegacyChanged, RuntimeUnsupported, ComponentsUnavailable }

internal sealed class YtDlpJobOptionException(YtDlpJobOptionError reason) : InvalidOperationException(reason.ToString())
{
    internal YtDlpJobOptionError Reason { get; } = reason;
    internal string MessageKey => "YtDlp.Job." + Reason;
}

internal static class YtDlpJobOptions
{
    internal static JsonElement Capture(SubtitleOptions options, YtDlpConfigurationLevel level,
        LegacyYtDlpConfiguration legacy) =>
        JsonSerializer.SerializeToElement(YtDlpSubtitlePolicy.Capture(options, level, legacy.Revision, legacy.IsActive), JsonDefaults.Options);

    internal static YtDlpJobSnapshot? Read(DownloadQueueItem item, LegacyYtDlpConfiguration legacy)
    {
        if (item.YtDlpOptionSnapshot is not { } json) return null;
        YtDlpJobSnapshot? snapshot;
        try { snapshot = json.Deserialize<YtDlpJobSnapshot>(JsonDefaults.Options); }
        catch (JsonException) { throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported); }

        if (snapshot is not { SchemaVersion: 1, PolicyId: YtDlpSubtitlePolicy.Id,
                PairedHostId: null, Context: YtDlpOperation.Subtitles, Subtitles: { } intent } ||
            snapshot.Catalog != YtDlpSubtitlePolicy.Catalog.Identity || !Enum.IsDefined(snapshot.SubtitleProvenance) ||
            intent.Languages.IsDefault || snapshot.ExpectedArtifacts.IsDefault)
            throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);

        YtDlpJobSnapshot normalized;
        try
        {
            normalized = YtDlpSubtitlePolicy.Capture(intent.ToOptions(), snapshot.SubtitleProvenance,
                snapshot.LegacyRevision, snapshot.UsesLegacyOptions);
        }
        catch (ArgumentException) { throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported); }
        if (normalized.RequiredTools != snapshot.RequiredTools ||
            !normalized.ExpectedArtifacts.SequenceEqual(snapshot.ExpectedArtifacts))
            throw new YtDlpJobOptionException(YtDlpJobOptionError.SnapshotUnsupported);
        if (snapshot.UsesLegacyOptions != legacy.IsActive ||
            snapshot.UsesLegacyOptions && snapshot.LegacyRevision != legacy.Revision)
            throw new YtDlpJobOptionException(YtDlpJobOptionError.LegacyChanged);

        return normalized;
    }
}
