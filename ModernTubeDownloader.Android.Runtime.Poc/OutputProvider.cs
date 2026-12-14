using Android.Content;

namespace ModernTubeDownloader.Android.Runtime.Poc;

[ContentProvider(["com.programajster.moderntubedownloader.runtimepoc.outputs"],
    Name = "com.programajster.moderntubedownloader.runtimepoc.OutputProvider", Exported = false, GrantUriPermissions = true)]
public sealed class OutputProvider : VerifiedOutputProvider;
