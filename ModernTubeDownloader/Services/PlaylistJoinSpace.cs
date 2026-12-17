namespace ModernTubeDownloader.Services;

internal static class PlaylistJoinSpace
{
    internal const long MaximumInputBytes = 64L * 1024 * 1024 * 1024;
    internal const double MaximumInputSeconds = 4 * 3600;
    internal static readonly TimeSpan LocalWorkTimeout = TimeSpan.FromMinutes(15);

    internal static long InputBytes(IEnumerable<long> sizes)
    {
        var sum = sizes.Sum(size => (decimal)size);
        if (sum < 0 || sum > MaximumInputBytes) throw new PlaylistJoinException("Join.Size");
        return (long)sum;
    }

    internal static void CheckDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > MaximumInputSeconds)
            throw new PlaylistJoinException("Join.Size");
    }

    internal static StorageAllocation[] ForJoin(string work, string destination, long total, long alreadyCopied, bool adopt)
    {
        // Header, index and timestamp overhead varies with the inputs. This is a
        // planning estimate. The publisher checks the measured byte length for a copy.
        var output = total + Math.Max(1024 * 1024, total / 50);
        return [new(work, total - alreadyCopied + output), new(destination, adopt ? 0 : output)];
    }
}
