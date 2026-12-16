namespace ModernTubeDownloader.Models;

internal enum PlaylistCheckState { Unchecked, Checking, Ready, MetadataOnly, Failed, Cancelled }

internal sealed record PlaylistFormatCheck(PlaylistCheckState State, string? MessageKey = null,
    PlaylistMetadataDetails? Details = null, bool KnownNoFormats = false);

internal sealed record PlaylistMetadataDetails(string Id, string Title, string Channel, double? Duration, string? UploadDate)
{
    internal VideoMetadata ForDisplay(string source) => new()
    {
        Id = Id, Title = Title, Channel = Channel, DurationSeconds = Duration,
        UploadDate = UploadDate, WebpageUrl = source, MetadataOnly = true
    };
}
