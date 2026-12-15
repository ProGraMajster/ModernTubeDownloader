namespace ModernTubeDownloader.Infrastructure;

// Qualification observer for logical bytes written to staging files. Renames write no payload.
internal static class StoreWriteTrace
{
    private static readonly AsyncLocal<Action<string, long>?> observer = new();
    internal static Action<string, long>? Observer { get => observer.Value; set => observer.Value = value; }
}
