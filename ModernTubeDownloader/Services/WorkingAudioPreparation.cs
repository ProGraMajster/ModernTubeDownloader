using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed class WorkingAudioPreparation(AppPaths paths, FfmpegService ffmpeg, QueueStorageSafety? storage)
{
    internal sealed record FileReceipt(Guid Generation, long Bytes, string Sha256, DownloadArtifactMediaProbe Probe);
    internal sealed record Receipt(Guid JobId, Guid SessionId, string SettingsHash, string Session, FileReceipt? Source = null,
        string? AudioPackets = null, FileReceipt? Output = null, DownloadArchiveIdentity? ArchiveIdentity = null, int Version = 1);
    internal sealed record Prepared(string AudioPath, string AudioSha256, ArtifactInput Original);

    internal async Task<Receipt> ReadAsync(DownloadQueueItem item, string session, CancellationToken token)
    {
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new { item.VideoId, item.SourceUrl, item.YtDlpOptionSnapshot }, JsonDefaults.Options))));
        var path = ReceiptPath(item.Id, item.JobSessionId);
        OrganizerPathSafety.CheckAncestors(path);
        var saved = await AtomicJsonFile.ReadAsync<Receipt>(path, token).ConfigureAwait(false);
        if (saved is null) return new(item.Id, item.JobSessionId, fingerprint, session);
        if (saved.Version != 1 || saved.JobId != item.Id || saved.SessionId != item.JobSessionId ||
            saved.SettingsHash != fingerprint ||
            Path.GetFileName(OrganizerPathSafety.LocalPath(saved.Session)) != item.JobSessionId.ToString("N") ||
            Path.GetFileName(Path.GetDirectoryName(saved.Session)) != "sessions" ||
            saved.Source is not { } source || !Valid(source) || string.IsNullOrWhiteSpace(saved.AudioPackets) ||
            saved.Output is { } output && !Valid(output) ||
            saved.ArchiveIdentity is { } identity && YtDlpArchivePolicy.Identify(identity.Provider, identity.MediaId) != identity)
            throw new InvalidDataException("MediaOptions.WorkingAudioChanged");
        return saved;
    }

    internal async Task<Prepared> PrepareAsync(Receipt record, string attempt, YtDlpWorkingAudioMode mode, DownloadArchiveIdentity? archive,
        Func<CancellationToken, Task<string>> download, Action<string> status, CancellationToken token)
    {
        var work = Path.Combine(record.Session, "working-audio");
        using var folder = OrganizerPathSafety.HoldDirectory(work, true, "MediaOptions.WorkingAudioChanged");
        if (record.Source is null)
        {
            var input = await download(token).ConfigureAwait(false);
            if (!OrganizerPathSafety.IsWithin(input, attempt))
                throw new InvalidDataException("MediaOptions.WorkingAudioChanged");
            var id = Guid.NewGuid();
            var source = FilePath(work, id, true);
            OrganizerPathSafety.CheckAncestors(input);
            File.Move(input, source, overwrite: false);
            using var sourceLock = FlushAndOpen(source);
            var probe = await ProbeAsync(source, sourceFile: true, token).ConfigureAwait(false);
            var packets = await ffmpeg.HashAudioPacketsAsync(source, token).ConfigureAwait(false);
            record = record with { Source = new(id, sourceLock.Length, await HashAsync(sourceLock, token).ConfigureAwait(false), probe),
                AudioPackets = packets, ArchiveIdentity = archive };
            await SaveAsync(record, token).ConfigureAwait(false);
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.WorkingAudioSourceSaved);
        }

        var inputReceipt = record.Source!;
        var inputPath = FilePath(work, inputReceipt.Generation, true);
        using var inputLock = OpenVerified(inputPath);
        await VerifyAsync(inputLock, inputReceipt, token).ConfigureAwait(false);
        var previous = record.Output;
        if (previous is not null)
        {
            var previousPath = FilePath(work, previous.Generation, false);
            if (OrganizerPathSafety.CheckAncestors(previousPath) is null)
                previous = null;
            else
            {
                using var previousLock = OpenVerified(previousPath);
                await VerifyAsync(previousLock, previous, token).ConfigureAwait(false);
            }
        }

        if (previous is not null && mode == YtDlpWorkingAudioMode.ReuseVerified)
        {
            status("MediaOptions.WorkingAudioReused");
            return Result(record, inputPath, work);
        }

        status("MediaOptions.WorkingAudioPreparing");
        storage?.Preflight(work, inputReceipt.Bytes);
        var generation = Guid.NewGuid();
        var audioPath = FilePath(work, generation, false);
        await ffmpeg.ExtractWorkingAudioAsync(inputPath, audioPath, token).ConfigureAwait(false);
        using var audioLock = FlushAndOpen(audioPath);
        var audio = await ProbeAsync(audioPath, sourceFile: false, token).ConfigureAwait(false);
        if (Math.Abs(audio.DurationSeconds - inputReceipt.Probe.DurationSeconds) > 0.25 ||
            await ffmpeg.HashAudioPacketsAsync(audioPath, token).ConfigureAwait(false) != record.AudioPackets)
            throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        record = record with { Output = new(generation, audioLock.Length, await HashAsync(audioLock, token).ConfigureAwait(false), audio) };
        await SaveAsync(record, token).ConfigureAwait(false);
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.WorkingAudioVerified);
        if (previous is not null)
            await TryDeleteAsync(FilePath(work, previous.Generation, false), previous.Sha256).ConfigureAwait(false);
        return Result(record, inputPath, work);
    }

    internal async Task CleanPublishedAsync(Prepared prepared)
    {
        await TryDeleteAsync(prepared.AudioPath, prepared.AudioSha256).ConfigureAwait(false);
        await TryDeleteAsync(prepared.Original.Source!, prepared.Original.ExpectedSha256!).ConfigureAwait(false);
    }

    private static async Task TryDeleteAsync(string path, string expectedHash)
    {
        try
        {
            using var parent = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(path)!, false, "MediaOptions.WorkingAudioChanged");
            using var handle = OrganizerPathSafety.CreateFile(path, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
            if (handle.IsInvalid || !ToolCleanupFile.HasSingleLink(handle) ||
                (File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                return;
            using var file = new FileStream(handle, FileAccess.Read);
            if (await HashAsync(file, CancellationToken.None).ConfigureAwait(false) == expectedHash)
                PublicationFileIdentity.MarkForDeletion(handle);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static Prepared Result(Receipt record, string source, string work) =>
        new(FilePath(work, record.Output!.Generation, false), record.Output.Sha256,
            new(DownloadArtifactKind.AdditionalMedia, "mp4", source, true, "original", record.Source!.Probe,
                record.Source.Sha256));

    private async Task<DownloadArtifactMediaProbe> ProbeAsync(string path, bool sourceFile, CancellationToken token)
    {
        if (await ffmpeg.TryProbeMediaAsync(path, token, localArtifact: true).ConfigureAwait(false) is not
            { DurationSeconds: > 0, AudioCodecs: ["aac"] } media || media.HasVideo != sourceFile ||
            media.Topology.Count != (sourceFile ? 2 : 1) || !media.FormatName.Split(',').Contains("mp4"))
            throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        return new(media.FormatName, media.VideoCodec ?? "", "aac", media.DurationSeconds!.Value);
    }

    private static FileStream OpenVerified(string file)
    {
        var handle = OrganizerPathSafety.CreateFile(file, 0x80000000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid || !ToolCleanupFile.HasSingleLink(handle) ||
                (File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("MediaOptions.WorkingAudioChanged");
            return new FileStream(handle, FileAccess.Read, 81920);
        }
        catch { handle.Dispose(); throw; }
    }

    private static FileStream FlushAndOpen(string file)
    {
        if (OrganizerPathSafety.CheckAncestors(file) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new InvalidDataException("MediaOptions.WorkingAudioVerification");
        using (var writer = File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            RandomAccess.FlushToDisk(writer);
        return OpenVerified(file);
    }

    private static async Task VerifyAsync(FileStream file, FileReceipt receipt, CancellationToken token)
    {
        if (file.Length != receipt.Bytes || await HashAsync(file, token).ConfigureAwait(false) != receipt.Sha256)
            throw new InvalidDataException("MediaOptions.WorkingAudioChanged");
    }

    private static async Task<string> HashAsync(FileStream file, CancellationToken token) =>
        Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));

    private static bool Valid(FileReceipt receipt) => receipt.Generation != Guid.Empty && receipt.Bytes > 0 &&
        receipt.Sha256 is { Length: 64 } && receipt.Sha256.All(char.IsAsciiHexDigit) &&
        receipt.Probe is { AudioCodec: "aac", DurationSeconds: > 0 } && double.IsFinite(receipt.Probe.DurationSeconds);

    private static string FilePath(string workspace, Guid id, bool source) => Path.Combine(workspace,
        source ? $"source-{id:N}.mp4" : $"audio-{id:N}.m4a");

    private string ReceiptPath(Guid id, Guid session) => Path.Combine(paths.RootDirectory, "working-audio", $"{id:N}-{session:N}.json");
    private Task SaveAsync(Receipt record, CancellationToken token)
    {
        var path = ReceiptPath(record.JobId, record.SessionId);
        var json = JsonSerializer.Serialize(record, JsonDefaults.Options);
        // Before replacing a verified generation, also check the profile volume
        // used for the atomic receipt. The previous audio still belongs to it.
        if (record.Output is not null && File.Exists(path))
            storage?.Preflight(Path.GetDirectoryName(path)!, Encoding.UTF8.GetByteCount(json));
        return AtomicJsonFile.WriteRawJsonAsync(path, json, token);
    }
}
