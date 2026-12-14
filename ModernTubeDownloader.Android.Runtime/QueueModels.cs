using System.Text.Json.Serialization;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

public sealed record QueueRuntimeIdentity(YtDlpRuntimeIdentity YtDlp, string Python, string Ffmpeg, string Ffprobe,
    string QuickJs, string Ejs);

public sealed record QueueOption(string Name, string? Text, YtDlpConfigurationLevel Origin);

public sealed record QueueDownloadPlan(YtDlpCatalogIdentity Catalog, QueueRuntimeIdentity Runtime,
    YtDlpToolRequirement RequiredTools, QueueOption[] Options, string Format, string FormatSignature,
    string OutputFormat, bool Subtitles, bool Audio, bool NeedsAudio);

public sealed record LocalDownloadRequest(int Version, Guid JobId, string Source, string? Extractor, string? MediaId,
    string Title, string? Resolution, string Selection, QueueDownloadPlan Plan, string? Fixture = null, string? Thumbnail = null)
{
    public const int CurrentVersion = 1;
    [JsonIgnore] public ExecutionTarget Target => ExecutionTarget.Local;
}

public sealed record LocalDownloadJob(LocalDownloadRequest Request, DownloadJobState State, Guid? AttemptId,
    int AttemptCount, DateTimeOffset Created, DateTimeOffset Updated, DownloadFailure? Failure, string? Error,
    DownloadArtifact? Artifact, bool CancellationRequested);

public sealed record QueuePublication(string Format, string Name, long Bytes, string Sha256);
