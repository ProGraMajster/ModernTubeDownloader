using System.Collections.Immutable;
using System.Text;
using System.Xml;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal enum ExpertShortcutFormat { Webloc, Desktop }
internal sealed record ExpertShortcutTarget(ExpertShortcutFormat Format, string Path, bool Occupied);
internal sealed record ExpertShortcutPlan(ExpertVideoPreview Video, string Folder, ImmutableArray<ExpertShortcutTarget> Targets);
internal sealed record ExpertShortcutResult(ExpertShortcutTarget Target, string? ErrorKey);

internal sealed partial class YtDlpExpertService
{
    private readonly IQueueStorageProbe shortcutSpace = shortcutStorage ?? new QueueStorageProbe();

    internal Task<ExpertShortcutPlan> ReviewShortcutsAsync(ExpertVideoPreview video, string directory,
        IReadOnlyCollection<ExpertShortcutFormat> formats, CancellationToken token) =>
        Task.Run(() =>
        {
            var folder = ValidateExternalFolder(directory);
            return new ExpertShortcutPlan(video, folder, ShortcutTargets(video, folder, formats));
        }, token);

    internal Task<IReadOnlyList<ExpertShortcutResult>> ExportShortcutsAsync(ExpertShortcutPlan plan,
        IReadOnlySet<ExpertShortcutFormat> pending, CancellationToken token) =>
        Task.Run<IReadOnlyList<ExpertShortcutResult>>(async () =>
        {
            var results = new List<ExpertShortcutResult>();
            foreach (var target in plan.Targets.Where(target => pending.Contains(target.Format)))
            {
                string? error = null;
                try { await PublishShortcutAsync(plan, target, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { error = "Expert.Cancelled"; }
                catch (UnauthorizedAccessException) { error = "ExpertVideo.WriteDenied"; }
                catch (IOException failure)
                {
                    error = failure.Message is "OutputOptions.OutputCollision" or "Storage.LowSpace" ? failure.Message :
                        failure.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 5 } ? "ExpertVideo.WriteDenied" :
                        (failure.HResult & 0xFFFF) is 80 or 183 ? "OutputOptions.OutputCollision" :
                        (failure.HResult & 0xFFFF) is 39 or 112 ? "Storage.DiskFull" : "ExpertVideo.WriteFailed";
                }
                results.Add(new(target, error));
            }
            return results;
        });

    private static ImmutableArray<ExpertShortcutTarget> ShortcutTargets(ExpertVideoPreview video, string folder,
        IReadOnlyCollection<ExpertShortcutFormat> formats)
    {
        var id = video.Fields.Id;
        if (video.SourceIssue is not null || !LocalVodSearch.IsYoutubeUrl(video.Fields.WebpageUrl, id))
            throw new InvalidDataException("ExpertVideo.Identity");
        if (formats.Count is < 1 or > 2 || formats.Any(format => !Enum.IsDefined(format)))
            throw new ArgumentException("ExpertVideo.Formats");

        var stem = video.Fields.Title is { } title ? Path.GetFileNameWithoutExtension(YtDlpOutputPolicy.Render(
            new("%(title)s.%(ext)s", SegmentLength: 72), new Dictionary<string, string?> { ["title"] = title }, "txt")) +
            $" [{id}]" : id!;
        return [.. formats.Distinct().Order().Select(format =>
        {
            var path = OrganizerPathSafety.LocalPath(Path.Combine(folder, stem + "." + format.ToString().ToLowerInvariant()));
            if (path.Length > 250) throw new IOException("OutputOptions.UnsafePath");
            return new ExpertShortcutTarget(format, path, ShortcutOccupied(path));
        })];
    }

    private static bool ShortcutOccupied(string path)
    {
        try { return OrganizerPathSafety.CheckAncestors(path) is not null; }
        catch (IOException error) when (error.Message == "Organizer.Error.Reparse") { return true; }
    }

    private async Task PublishShortcutAsync(ExpertShortcutPlan plan, ExpertShortcutTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var folder = ValidateExternalFolder(plan.Folder);
        using var output = OrganizerPathSafety.HoldDirectory(folder, false, "OutputOptions.UnsafePath");
        var current = ShortcutTargets(plan.Video, folder, [target.Format]).Single();
        if (!OrganizerPathSafety.Comparer.Equals(current.Path, target.Path)) throw new IOException("OutputOptions.UnsafePath");
        if (current.Occupied) throw new IOException("OutputOptions.OutputCollision");
        var url = LocalVodSearch.YoutubeUrl(plan.Video.Fields.Id!);
        var bytes = EncodeShortcut(target.Format, url, plan.Video.Fields.Title ?? plan.Video.Fields.Id!);
        var workspace = Path.Combine(paths.RootDirectory, "expert-results", Guid.NewGuid().ToString("N"));
        var payload = Path.Combine(workspace, "shortcut");
        var stage = Path.Combine(folder, $".mtd-{Guid.NewGuid():N}.partial");
        var ownsSession = false;
        var ownsPayload = false;
        var pendingStage = false;
        try
        {
            using var session = OrganizerPathSafety.HoldDirectory(workspace, true, "OutputOptions.UnsafePath");
            ownsSession = true;
            var reserved = shortcutSpace.VolumeKey(folder) == shortcutSpace.VolumeKey(workspace) ? bytes.Length * 2 : bytes.Length;
            if (shortcutSpace.AvailableBytes(folder) < reserved || shortcutSpace.AvailableBytes(workspace) < bytes.Length)
                throw new IOException("Storage.LowSpace");
            await using (var file = new FileStream(payload, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, true))
            {
                ownsPayload = true;
                await file.WriteAsync(bytes, token).ConfigureAwait(false);
                file.Position = 0;
                await using var targetFile = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, true);
                pendingStage = true;
                await file.CopyToAsync(targetFile, token).ConfigureAwait(false);
                targetFile.Flush(true);
                targetFile.Position = 0;
                var copied = new byte[bytes.Length];
                await targetFile.ReadExactlyAsync(copied, token).ConfigureAwait(false);
                if (!copied.AsSpan().SequenceEqual(bytes) || targetFile.ReadByte() != -1)
                    throw new IOException("ExpertVideo.WriteFailed");
            }
            token.ThrowIfCancellationRequested();
            File.Move(stage, current.Path, overwrite: false);
            pendingStage = false;
        }
        finally
        {
            if (pendingStage) TryRemoveShortcutFile(stage);
            if (ownsPayload) TryRemoveShortcutFile(payload);
            if (ownsSession)
            {
                try { Directory.Delete(workspace); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static void TryRemoveShortcutFile(string path)
    {
        try
        {
            if (OrganizerPathSafety.CheckAncestors(path) is { } flags && (flags & FileAttributes.Directory) == 0)
                File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static byte[] EncodeShortcut(ExpertShortcutFormat format, string url, string title)
    {
        if (format == ExpertShortcutFormat.Desktop)
        {
            var name = title.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
            return Encoding.UTF8.GetBytes($"[Desktop Entry]\nType=Link\nName={name}\nURL={url}\n");
        }

        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("plist");
            writer.WriteAttributeString("version", "1.0");
            writer.WriteStartElement("dict");
            writer.WriteElementString("key", "URL");
            writer.WriteElementString("string", url);
            writer.WriteEndDocument();
        }
        return output.ToArray();
    }
}
