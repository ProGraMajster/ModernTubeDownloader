using System.Security.Cryptography;
using ModernTubeDownloader.Core.YtDlp;

namespace ModernTubeDownloader.Services;

public sealed partial class ToolManager
{
    // Review must not invoke a tool, trigger discovery or fetch a release.
    internal async Task<YtDlpPresetPlan> ReviewPresetAsync(string name, CancellationToken token)
    {
        var tool = YtDlp;
        if (!tool.Installed || tool.ExecutablePath is not { } path)
            throw new ArgumentException("Expert.RuntimeUnavailable");
        await using var executable = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(executable, token).ConfigureAwait(false));
        var trust = await ReadRuntimeTrustAsync(token).ConfigureAwait(false);
        var build = trust.Approved.SingleOrDefault(r => r.Sha256.Equals(digest, StringComparison.OrdinalIgnoreCase));
        var plan = YtDlpBuiltInPresets.Single(build?.Version, name);
        if (plan.Release.Sha256 != digest || YtDlp != tool) throw new ArgumentException("Expert.RuntimeUnavailable");
        if (!Ffmpeg.Installed || !File.Exists(Ffmpeg.ExecutablePath) || !File.Exists(Ffmpeg.FfprobePath))
            throw new ArgumentException("YtDlp.Job.ComponentsUnavailable");
        return plan;
    }
}
