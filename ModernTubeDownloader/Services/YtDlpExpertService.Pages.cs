using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed partial class YtDlpExpertService
{
    private static readonly string[] pageOptions =
    [
        "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes",
        "--no-cookies", "--no-cookies-from-browser", "--no-cache-dir", "--no-playlist", "--flat-playlist",
        "--playlist-end", "1", "--no-check-formats", "--socket-timeout", "10", "--retries", "0",
        "--extractor-retries", "0", "--encoding", "utf-8", "--color", "never", "--simulate", "--no-overwrites",
        "--no-progress", "--no-warnings", "--no-quiet", "--dump-pages", "--"
    ];

    internal static string PagePreview => "--ffmpeg-location <session> " + string.Join(' ', pageOptions) + " <URL>";

    internal static bool IsPageSource(string source)
    {
        if (!ExpertPageCapture.ValidUrl(source) || YtDlpMetadataService.IsPlaylistUrl(source)) return false;
        var uri = new Uri(source);
        if (uri.Query.Split('?', '&').Any(part =>
            Uri.UnescapeDataString(part).StartsWith("list=", StringComparison.OrdinalIgnoreCase))) return false;
        // Avoid obvious direct streams. The extractor still determines which requests a page requires.
        return Path.GetExtension(Uri.UnescapeDataString(uri.AbsolutePath)).ToLowerInvariant() is not
            (".m3u8" or ".mpd" or ".m3u" or ".mp4" or ".m4a" or ".m4v" or ".mov" or ".webm" or ".mkv" or
             ".mp3" or ".aac" or ".opus" or ".wav" or ".flac" or ".ogg" or ".ts" or ".m4s" or ".avi");
    }

    internal async Task<ExpertPageCapture> CapturePagesAsync(string source, string version, CancellationToken token)
    {
        if (!IsPageSource(source)) throw new ArgumentException("Expert.Source");
        using var timer = new CancellationTokenSource(TimeSpan.FromSeconds(45), clock ?? TimeProvider.System);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, timer.Token);
        var directory = Path.Combine(paths.RootDirectory, "expert-results", Guid.NewGuid().ToString("N"));
        PublicationFileIdentity? id = null;
        int? exit = null;
        try
        {
            var release = await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false);
            if (YtDlpReviewedReleases.Find(version, release.Architecture, release.Sha256) is null)
                return new(PageOutcome.Changed, null, []);
            using var disabled = Cache.EnterUtility();
            await using var lease = await tools.AcquireReviewedYtDlpAsync(YtDlpExpertPolicy.Id,
                new YtDlpRuntimeVerifier(processes), limit.Token, release.Sha256).ConfigureAwait(false);
            if (lease is null) return new(PageOutcome.Changed, null, []);
            using var parent = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(directory)!, true, "Expert.Failed");
            if (OrganizerPathSafety.CheckAncestors(directory) is not null) return new(PageOutcome.Unexpected, null, []);
            using var held = OrganizerPathSafety.HoldDirectory(directory, true, "Expert.Failed");
            id = FolderIdentity(directory);
            VerifyClientRelease(release, await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false));
            if (Directory.EnumerateFileSystemEntries(directory).Any()) return new(PageOutcome.Unexpected, null, []);
            // No callbacks, ordinary console, command history or diagnostic logger on these two pipes.
            var result = await (pageRunner ?? new AsyncProcessRunner(new NullAppLogger())).RunAsync(
                new(lease.ExecutablePath, ["--ffmpeg-location", directory, .. pageOptions, source])
                {
                    WorkingDirectory = directory, CaptureCharactersPerStream = ExpertPageCapture.StreamLimit,
                    StopOnCaptureLimit = true, EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" }
                }, limit.Token).ConfigureAwait(false);
            exit = result.ExitCode;
            limit.Token.ThrowIfCancellationRequested();
            VerifyClientRelease(release, await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false));
            if (Directory.EnumerateFileSystemEntries(directory).Any()) return new(PageOutcome.Unexpected, exit, []);
            return ExpertPageCapture.Read(result);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(PageOutcome.Timeout, exit, []); }
        catch (OperationCanceledException) { throw new OperationCanceledException(token); }
        catch (InvalidOperationException ex) when (ex.Message == "Expert.RuntimeUnavailable")
        { return new(PageOutcome.Changed, exit, []); }
        catch (Exception) { return new(PageOutcome.Failed, exit, []); }
        finally
        {
            if (id is not null)
            {
                try
                {
                    using var handle = ToolCleanupFile.Open(directory, true);
                    if (PublicationFileIdentity.Read(handle) == id && !Directory.EnumerateFileSystemEntries(directory).Any())
                        ToolCleanupFile.MarkForDeletion(handle);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
        }
    }

    private static PublicationFileIdentity FolderIdentity(string directory)
    {
        using var handle = ToolCleanupFile.Open(directory, true, false);
        return PublicationFileIdentity.Read(handle) ?? throw new IOException("Expert.ExportFailed");
    }

    internal PageDestination ReviewPageFolder(string path, IReadOnlyList<ExpertPage> selection)
    {
        if (selection.Count == 0) throw new InvalidOperationException("Expert.ExportFailed");
        var folder = ValidateExternalFolder(path);
        using var held = OrganizerPathSafety.HoldDirectory(folder, false, "Expert.ExportFailed");
        VerifyExternalFolderIdentity(folder);
        return new(folder, FolderIdentity(folder), selection.Select(page => (page,
            OrganizerPathSafety.CheckAncestors(Path.Combine(folder, page.FileName)) is not null)).ToArray());
    }

    internal sealed class PageDestination(string folder, PublicationFileIdentity id, (ExpertPage Page, bool Exists)[] planned)
    {
        internal string Description => folder + Environment.NewLine + string.Join(", ", planned.Select(p => p.Page.FileName));

        internal IReadOnlyList<(string Name, bool Created)> Save(CancellationToken token)
        {
            var outcomes = new List<(string, bool)>();
            foreach (var (page, exists) in planned)
            {
                var created = false;
                try
                {
                    if (!exists && !token.IsCancellationRequested)
                    {
                        using var held = OrganizerPathSafety.HoldDirectory(folder, false, "Expert.ExportFailed");
                        var target = Path.Combine(folder, page.FileName);
                        if (FolderIdentity(folder) == id && OrganizerPathSafety.CheckAncestors(target) is null)
                            created = PublishPayload(folder, target, page.Bytes, token);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
                { /* Report only the neutral name. A collision never replaces an existing version. */ }
                outcomes.Add((page.FileName, created));
            }
            return outcomes;
        }

    }

    private void VerifyExternalFolderIdentity(string folder)
    {
        // Compare identities as well as spelling to reject short-path aliases of the application profile.
        if (OrganizerPathSafety.CheckAncestors(paths.RootDirectory, directoriesOnly: true) is null) return;
        var profile = FolderIdentity(paths.RootDirectory);
        for (var current = new DirectoryInfo(folder); current.Parent is not null; current = current.Parent)
            if (FolderIdentity(current.FullName) == profile) throw new InvalidOperationException("Expert.ManagedFolder");
    }

    // The caller holds the approved directory through rename. No unverified data is visible at
    // the chosen name, and a failure can only remove the file created through this handle.
    private static bool PublishPayload(string folder, string target, ReadOnlySpan<byte> bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stage = Path.Combine(folder, $".mtd-{Guid.NewGuid():N}.partial");
        using var stream = ToolCleanupFile.CreateExclusive(stage);
        var handle = stream.SafeFileHandle;
        var identity = PublicationFileIdentity.Read(handle);
        var published = false;
        try
        {
            if (identity is null || !ToolCleanupFile.HasSingleLink(handle)) return false;
            stream.Write(bytes);
            stream.Flush(true);
            stream.Position = 0;
            var copy = new byte[bytes.Length];
            stream.ReadExactly(copy);
            if (stream.ReadByte() != -1 || !bytes.SequenceEqual(copy) ||
                PublicationFileIdentity.Read(handle) != identity || !ToolCleanupFile.HasSingleLink(handle)) return false;
            token.ThrowIfCancellationRequested();
            published = PublicationFileIdentity.TryRename(handle, target);
            return published;
        }
        finally
        {
            if (!published && PublicationFileIdentity.Read(handle) == identity &&
                ToolCleanupFile.HasSingleLink(handle)) ToolCleanupFile.MarkForDeletion(handle);
        }
    }
}
