using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

public sealed partial class ToolManager
{
    internal async Task<ToolUsageLease?> AcquireReviewedYtDlpAsync(string policy, YtDlpRuntimeVerifier verifier,
        CancellationToken token, string? requiredDigest = null)
    {
        await Start().WaitAsync(token).ConfigureAwait(false);
        await toolAdmission.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var active = GetInfo(ExternalToolKind.YtDlp);
            var pending = GetPendingInstallationUnsafe(ExternalToolKind.YtDlp)?.ExecutableRelativePath;
            var candidates = new List<(string Path, string? Version, bool Managed)>();
            if (active is { Installed: true, ExecutablePath: { } activePath })
                candidates.Add((activePath, active.InstalledVersion, active.ManagedByApplication));
            var installations = persistedState.ManagedVersions.Values.Where(version => version.Kind == ExternalToolKind.YtDlp)
                .Select(version => version.Installation).Append(persistedState.PreviousVersions.GetValueOrDefault(ExternalToolKind.YtDlp));
            foreach (var installation in installations.OfType<ToolInstallationState>())
            {
                if (installation.ExecutableRelativePath.Equals(pending, StringComparison.OrdinalIgnoreCase) ||
                    !IsReviewedForPolicy(installation, policy)) continue;
                try
                {
                    var path = ResolveManagedPath(installation.ExecutableRelativePath);
                    InstallationRoot(ExternalToolKind.YtDlp, installation);
                    if (OrganizerPathSafety.CheckAncestors(path) is not null) candidates.Add((path, installation.Version, true));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }

            (FileStream Handle, YtDlpRuntimeEvidence Evidence, string Path, bool Managed)? best = null;
            try
            {
                foreach (var candidate in candidates.DistinctBy(candidate => candidate.Path, StringComparer.OrdinalIgnoreCase)
                             .OrderByDescending(candidate => ParseRuntimeVersion(candidate.Version)))
                {
                    token.ThrowIfCancellationRequested();
                    if (best is { } current && candidate.Managed && ParseRuntimeVersion(candidate.Version) <=
                        ParseRuntimeVersion(current.Evidence.Identity.Version)) continue;
                    await using var probe = new ToolUsageLease(ExternalToolKind.YtDlp, candidate.Path, null,
                        () => ValueTask.CompletedTask, candidate.Version, candidate.Managed);
                    FileStream? handle = null;
                    try
                    {
                        handle = YtDlpRuntimeVerifier.OpenLeasedExecutable(probe);
                        var evidence = await verifier.InspectAsync(probe, handle, token, policy).ConfigureAwait(false);
                        if (requiredDigest is not null && !string.Equals(evidence.Identity.Sha256, requiredDigest, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (best is { } verified && ParseRuntimeVersion(evidence.Identity.Version) <=
                            ParseRuntimeVersion(verified.Evidence.Identity.Version)) continue;
                        best?.Handle.Dispose();
                        best = (handle, evidence, candidate.Path, candidate.Managed);
                        handle = null;
                    }
                    catch (YtDlpJobOptionException) { }
                    finally { handle?.Dispose(); }
                }
                if (best is not { } selected) return null;
                lock (stateLock) usageCounts[ExternalToolKind.YtDlp]++;
                best = null;
                return new ToolUsageLease(ExternalToolKind.YtDlp, selected.Path, null, () => ReleaseAsync(ExternalToolKind.YtDlp),
                    selected.Evidence.Identity.Version, selected.Managed)
                    { InspectedExecutable = selected.Handle, RuntimeEvidence = selected.Evidence };
            }
            finally { best?.Handle.Dispose(); }
        }
        finally { toolAdmission.Release(); }
    }

    private static Version ParseRuntimeVersion(string? version) => Version.TryParse(version, out var value) ? value : new(0, 0);

    private static bool IsReviewedForPolicy(ToolInstallationState installation, string policy) =>
        YtDlpReviewedReleases.Windows.Any(release => !release.Withdrawn && release.Version == installation.Version &&
            string.Equals(release.Sha256, installation.Sha256, StringComparison.OrdinalIgnoreCase) && release.CompatiblePolicies.Contains(policy));
}
