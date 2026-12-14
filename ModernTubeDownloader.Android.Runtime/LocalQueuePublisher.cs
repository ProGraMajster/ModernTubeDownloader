using System.Security.Cryptography;
using Android.Systems;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Android.Runtime;

internal sealed class LocalQueuePublisher(string files)
{
    internal string Workspace(DownloadAttempt owner) =>
        Path.Combine(files, "queue-work", owner.JobId.ToString("N"), owner.AttemptId.ToString("N"));

    internal string Output(Guid job, string name) => Path.Combine(files, "completed", job.ToString("N"), name);

    internal async Task<QueuePublication> VerifyAsync(DownloadAttempt owner, QueueDownloadPlan plan, RuntimeArtifact output,
        CancellationToken token)
    {
        var path = Path.Combine(Workspace(owner), output.Name);
        if (output.Directory != Workspace(owner) || output.Name != $"media.{plan.OutputFormat}" ||
            !VerifiedOutputProvider.ValidFile(output.Name) || new FileInfo(path).LinkTarget is not null)
            throw new InvalidDataException("QUEUE_ARTIFACT_OWNERSHIP");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 65536, true);
        if (stream.Length != output.Bytes || output.Bytes <= 0) throw new InvalidDataException("QUEUE_ARTIFACT_SIZE");
        var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
        stream.Flush(true);
        FlushDirectory(output.Directory);
        var jobDirectory = Path.GetDirectoryName(output.Directory)!;
        FlushDirectory(jobDirectory);
        FlushDirectory(Path.GetDirectoryName(jobDirectory)!);
        FlushDirectory(files);
        return new(plan.OutputFormat, output.Name, output.Bytes, sha);
    }

    internal DownloadArtifact Publish(DownloadAttempt owner, QueuePublication receipt)
    {
        if (!VerifiedOutputProvider.ValidFile(receipt.Name) || receipt.Name != $"media.{receipt.Format}" ||
            receipt.Sha256.Length != 64 || !receipt.Sha256.All(char.IsAsciiHexDigit) || receipt.Bytes <= 0)
            throw new InvalidDataException("QUEUE_PUBLICATION_RECEIPT_INVALID");

        var final = Output(owner.JobId, receipt.Name);
        var staging = Path.Combine(Workspace(owner), receipt.Name);
        var finalDirectory = Path.GetDirectoryName(final)!;
        if (!File.Exists(final))
        {
            if (!Matches(staging, receipt.Bytes, receipt.Sha256)) throw new InvalidDataException("QUEUE_STAGED_FILE_MISSING_OR_CHANGED");
            Directory.CreateDirectory(finalDirectory);
            if (new DirectoryInfo(finalDirectory).LinkTarget is not null) throw new InvalidDataException("QUEUE_OUTPUT_DIRECTORY_INVALID");
            File.Move(staging, final, overwrite: false);
        }
        if (new DirectoryInfo(finalDirectory).LinkTarget is not null || !Matches(final, receipt.Bytes, receipt.Sha256))
            throw new InvalidDataException("QUEUE_PUBLISHED_FILE_MISSING_OR_CHANGED");

        FlushDirectory(finalDirectory);
        FlushDirectory(Path.GetDirectoryName(finalDirectory)!);
        FlushDirectory(files);
        if (Directory.Exists(Workspace(owner))) FlushDirectory(Workspace(owner));
        return new(owner.AttemptId, owner.JobId, DownloadArtifactKind.PrimaryMedia, receipt.Format, true,
            DownloadArtifactState.Published, receipt.Name, receipt.Bytes, receipt.Sha256);
    }

    internal string? Find(DownloadArtifact artifact, bool checkHash)
    {
        if (artifact is not { State: DownloadArtifactState.Published, Bytes: > 0, Sha256.Length: 64, Path: { } name } ||
            !VerifiedOutputProvider.ValidFile(name) || name != $"media.{artifact.Format}") return null;
        var path = Output(artifact.JobId, name);
        var file = new FileInfo(path);
        return file.Exists && file.LinkTarget is null && file.Length == artifact.Bytes &&
            (!checkHash || Matches(path, file.Length, artifact.Sha256)) ? path : null;
    }

    private static bool Matches(string path, long bytes, string sha)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null || file.Length != bytes) return false;
        using var stream = file.OpenRead();
        return Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(sha, StringComparison.Ordinal);
    }

    private static void FlushDirectory(string path)
    {
        if (!Directory.Exists(path) || new DirectoryInfo(path).LinkTarget is not null)
            throw new InvalidDataException("QUEUE_DIRECTORY_SYNC_FAILED");
        using var descriptor = Os.Open(path, OsConstants.ORdonly, 0)
            ?? throw new IOException("QUEUE_DIRECTORY_SYNC_FAILED");
        try { Os.Fsync(descriptor); }
        finally { Os.Close(descriptor); }
    }
}
