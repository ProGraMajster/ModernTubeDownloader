using System.Collections.Immutable;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpReviewedRelease(string Version, string Architecture, string Variant, string Sha256,
    ImmutableHashSet<string> CompatiblePolicies);

public static class YtDlpReviewedReleases
{
    public static ImmutableArray<YtDlpReviewedRelease> Windows { get; } =
    [
        new(YtDlpSubtitlePolicy.Version, "x64", "windows-x64-official", YtDlpSubtitlePolicy.WindowsX64Sha256,
            [YtDlpSubtitlePolicy.Id, YtDlpMediaPolicy.Id])
    ];

    public static YtDlpReviewedRelease? Find(string version, string architecture, string sha256) => Windows.SingleOrDefault(release =>
        release.Version == version && release.Architecture == architecture &&
        string.Equals(release.Sha256, sha256, StringComparison.OrdinalIgnoreCase));

    public static bool Allows(YtDlpRuntimeIdentity runtime, string policy) => Windows.Any(release =>
        release.Version == runtime.Version && release.Variant == runtime.Variant &&
        string.Equals(release.Sha256, runtime.Sha256, StringComparison.OrdinalIgnoreCase) && release.CompatiblePolicies.Contains(policy));
}
