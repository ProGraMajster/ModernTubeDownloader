using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Models;

public sealed record PlaylistJoinReceipt(Guid ArtifactId, long Bytes, string Sha256);

public sealed record PlaylistJoinPart(int Position, string Title, string VideoId, string SourceUrl,
    Guid JobId, Guid? JobSessionId, string? Variant, PlaylistJoinReceipt? Receipt);

public sealed record PlaylistJoinPlan(Guid ImportId, string PlaylistId, string Directory, string FileName,
    ImmutableArray<PlaylistJoinPart> Parts)
{
    [JsonIgnore] public const int MaximumParts = 53;
    public int Version { get; init; } = 1;
}

public sealed record PreparedPlaylistJoin(string Workspace, long Bytes, string Sha256, double Seconds);
