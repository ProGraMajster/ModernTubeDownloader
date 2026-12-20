namespace ModernTubeDownloader.Services;

internal enum DownloadRecoveryPoint
{
    JournalSaved, ArtifactStaged, ArtifactRenamed, CompanionPublished, ArtifactsPublished,
    HistorySaved, ArchiveSaved, HttpPrefixSaved, HttpBeyondPrefix,
    MetadataWriteStarted, MetadataReady, MetadataCommitted, PlaylistMetadataRenamed, MetadataSidecarRenamed, PlaylistJoinStarted,
    PlaylistJoinVerified, ArtifactAdopted, WorkingAudioSourceSaved, WorkingAudioStarted, WorkingAudioVerified, PrimaryMediaRenamed,
    ExpertArchivePreparing, ExpertArchivePublishing, IntervalEncodingStarted, SponsorChaptersStarted,
    JsonRefreshIntent, JsonRefreshSecured, JsonRefreshRenamed, JsonRefreshReferences
}

// The integration host installs the observer in its own process. Production has no command-line or configuration switch.
internal static class DownloadRecoveryCheckpoint
{
    internal static Action<DownloadRecoveryPoint>? Observer { get; set; }

    internal static void Reach(DownloadRecoveryPoint point) => Observer?.Invoke(point);
}
