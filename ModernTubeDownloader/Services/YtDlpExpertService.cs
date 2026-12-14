using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Services;

internal sealed class YtDlpExpertService(AppPaths paths, ToolManager tools)
{
    private readonly AsyncProcessRunner processes = new(new NullAppLogger());

    internal static YtDlpExpertPlan Prepare(string command)
    {
        if (command.Length > 8192) throw new ArgumentException("Expert.Invalid");
        return YtDlpExpertPolicy.Resolve(CommandLineArgumentTokenizer.Tokenize(command));
    }

    internal async Task<ExpertUtilityResult> RunAsync(string command, string version, string? approvedFolder,
        CancellationToken token)
    {
        var plan = Prepare(command);
        var release = YtDlpReviewedReleases.Windows.SingleOrDefault(item => item.Version == version && !item.Withdrawn &&
            item.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id)) ??
            throw new InvalidOperationException("Expert.RuntimeUnavailable");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        string? workspace = null;
        try
        {
            await using var lease = await tools.AcquireReviewedYtDlpAsync(YtDlpExpertPolicy.Id,
                new YtDlpRuntimeVerifier(processes), limit.Token, release.Sha256).ConfigureAwait(false) ??
                throw new InvalidOperationException("Expert.RuntimeUnavailable");
            var root = approvedFolder is null ? Path.Combine(paths.RootDirectory, "expert-cli") : ValidateExternalFolder(approvedFolder);
            OrganizerPathSafety.CheckAncestors(root, directoriesOnly: true);
            workspace = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
            OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true);
            // Metadata-only commands do not need FFmpeg. Prevent discovery of a global executable
            // by giving yt-dlp the verified, initially empty session directory.
            var result = await processes.RunAsync(new ProcessRunRequest(lease.ExecutablePath,
                ["--ffmpeg-location", workspace, .. plan.Arguments])
            {
                WorkingDirectory = workspace,
                CaptureCharactersPerStream = 512 * 1024
            }, limit.Token).ConfigureAwait(false);
            var written = Directory.EnumerateFileSystemEntries(workspace).Take(32).Select(Path.GetFileName).OfType<string>().ToArray();
            return new(release.Version, result, written);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Expert.Timeout");
        }
        finally
        {
            // Only our own empty session directory is removable. Preserve unexpected files.
            try
            {
                if (workspace is not null && OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true) is not null &&
                    !Directory.EnumerateFileSystemEntries(workspace).Any()) Directory.Delete(workspace);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal async Task ExportAsync(string destination, ExpertUtilityResult result, CancellationToken token)
    {
        var path = OrganizerPathSafety.LocalPath(destination);
        ValidateExternalFolder(Path.GetDirectoryName(path)!);
        OrganizerPathSafety.CheckAncestors(path);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true);
        await using var writer = new StreamWriter(output);
        await writer.WriteAsync($"yt-dlp {result.Version} · exit {result.Process.ExitCode}\n\nstdout\n{result.Process.StandardOutputText}\n\nstderr\n{result.Process.StandardErrorText}".AsMemory(), token)
            .ConfigureAwait(false);
    }

    private string ValidateExternalFolder(string requested)
    {
        var folder = OrganizerPathSafety.DirectoryPath(requested, mustExist: true, allowRoot: true);
        if (OrganizerPathSafety.Comparer.Equals(folder, paths.RootDirectory) || OrganizerPathSafety.IsWithin(folder, paths.RootDirectory))
            throw new InvalidOperationException("Expert.ManagedFolder");
        return folder;
    }
}

internal sealed record ExpertUtilityResult(string Version, ProcessRunResult Process, IReadOnlyList<string> Files);
