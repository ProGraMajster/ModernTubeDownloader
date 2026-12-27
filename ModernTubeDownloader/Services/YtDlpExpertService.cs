using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Utilities;
using System.Text;

namespace ModernTubeDownloader.Services;

internal sealed partial class YtDlpExpertService(AppPaths paths, ToolManager tools, IQueueStorageProbe? shortcutStorage = null,
    TimeProvider? clock = null, IProcessRunner? skipListRunner = null, IProcessRunner? utilityRunner = null,
    IAppLogger? probeLogger = null, IProcessRunner? pageRunner = null)
{
    private readonly AsyncProcessRunner processes = new(probeLogger ?? new NullAppLogger());
    internal ExpertCache Cache { get; } = new(paths);

    internal static YtDlpExpertPlan Prepare(string command, string? version = null, bool previewOnly = false,
        YtDlpClientCatalog? clients = null)
    {
        if (command.Length > 8192) throw new ArgumentException("Expert.Invalid");
        return YtDlpExpertPolicy.Resolve(CommandLineArgumentTokenizer.Tokenize(command), version, previewOnly: previewOnly, clients: clients);
    }

    internal async Task<ExpertUtilityResult> RunAsync(string command, string version, string? approvedFolder,
        CancellationToken token, bool enableDeno = false, bool enableCache = false, YtDlpClientCatalog? clients = null) =>
        await RunVerifiedAsync(Prepare(command, version, clients: clients), version, approvedFolder, enableDeno, enableCache, token)
            .ConfigureAwait(false);

    internal async Task<ExpertUtilityResult> RunAsync(YtDlpExpertConfiguration config, string version, string? approvedFolder,
        CancellationToken token, bool enableDeno = false, bool enableCache = false)
    {
        await config.VerifyAsync(token).ConfigureAwait(false);
        return await RunVerifiedAsync(config.Command, version, approvedFolder, enableDeno, enableCache, token, config).ConfigureAwait(false);
    }

    internal async Task<string[]> VersionsAsync(CancellationToken token) =>
        (await tools.ReadRuntimeTrustAsync(token).ConfigureAwait(false)).Approved
        .Where(item => !item.Withdrawn && item.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id))
        .Select(item => item.Version).Distinct().OrderDescending(StringComparer.Ordinal).ToArray();

    private async Task<YtDlpReviewedRelease> SelectReleaseAsync(string version, CancellationToken token)
    {
        var releases = (await tools.ReadRuntimeTrustAsync(token).ConfigureAwait(false)).Approved
            .Where(item => item.Version == version && !item.Withdrawn && item.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id)).ToArray();
        return releases.SingleOrDefault() ?? throw new InvalidOperationException("Expert.RuntimeUnavailable");
    }

    internal async Task<ExpertCacheScope> CacheScopeAsync(string version, CancellationToken token)
    {
        var release = await SelectReleaseAsync(version, token).ConfigureAwait(false);
        return new(release.Version, release.Sha256.ToLowerInvariant());
    }

    private async Task<ExpertUtilityResult> RunVerifiedAsync(YtDlpExpertPlan plan, string version, string? approvedFolder,
        bool enableDeno, bool enableCache, CancellationToken token, YtDlpExpertConfiguration? config = null)
    {
        var release = await SelectReleaseAsync(version, token).ConfigureAwait(false);
        plan.VerifyClientEnvironment(enableCache, enableDeno);
        if (plan.Client is { } client)
        {
            VerifyClientRelease(client.Release, release);
            plan.VerifyRestrictions(plan.Arguments);
        }
        if (!plan.Restrictions.IsEmpty && YtDlpReviewedReleases.Find(version, release.Architecture, release.Sha256) is null)
            throw new InvalidOperationException("Expert.RuntimeUnavailable");
        if (plan.Presets is { } reviewed && (reviewed.Release.Version != version ||
            !StringComparer.OrdinalIgnoreCase.Equals(reviewed.Release.Sha256, release.Sha256)))
            throw new InvalidOperationException("Expert.RuntimeUnavailable");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45), clock ?? TimeProvider.System);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        string? workspace = null;
        try
        {
            var useCache = plan.UsesPrivateCache(enableCache);
            using var disabled = useCache ? null : Cache.EnterUtility();
            using var cached = useCache ? await Cache.BeginUseAsync(new(release.Version, release.Sha256.ToLowerInvariant()), limit.Token)
                .ConfigureAwait(false) : null;
            await using var lease = await tools.AcquireReviewedYtDlpAsync(YtDlpExpertPolicy.Id,
                new YtDlpRuntimeVerifier(processes), limit.Token, release.Sha256).ConfigureAwait(false) ??
                throw new InvalidOperationException("Expert.RuntimeUnavailable");
            await using var deno = plan.UsesDeno(enableDeno)
                ? await tools.AcquireOwnedDenoAsync(limit.Token).ConfigureAwait(false) : null;
            var root = plan.WritesReport || deno is not null ? Path.Combine(paths.RootDirectory, "expert-results") :
                approvedFolder is null ? Path.Combine(paths.RootDirectory, "expert-cli") : ValidateExternalFolder(approvedFolder);
            OrganizerPathSafety.CheckAncestors(root, directoriesOnly: true);
            workspace = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
            OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true);
            // Metadata-only commands do not need FFmpeg. Prevent discovery of a global executable
            // by giving yt-dlp the verified, initially empty session directory.
            var arguments = plan.Arguments.ToList();
            cached?.Configure(arguments);
            if (deno is not null) arguments.InsertRange(arguments.Count - 2, ["--js-runtimes", $"deno:{deno.ExecutablePath}"]);
            if (config is not null) await config.VerifyAsync(limit.Token).ConfigureAwait(false);
            if (plan.Client is not null)
                VerifyClientRelease(release, await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false));
            plan.VerifyRestrictions(arguments);
            var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = "" };
            if (deno is not null)
            {
                environment["DENO_DIR"] = Path.Combine(workspace, "deno-cache");
                environment["DENO_NO_UPDATE_CHECK"] = "1";
            }
            var result = await (utilityRunner ?? processes).RunAsync(new ProcessRunRequest(lease.ExecutablePath,
                ["--ffmpeg-location", workspace, .. arguments])
            {
                WorkingDirectory = workspace,
                CaptureCharactersPerStream = 512 * 1024,
                EnvironmentOverrides = environment
            }, limit.Token).ConfigureAwait(false);
            limit.Token.ThrowIfCancellationRequested();
            if (cached is not null)
            {
                if (result.IsSuccess && !result.OutputTruncated)
                {
                    cached.ObserveDiagnostics(result.StandardErrorText);
                    try { await cached.CommitAsync(limit.Token).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    { throw new IOException("ExpertCache.Unsafe"); }
                }
                result = result with { StandardOutput = FilterCacheTrace(result.StandardOutputText, cached.DirectoryPath),
                    StandardError = FilterCacheTrace(result.StandardErrorText, cached.DirectoryPath) };
            }
            var written = Directory.EnumerateFileSystemEntries(workspace).Take(32).Select(Path.GetFileName).OfType<string>().ToArray();
            var report = plan.WritesReport && result.IsSuccess
                ? await ReadReportAsync(Path.Combine(workspace, YtDlpExpertPolicy.ReportName), limit.Token).ConfigureAwait(false) : null;
            YtDlpClientCatalog? catalog = null;
            if (plan.ListsClients && result.IsSuccess && !result.OutputTruncated && written.Length == 0)
            {
                VerifyClientRelease(release, await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false));
                catalog = YtDlpClientCatalog.Read(release, result.StandardOutputText);
            }
            return new(release.Version, result, written, report) { ListsClients = plan.ListsClients, Clients = catalog };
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

    private static void VerifyClientRelease(YtDlpReviewedRelease expected, YtDlpReviewedRelease active)
    {
        if (expected.Version != active.Version || expected.Architecture != active.Architecture ||
            expected.Variant != active.Variant || !StringComparer.OrdinalIgnoreCase.Equals(expected.Sha256, active.Sha256))
            throw new InvalidOperationException("Expert.RuntimeUnavailable");
    }

    private static string[] FilterCacheTrace(string text, string directory) =>
        [.. text.TrimEnd('\r', '\n').Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => !line.StartsWith("[debug]", StringComparison.Ordinal) &&
            !line.Contains("Writing cache", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("Cache retrieval", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains(directory, StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("expert-cache-work", StringComparison.OrdinalIgnoreCase))];

    internal Task ExportAsync(string destination, ExpertUtilityResult result, CancellationToken token) =>
        Task.Run(() =>
        {
            var path = OrganizerPathSafety.LocalPath(destination);
            var folder = ValidateExternalFolder(Path.GetDirectoryName(path)!);
            using var held = OrganizerPathSafety.HoldDirectory(folder, false, "Expert.ExportFailed");
            VerifyExternalFolderIdentity(folder);
            if (OrganizerPathSafety.CheckAncestors(path) is not null) throw new IOException("Expert.ExportFailed");
            var log = $"yt-dlp {result.Version} · exit {result.Process.ExitCode}\n\nstdout\n{result.Process.StandardOutputText}\n\nstderr\n{result.Process.StandardErrorText}";
            if (result.Report is { } report) log += $"\n\n{YtDlpExpertPolicy.ReportName}\n{report}";
            if (!PublishPayload(folder, path, Encoding.UTF8.GetBytes(log), token)) throw new IOException("Expert.ExportFailed");
        }, token);

    private static async Task<string> ReadReportAsync(string path, CancellationToken token)
    {
        if (OrganizerPathSafety.CheckAncestors(path) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new InvalidDataException("Expert.ReportInvalid");
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        if (input.Length is < 1 or > 32768) throw new InvalidDataException("Expert.ReportInvalid");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Expert.ReportInvalid", error); }
    }

    private string ValidateExternalFolder(string requested)
    {
        var folder = OrganizerPathSafety.DirectoryPath(requested, mustExist: true, allowRoot: true);
        if (OrganizerPathSafety.Comparer.Equals(folder, paths.RootDirectory) || OrganizerPathSafety.IsWithin(folder, paths.RootDirectory))
            throw new InvalidOperationException("Expert.ManagedFolder");
        return folder;
    }
}

internal sealed record ExpertUtilityResult(string Version, ProcessRunResult Process, IReadOnlyList<string> Files, string? Report = null)
{
    internal bool ListsClients { get; init; }
    internal YtDlpClientCatalog? Clients { get; init; }
}
