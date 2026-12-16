using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed record ExpertMkvPlan(string Source, string Destination, bool Embed, string? Json,
    string Streams, string Chapters, int AttachmentCount);

internal sealed partial class YtDlpExpertService
{
    internal const string MkvAttachmentName = "mtd-metadata.json";
    internal const string MkvAttachmentMime = "application/json";
    private const int MkvCaptureLimit = 1024 * 1024;
    private static readonly AtomicJsonFile.PathGateRegistry mkvOutputGates = new();

    internal async Task<ExpertMkvPlan> PrepareMkvAsync(string sourceFile, string folder, bool embed,
        string? inputJson, CancellationToken token)
    {
        var source = OrganizerPathSafety.LocalPath(sourceFile);
        if (!Path.GetExtension(source).Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Mkv.Container");
        var attributes = OrganizerPathSafety.CheckAncestors(source);
        if (attributes is null || (attributes.Value & FileAttributes.Directory) != 0)
            throw new InvalidDataException("Mkv.Container");
        var directory = ValidateExternalFolder(folder);
        var output = Path.Combine(directory, Path.GetFileNameWithoutExtension(source) + (embed ? ".metadata.mkv" : ".copy.mkv"));
        OrganizerPathSafety.LocalPath(output);
        if (OrganizerPathSafety.CheckAncestors(output) is not null) throw new IOException("OutputOptions.OutputCollision");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        await using var ffmpeg = await tools.AcquireAsync(ExternalToolKind.Ffmpeg, limit.Token).ConfigureAwait(false);
        using var probe = await ProbeMkvAsync(ffmpeg.FfprobePath ?? throw new InvalidOperationException("Mkv.Tools"),
            source, limit.Token).ConfigureAwait(false);
        var parsed = DescribeMkv(probe.RootElement, embed);
        string? json = null;
        if (embed)
        {
            if (inputJson is { Length: > 0 } selectedJson)
            {
                var jsonPath = OrganizerPathSafety.LocalPath(selectedJson);
                if (!Path.GetExtension(jsonPath).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                    OrganizerPathSafety.CheckAncestors(jsonPath) is not { } flags || (flags & FileAttributes.Directory) != 0)
                    throw new InvalidDataException("Mkv.Json");
                await using var input = new FileStream(jsonPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
                if (input.Length is < 2 or > 2 * LocalVideoComments.MaximumBytes) throw new InvalidDataException("Mkv.Json");
                var bytes = new byte[(int)input.Length];
                await input.ReadExactlyAsync(bytes, limit.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 48, AllowDuplicateProperties = false });
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Mkv.Json");
                json = SanitizeMkvMetadata(document.RootElement);
            }
            else
            {
                var format = probe.RootElement.GetProperty("format");
                var tags = format.TryGetProperty("tags", out var value) ? value : default;
                var duration = double.TryParse(String(format, "duration"), CultureInfo.InvariantCulture, out var seconds) ? (double?)seconds : null;
                json = DownloadOutputArtifacts.PublicJson(new DownloadQueueItem
                {
                    Title = String(tags, "title") ?? String(tags, "TITLE") ?? "",
                    Channel = String(tags, "artist") ?? String(tags, "ARTIST") ?? "",
                    DurationSeconds = duration
                }, null);
            }
        }
        return new(source, output, embed, json, parsed.Streams, parsed.Chapters, parsed.Attachments);
    }

    internal async Task<string> RunMkvAsync(ExpertMkvPlan plan, CancellationToken token)
    {
        var destination = OrganizerPathSafety.LocalPath(plan.Destination);
        var source = OrganizerPathSafety.LocalPath(plan.Source);
        var folder = ValidateExternalFolder(Path.GetDirectoryName(destination)!);
        var expectedName = Path.GetFileNameWithoutExtension(source) + (plan.Embed ? ".metadata.mkv" : ".copy.mkv");
        if (!Path.GetExtension(source).Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
            !OrganizerPathSafety.Comparer.Equals(destination, Path.Combine(folder, expectedName)))
            throw new InvalidDataException("Mkv.Container");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        var cancellation = limit.Token;
        using var outputGate = await mkvOutputGates.AcquireAsync(destination, cancellation).ConfigureAwait(false);
        using var outputDirectory = OrganizerPathSafety.HoldDirectory(folder, false, "OutputOptions.UnsafePath");
        if (OrganizerPathSafety.CheckAncestors(destination) is not null) throw new IOException("OutputOptions.OutputCollision");
        using var sourceDirectory = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(source)!, false, "OutputOptions.UnsafePath");
        OrganizerPathSafety.CheckAncestors(source);
        await using var sourceHandle = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
        var workspace = Path.Combine(paths.RootDirectory, "expert-results", Guid.NewGuid().ToString("N"));
        using var session = OrganizerPathSafety.HoldDirectory(workspace, true, "OutputOptions.UnsafePath");
        await using var ffmpeg = await tools.AcquireAsync(ExternalToolKind.Ffmpeg, cancellation).ConfigureAwait(false);
        var ffprobe = ffmpeg.FfprobePath ?? throw new InvalidOperationException("Mkv.Tools");
        using var inputProbe = await ProbeMkvAsync(ffprobe, source, cancellation).ConfigureAwait(false);
        var input = DescribeMkv(inputProbe.RootElement, plan.Embed);
        if (input.Streams != plan.Streams || input.Chapters != plan.Chapters || input.Attachments != plan.AttachmentCount)
            throw new InvalidDataException("Mkv.Changed");

        var prepared = source;
        if (plan.Embed)
        {
            using var approved = JsonDocument.Parse(plan.Json ?? throw new InvalidDataException("Mkv.Json"));
            var bytes = Encoding.UTF8.GetBytes(SanitizeMkvMetadata(approved.RootElement));
            var payload = Path.Combine(workspace, "payload.json");
            await File.WriteAllBytesAsync(payload, bytes, cancellation).ConfigureAwait(false);
            prepared = Path.Combine(workspace, "prepared.mkv");
            var attachmentIndex = input.Attachments.ToString(CultureInfo.InvariantCulture);
            await RunMkvToolAsync(ffmpeg.ExecutablePath,
                ["-v", "error", "-nostdin", "-n", "-protocol_whitelist", "file", "-f", "matroska", "-i", source,
                 "-map", "0", "-map_metadata", "0", "-map_chapters", "0", "-c", "copy", "-attach", payload,
                 $"-metadata:s:t:{attachmentIndex}", "filename=" + MkvAttachmentName,
                 $"-metadata:s:t:{attachmentIndex}", "mimetype=" + MkvAttachmentMime, prepared], cancellation).ConfigureAwait(false);
            using var resultProbe = await ProbeMkvAsync(ffprobe, prepared, cancellation).ConfigureAwait(false);
            var result = DescribeMkv(resultProbe.RootElement, rejectMtd: false, omitMtd: true);
            if (input.Streams != result.Streams || input.Chapters != result.Chapters || input.Attachments != result.Attachments)
                throw new InvalidDataException("Mkv.Verification");
            var attachments = resultProbe.RootElement.GetProperty("streams").EnumerateArray().Where(IsMtdAttachment).ToArray();
            if (attachments.Length != 1 || Tags(attachments[0], "mimetype") != MkvAttachmentMime ||
                attachments[0].GetProperty("extradata_size").GetInt32() != bytes.Length)
                throw new InvalidDataException("Mkv.Verification");
            var extracted = Path.Combine(workspace, "verified-attachment.json");
            await RunMkvToolAsync(ffmpeg.ExecutablePath,
                ["-v", "error", "-nostdin", "-n", "-dump_attachment:t:" + attachmentIndex, extracted,
                 "-protocol_whitelist", "file", "-i", prepared, "-map", "0:v:0?", "-map", "0:a:0?", "-t", "0", "-f", "null", "-"],
                cancellation).ConfigureAwait(false);
            if (new FileInfo(extracted).Length != bytes.Length ||
                !SHA256.HashData(await File.ReadAllBytesAsync(extracted, cancellation).ConfigureAwait(false)).AsSpan().SequenceEqual(SHA256.HashData(bytes)))
                throw new InvalidDataException("Mkv.Verification");
        }
        var stage = Path.Combine(folder, $".mtd-{Guid.NewGuid():N}.partial");
        var ownsStage = false;
        try
        {
            await using (var inputFile = new FileStream(prepared, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                ownsStage = true;
                await inputFile.CopyToAsync(output, cancellation).ConfigureAwait(false);
                output.Flush(true);
            }
            var preparedLength = new FileInfo(prepared).Length;
            if (preparedLength <= 0 || new FileInfo(stage).Length != preparedLength) throw new InvalidDataException("Mkv.Verification");
            cancellation.ThrowIfCancellationRequested();
            File.Move(stage, destination, overwrite: false);
            ownsStage = false;
            if (plan.Embed)
                foreach (var name in new[] { "prepared.mkv", "payload.json", "verified-attachment.json" })
                    try { File.Delete(Path.Combine(workspace, name)); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return destination;
        }
        finally { if (ownsStage) File.Delete(stage); }
    }

    private async Task<JsonDocument> ProbeMkvAsync(string executable, string file, CancellationToken token)
    {
        var result = await RunMkvToolAsync(executable,
            ["-v", "error", "-protocol_whitelist", "file", "-show_format", "-show_streams", "-show_chapters", "-show_data_hash", "sha256", "-of", "json", file],
            token).ConfigureAwait(false);
        return JsonDocument.Parse(result.StandardOutputText, new JsonDocumentOptions { MaxDepth = 32 });
    }

    private async Task<ProcessRunResult> RunMkvToolAsync(string executable, IReadOnlyList<string> args, CancellationToken token)
    {
        var result = await processes.RunAsync(new ProcessRunRequest(executable, args)
            { CaptureCharactersPerStream = MkvCaptureLimit, StopOnCaptureLimit = true }, token).ConfigureAwait(false);
        return result.IsSuccess && !result.OutputTruncated ? result : throw new InvalidDataException("Mkv.ToolFailed");
    }

    private static (string Streams, string Chapters, int Attachments) DescribeMkv(JsonElement root, bool rejectMtd, bool omitMtd = false)
    {
        if (!root.TryGetProperty("format", out var format) || String(format, "format_name") != "matroska,webm" ||
            !root.TryGetProperty("streams", out var streams) || streams.GetArrayLength() is < 1 or > 64 ||
            !streams.EnumerateArray().Any(stream => String(stream, "codec_type") is "video" or "audio"))
            throw new InvalidDataException("Mkv.Container");
        if (rejectMtd && streams.EnumerateArray().Any(IsMtdAttachment)) throw new IOException("Mkv.AttachmentCollision");
        var retained = streams.EnumerateArray().Where(stream => !omitMtd || !IsMtdAttachment(stream)).ToArray();
        return (JsonSerializer.Serialize(retained.Select(stream => new
        {
            Type = String(stream, "codec_type"), Codec = String(stream, "codec_name"),
            Hash = String(stream, "extradata_hash"), Language = Tags(stream, "language"), Title = Tags(stream, "title"),
            Name = Tags(stream, "filename"), Mime = Tags(stream, "mimetype"),
            Disposition = stream.TryGetProperty("disposition", out var disposition) ? disposition.GetRawText() : null
        })), root.TryGetProperty("chapters", out var chapters) ? chapters.GetRawText() : "[]",
            retained.Count(stream => String(stream, "codec_type") == "attachment"));
    }

    private static bool IsMtdAttachment(JsonElement stream) => String(stream, "codec_type") == "attachment" &&
        string.Equals(Tags(stream, "filename"), MkvAttachmentName, StringComparison.OrdinalIgnoreCase);
    private static string? Tags(JsonElement stream, string name) =>
        stream.TryGetProperty("tags", out var tags) ? String(tags, name) : null;
    private static string? String(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static double? Number(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
    private static string SanitizeMkvMetadata(JsonElement root) =>
        DownloadOutputArtifacts.PublicJson(new DownloadQueueItem
        {
            VideoId = String(root, "id") ?? "", Title = String(root, "title") ?? "",
            Channel = String(root, "channel") ?? "", DurationSeconds = Number(root, "duration"),
            SourceUrl = String(root, "webpage_url") ?? "", PlaylistTitle = String(root, "playlist_title"),
            PlaylistIndex = Number(root, "playlist_index") is >= 1 and <= 50000 and { } index && Math.Truncate(index) == index ? (int)index : null
        }, new VideoMetadata { Uploader = String(root, "uploader"), UploadDate = String(root, "upload_date") });
}
