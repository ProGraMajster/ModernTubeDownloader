using Android.Content;
using ModernTubeDownloader.Android.Runtime;

namespace ModernTubeDownloader.Android;

[ContentProvider(["com.programajster.moderntubedownloader.android.alpha.outputs"],
    Name = "com.programajster.moderntubedownloader.android.alpha.OutputProvider", Exported = false, GrantUriPermissions = true)]
public sealed class OutputProvider : VerifiedOutputProvider;
