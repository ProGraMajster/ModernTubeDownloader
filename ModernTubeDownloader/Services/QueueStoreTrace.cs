namespace ModernTubeDownloader.Services;

// Scoped qualification observer. Captures I/O facts without inspecting queue content.
internal static class QueueStoreTrace
{
    private static readonly AsyncLocal<Action<Sample>?> observer = new();
    internal static Action<Sample>? Observer { get => observer.Value; set => observer.Value = value; }
    internal sealed record Sample(string Operation, int? Items = null, long? Bytes = null, long? Revision = null, double? Milliseconds = null);
}
