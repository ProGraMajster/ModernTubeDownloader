using Android.Content;
using ModernTubeDownloader.Android.Runtime;

namespace ModernTubeDownloader.Android;

[ContentProvider(["com.programajster.moderntubedownloader.android.alpha.outputs"],
    Name = "com.programajster.moderntubedownloader.android.alpha.OutputProvider", Exported = false, GrantUriPermissions = true)]
public sealed class OutputProvider : VerifiedOutputProvider
{
    protected override string? LocateCompleted(Guid jobId, string name)
    {
        if (Context?.ApplicationContext is not AlphaApplication host) return null;
        host.Queue.OpenAsync().GetAwaiter().GetResult();
        return host.Queue.FindPublished(jobId, name);
    }
}
