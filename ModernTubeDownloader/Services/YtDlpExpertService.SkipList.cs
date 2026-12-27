using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record ExpertSkipEntry(string Line, string Title);

internal sealed partial class YtDlpExpertService
{
    internal ExpertSkipList CreateSkipList(string version) => new(paths.RootDirectory,
        (request, token) => SimulateArchiveAsync(version, request, token), ValidateExternalFolder);

    private async Task<ProcessRunResult> SimulateArchiveAsync(string version, ProcessRunRequest request, CancellationToken token)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45), clock ?? TimeProvider.System);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        try
        {
            var release = await SelectReleaseAsync(version, limit.Token).ConfigureAwait(false);
            using var disabled = Cache.EnterUtility();
            await using var lease = await tools.AcquireReviewedYtDlpAsync(YtDlpExpertPolicy.Id,
                new YtDlpRuntimeVerifier(processes), limit.Token, release.Sha256).ConfigureAwait(false) ??
                throw new InvalidOperationException("Expert.RuntimeUnavailable");
            var result = await (skipListRunner ?? processes).RunAsync(request with { FileName = lease.ExecutablePath },
                limit.Token).ConfigureAwait(false);
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Expert.Timeout");
        }
    }
}

// One window owns the accepted values. No mutable path or user-supplied record crosses the export boundary.
internal sealed class ExpertSkipList(string profile, Func<ProcessRunRequest, CancellationToken, Task<ProcessRunResult>> run,
    Func<string, string> validateFolder)
{
    internal const int Maximum = 20;
    internal const string Report = "mtd-skip.txt";
    private const string Invalid = "SkipList.Invalid";
    private int busy;
    internal ImmutableArray<ExpertSkipEntry> Entries { get; private set; } = [];

    internal static string? VideoId(string source)
    {
        var url = source.Trim();
        return url.Length is >= 11 and <= 256 && LocalVodSearch.IsYoutubeUrl(url, url[^11..]) ? url[^11..] : null;
    }

    private static string[] Arguments(string id)
    {
        var args = YtDlpExpertService.Prepare("--no-check-formats -- " + LocalVodSearch.YoutubeUrl(id)).Arguments;
        if (!args.Contains("--simulate") || !args.Contains("--no-playlist")) throw new InvalidOperationException(Invalid);
        return [.. args.Take(args.Count - 2), "--use-extractors", "youtube", "--no-ignore-errors",
            "--no-ignore-no-formats-error", "--no-write-comments", "--download-archive", Report,
            "--force-write-archive", "--print", "%(.{id,extractor_key,webpage_url,availability,live_status,is_live,_type,title,format_id})j",
            "--print", "%(formats.:.format_id)j", "--", args[^1]];
    }

    internal static string Preview => "--ffmpeg-location <session> " +
        string.Join(' ', Arguments("00000000000").SkipLast(1)) + " <URL>";

    internal async Task<bool> AddAsync(string source, CancellationToken token)
    {
        Enter();
        try
        {
            token.ThrowIfCancellationRequested();
            if (Entries.Length >= Maximum) throw new InvalidOperationException("SkipList.Full");
            var id = VideoId(source) ?? throw new ArgumentException(Invalid);
            var entry = await Task.Run(() => ProbeAsync(id, token), token);
            // Return to the initiating context before committing. Editing the input cancels even a queued result.
            token.ThrowIfCancellationRequested();
            if (Entries.Any(item => item.Line == entry.Line)) return false;
            Entries = Entries.Add(entry);
            return true;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private void Enter()
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException("ExpertCache.Busy");
    }

    private async Task<ExpertSkipEntry> ProbeAsync(string id, CancellationToken token)
    {
        var workspace = Path.Combine(profile, "expert-results", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(workspace, Report);
        using var parent = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(workspace)!, true, Invalid);
        if (OrganizerPathSafety.CheckAncestors(workspace) is not null) throw new IOException(Invalid);
        PublicationFileIdentity? folderId = null;
        try
        {
            using var folder = OrganizerPathSafety.HoldDirectory(workspace, true, Invalid);
            using (var directory = ToolCleanupFile.Open(workspace, true, false))
                folderId = PublicationFileIdentity.Read(directory) ?? throw new IOException(Invalid);
            PublicationFileIdentity? identity = null;
            try
            {
                ProcessRunResult result;
                // Pin the new file through the native append. Deny rename/delete while allowing yt-dlp to lock it.
                using (var reservation = File.OpenHandle(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    identity = PublicationFileIdentity.Read(reservation) ?? throw new IOException(Invalid);
                    DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ExpertArchivePreparing);
                    result = await run(new("", ["--ffmpeg-location", workspace, .. Arguments(id)])
                    {
                        WorkingDirectory = workspace, CaptureCharactersPerStream = 512 * 1024, StopOnCaptureLimit = true,
                        EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" }
                    }, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                if (!result.IsSuccess || result.OutputTruncated) throw new InvalidDataException("SkipList.Failed");
                var title = ReadMetadata(result.StandardOutputText, id);
                using var input = OpenOwned(file, identity);
                var data = ReadBounded(input);
                var end = data.AsSpan().EndsWith("\r\n"u8) ? 2 : data[^1] == '\n' ? 1 : 0;
                if (end == 0 || !data.AsSpan(0, data.Length - end).SequenceEqual(Encoding.UTF8.GetBytes("youtube " + id)))
                    throw new InvalidDataException(Invalid);
                var line = Encoding.UTF8.GetString(data, 0, data.Length - end);
                ToolCleanupFile.MarkForDeletion(input.SafeFileHandle);
                identity = null;
                return new(line, title);
            }
            finally
            {
                if (identity is not null) RemoveOwned(file, identity);
            }
        }
        finally
        {
            if (folderId is not null)
            {
                try
                {
                    using var directory = ToolCleanupFile.Open(workspace, true);
                    if (PublicationFileIdentity.Read(directory) == folderId && !Directory.EnumerateFileSystemEntries(workspace).Any())
                        ToolCleanupFile.MarkForDeletion(directory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
    }

    private static string ReadMetadata(string output, string id)
    {
        using var reader = new StringReader(output);
        if (reader.ReadLine() is not { } fields || reader.ReadLine() is not { } ids || reader.ReadLine() is not null)
            throw new InvalidDataException(Invalid);
        try
        {
            using var doc = JsonDocument.Parse(fields, new() { AllowDuplicateProperties = false });
            var video = doc.RootElement.Deserialize<VideoMetadata>();
            var formats = JsonSerializer.Deserialize<string[]>(ids);
            if (video is null || !LocalVideoComments.IsPublicVideo(video, id) || video.IsLive != false ||
                video.LiveStatus is not ("not_live" or "was_live") || !doc.RootElement.TryGetProperty("format_id", out var selected) ||
                selected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(selected.GetString()) ||
                formats is null || !selected.GetString()!.Split('+').All(part => part.Length > 0 && formats.Contains(part, StringComparer.Ordinal)))
                throw new InvalidDataException(Invalid);
            return new string((video.Title ?? "").Where(ch => !char.IsControl(ch)).Take(160).ToArray());
        }
        catch (JsonException ex) { throw new InvalidDataException(Invalid, ex); }
    }

    internal async Task ExportAsync(string destination, IReadOnlySet<int> selected, CancellationToken token)
    {
        Enter();
        try
        {
            var picked = Entries.Where((_, index) => selected.Contains(index)).Select(entry => entry.Line).ToArray();
            if (picked.Length == 0 || picked.Length != selected.Count) throw new ArgumentException(Invalid);
            var bytes = Encoding.UTF8.GetBytes(string.Join("\r\n", picked) + "\r\n");
            await Task.Run(() => Publish(destination, bytes, token), token).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private void Publish(string destination, byte[] bytes, CancellationToken token)
    {
        var path = OrganizerPathSafety.LocalPath(destination);
        if (!string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase)) throw new IOException(Invalid);
        var folder = validateFolder(Path.GetDirectoryName(path)!);
        using var lease = OrganizerPathSafety.HoldDirectory(folder, false, Invalid);
        if (OrganizerPathSafety.CheckAncestors(path) is not null) throw new IOException("OutputOptions.OutputCollision");
        var stage = Path.Combine(folder, $".mtd-{Guid.NewGuid():N}.partial");
        PublicationFileIdentity? identity = null;
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                identity = PublicationFileIdentity.Read(output.SafeFileHandle) ?? throw new IOException(Invalid);
                output.Write(bytes);
                output.Flush(true);
            }
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.ExpertArchivePublishing);
            using var input = OpenOwned(stage, identity);
            // Never remove a stage whose bytes no longer belong to this operation.
            identity = null;
            if (!ReadBounded(input).AsSpan().SequenceEqual(bytes)) throw new InvalidDataException(Invalid);
            try
            {
                token.ThrowIfCancellationRequested();
                if (!PublicationFileIdentity.TryRename(input.SafeFileHandle, path))
                    throw new IOException(File.Exists(path) ? "OutputOptions.OutputCollision" : "Expert.ExportFailed");
            }
            catch { ToolCleanupFile.MarkForDeletion(input.SafeFileHandle); throw; }
        }
        finally
        {
            if (identity is not null) RemoveOwned(stage, identity);
        }
    }

    private static byte[] ReadBounded(FileStream input)
    {
        if (input.Length is < 1 or > 4096) throw new InvalidDataException(Invalid);
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException(Invalid);
        return bytes;
    }

    private static FileStream OpenOwned(string path, PublicationFileIdentity expected)
    {
        var handle = ToolCleanupFile.Open(path, directory: false, deleteAccess: true, FileShare.None);
        try
        {
            if (PublicationFileIdentity.Read(handle) != expected || !ToolCleanupFile.HasSingleLink(handle))
                throw new InvalidDataException(Invalid);
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    private static void RemoveOwned(string path, PublicationFileIdentity identity)
    {
        try
        {
            using var input = OpenOwned(path, identity);
            ToolCleanupFile.MarkForDeletion(input.SafeFileHandle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }
}
