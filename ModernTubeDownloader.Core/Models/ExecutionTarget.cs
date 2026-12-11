namespace ModernTubeDownloader.Models;

public sealed record ExecutionTarget
{
    private ExecutionTarget(Guid? pairedHostId) => PairedHostId = pairedHostId;

    public static ExecutionTarget Local { get; } = new((Guid?)null);
    public Guid? PairedHostId { get; }
    public bool IsLocal => PairedHostId is null;

    public static ExecutionTarget PairedHost(Guid hostId) => hostId != Guid.Empty
        ? new(hostId)
        : throw new ArgumentException("A paired host requires a stable identity.", nameof(hostId));
}
