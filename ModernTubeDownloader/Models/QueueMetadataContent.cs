namespace ModernTubeDownloader.Models;

internal sealed record QueueMetadataReference(Guid Id, int Bytes, string Sha256);

// Queue snapshots share this one immutable payload. A new assignment creates a
// different payload, so a save of an older snapshot cannot attach its reference
// to newly analyzed metadata.
internal sealed class QueueMetadataContent(string? text, string? owner = null, QueueMetadataReference? reference = null)
{
    internal sealed record Location(string? Text, string? Owner, QueueMetadataReference? Reference);
    private Location location = new(text, owner, reference);
    internal Location Current => Volatile.Read(ref location);
    internal void RememberDurable(string owner, QueueMetadataReference reference) =>
        Volatile.Write(ref location, new(null, owner, reference));
}
