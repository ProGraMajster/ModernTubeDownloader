using System.Collections.Concurrent;
using System.Diagnostics;

namespace ModernTubeDownloader.Infrastructure;

/// <summary>Sanitized, process-local presentation of children started by the canonical runner.</summary>
internal static class ProcessActivity
{
    private static readonly ConcurrentDictionary<int, Owned> active = new();
    internal sealed record Activity(string Name, TimeSpan Elapsed);
    internal sealed record Resource(string Tool, int Pid, long WorkingSet, long PrivateBytes, TimeSpan Cpu, TimeSpan Elapsed);
    internal sealed record Owned(string Name, long Start, long StartUtcTicks);
    internal static int Count => active.Count;
    internal static Lease Track(Process process, string executable, Guid? operation = null, int context = 0)
    {
        var tool = operation is { } idForLog ? ProcessLogContext.Vod?.StartTool(idForLog, context) : null;
        var name = Path.GetFileNameWithoutExtension(executable).ToLowerInvariant();
        // Custom executable paths and arguments never enter the UI telemetry.
        name = name switch { "yt-dlp" => "yt-dlp", "ffmpeg" => "FFmpeg", "ffprobe" => "ffprobe", "deno" => "Deno", "moderntubedownloader.updater" => "Updater", "moderntubedownloader.nativehost" => "NativeHost", _ => "Tool" };
        try
        {
            var id = process.Id;
            var owner = new Owned(name, Stopwatch.GetTimestamp(), process.StartTime.ToUniversalTime().Ticks);
            active[id] = owner;
            return new Lease(id, owner, tool);
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        { return new Lease(-1, null, tool); }
    }
    public static IReadOnlyList<Activity> Snapshot() => active.Values.Select(v => new Activity(v.Name, Stopwatch.GetElapsedTime(v.Start))).ToArray();
    internal static IReadOnlyList<Resource> Sample()
    {
        var result = new List<Resource>();
        foreach (var (id, owner) in active.Take(64))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.StartTime.ToUniversalTime().Ticks != owner.StartUtcTicks || process.HasExited) continue;
                result.Add(new(owner.Name, id, process.WorkingSet64, process.PrivateMemorySize64, process.TotalProcessorTime,
                    Stopwatch.GetElapsedTime(owner.Start)));
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) { }
        }
        return result;
    }

    internal sealed class Lease(int id, Owned? owner, VodAttemptDiagnostics.Tool? tool) : IDisposable
    {
        internal VodAttemptDiagnostics.Tool? Tool => tool;
        public void Dispose()
        {
            tool?.Dispose();
            if (owner is not null) active.TryRemove(new KeyValuePair<int, Owned>(id, owner));
        }
    }
}
