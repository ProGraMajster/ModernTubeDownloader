using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;
using System.Security.Cryptography;

namespace ModernTubeDownloader.Services;

public sealed partial class ToolManager
{
    internal YtDlpSignedRuntimeProfiles RuntimeProfiles { get; set; }
    private YtDlpRuntimeTrust currentRuntimeTrust = YtDlpRuntimeTrust.Embedded;

    internal async Task<YtDlpRuntimeTrust> ReadRuntimeTrustAsync(CancellationToken token)
    {
        var trust = await RuntimeProfiles.ReadAsync(token).ConfigureAwait(false);
        Volatile.Write(ref currentRuntimeTrust, trust);
        return trust;
    }

    private async Task<FileStream> OpenOwnedDenoAsync(ToolInfo tool, CancellationToken token)
    {
        if (!tool.ManagedByApplication || GetInstallation(ExternalToolKind.Deno) is not { } installed ||
            tool.ExecutablePath is not { } executable || !OrganizerPathSafety.Comparer.Equals(ResolveManagedPath(installed.ExecutableRelativePath), executable))
            throw new InvalidOperationException("Expert.DenoUnavailable");
        var root = InstallationRoot(ExternalToolKind.Deno, installed);
        var key = Path.GetRelativePath(paths.ToolsDirectory, root);
        var relative = Path.GetRelativePath(root, executable);
        if (!persistedState.ManagedVersions.TryGetValue(key, out var package) || package.Kind != ExternalToolKind.Deno ||
            package.Ownership.Files.SingleOrDefault(file => OrganizerPathSafety.Comparer.Equals(file.Name, relative)) is not { } entry ||
            OrganizerPathSafety.CheckAncestors(executable) is null)
            throw new InvalidOperationException("Expert.DenoUnavailable");
        var handle = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        try
        {
            if (handle.Length != entry.Length || !string.Equals(entry.Sha256,
                Convert.ToHexString(await SHA256.HashDataAsync(handle, token).ConfigureAwait(false)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Expert.DenoUnavailable");
            return handle;
        }
        catch { await handle.DisposeAsync().ConfigureAwait(false); throw; }
    }

    internal async Task<bool> RefreshRuntimeProfilesAsync(HttpClient client, CancellationToken token)
    {
        if (YtDlpSignedRuntimeProfiles.ProductionKeys.Count == 0) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await client.GetAsync(YtDlpSignedRuntimeProfiles.ReleaseAsset,
            HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
        await toolAdmission.WaitAsync(limit.Token).ConfigureAwait(false);
        try
        {
            var changed = await RuntimeProfiles.AcceptAsync(content, limit.Token).ConfigureAwait(false);
            await ReadRuntimeTrustAsync(limit.Token).ConfigureAwait(false);
            return changed;
        }
        finally { toolAdmission.Release(); }
    }

    private async Task<FileStream?> OpenIfRuntimeTrustRequiresCheckAsync(ExternalToolKind kind, string path, CancellationToken token)
    {
        if (kind != ExternalToolKind.YtDlp) return null;
        var trust = await ReadRuntimeTrustAsync(token).ConfigureAwait(false);
        if (trust.WithdrawnVersions.Count == 0 && trust.WithdrawnSha256.Count == 0) return null;
        var exact = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        try
        {
            var hash = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(exact, token).ConfigureAwait(false));
            if (trust.Withdrawn(hash) || trust.WithdrawnVersions.Count > 0 &&
                !trust.Approved.Any(release => string.Equals(release.Sha256, hash, StringComparison.OrdinalIgnoreCase)))
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            return exact;
        }
        catch { await exact.DisposeAsync().ConfigureAwait(false); throw; }
    }

    internal async Task<ToolUsageLease?> AcquireReviewedYtDlpAsync(string policy, YtDlpRuntimeVerifier verifier,
        CancellationToken token, string? requiredDigest = null, string? secondaryPolicy = null)
    {
        await Start().WaitAsync(token).ConfigureAwait(false);
        await toolAdmission.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var trust = await ReadRuntimeTrustAsync(token).ConfigureAwait(false);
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
                    !trust.Approved.Any(release => release.Version == installation.Version &&
                        string.Equals(release.Sha256, installation.Sha256, StringComparison.OrdinalIgnoreCase) &&
                        release.CompatiblePolicies.Contains(policy))) continue;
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
                        var evidence = await verifier.InspectAsync(probe, handle, token, policy, trust).ConfigureAwait(false);
                        if (secondaryPolicy is not null && !evidence.Allows(secondaryPolicy)) continue;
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

}
