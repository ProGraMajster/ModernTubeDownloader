using System.Collections.Immutable;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpReviewedRelease(string Version, string Architecture, string Variant, string Sha256,
    ImmutableHashSet<string> CompatiblePolicies, bool Withdrawn = false);

public static class YtDlpReviewedReleases
{
    public static ImmutableArray<YtDlpReviewedRelease> Windows { get; } =
    [
        new(YtDlpSubtitlePolicy.Version, "x64", "windows-x64-official", YtDlpSubtitlePolicy.WindowsX64Sha256,
            [YtDlpSubtitlePolicy.Id, YtDlpMediaPolicy.Id, YtDlpNetworkPolicy.Id, YtDlpExpertPolicy.Id]),
        new("2026.12.12", "x64", "windows-x64-official", "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6",
            [YtDlpSubtitlePolicy.Id, YtDlpMediaPolicy.Id, YtDlpNetworkPolicy.Id, YtDlpExpertPolicy.Id])
    ];

    public static YtDlpReviewedRelease? Find(string version, string architecture, string sha256) => Windows.SingleOrDefault(release =>
        !release.Withdrawn && release.Version == version && release.Architecture == architecture &&
        string.Equals(release.Sha256, sha256, StringComparison.OrdinalIgnoreCase));

    public static bool Allows(YtDlpRuntimeIdentity runtime, string policy) => Windows.Any(release =>
        !release.Withdrawn && release.Version == runtime.Version && release.Variant == runtime.Variant &&
        string.Equals(release.Sha256, runtime.Sha256, StringComparison.OrdinalIgnoreCase) && release.CompatiblePolicies.Contains(policy));

    public static bool IsWithdrawn(string sha256) => Windows.Any(release => release.Withdrawn &&
        string.Equals(release.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
}
