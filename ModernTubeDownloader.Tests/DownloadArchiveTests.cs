using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed class DownloadArchiveTests
{
    [Fact]
    public async Task VerifiedPublicationReplaysArchiveIdempotentlyAndImportKeepsItsOrigin()
    {
        var root = Directory.CreateTempSubdirectory("mtd-download-archive-").FullName;
        try
        {
            var profile = AppPaths.Create(Path.Combine(root, "profile"));
            profile.EnsureCreated();
            var workspace = Path.Combine(root, "workspace");
            var destination = Path.Combine(root, "destination");
            Directory.CreateDirectory(workspace);
            var primary = Path.Combine(workspace, "verified.mp4");
            await File.WriteAllTextAsync(primary, "approved bytes");
            var item = new DownloadQueueItem();
            var key = new DownloadArchiveIdentity("youtube", "MediaA");
            var receipt = new DownloadArchiveReceipt("stage3c", key, item.Id);
            var publisher = new DownloadArtifactPublisher(profile, null);
            var archive = new DownloadArchiveService(profile);
            Assert.False(await archive.ContainsAsync("stage3c", key, CancellationToken.None));
            var input = Path.Combine(root, "import.txt");
            await File.WriteAllLinesAsync(input, ["# yt-dlp archive", "youtube External", "youtube External", "invalid line too long"]);
            Assert.Equal((1, 2), await archive.ImportAsync("stage3c", input, CancellationToken.None));
            var result = await publisher.PublishAsync(item, workspace, destination, "verified.mp4",
                [new(DownloadArtifactKind.PrimaryMedia, "mp4", primary, true)], false, FileConflictBehavior.Fail,
                CancellationToken.None, receipt);
            Assert.Single(result);
            Assert.False(await archive.ContainsAsync("stage3c", key, CancellationToken.None));
            var reopened = new DownloadArtifactPublisher(profile, null);
            Assert.NotNull(await reopened.ResumeAsync(item, CancellationToken.None));
            var recovered = await reopened.ReadCompletedArchiveReceiptAsync(item, CancellationToken.None);
            Assert.Equal(receipt, recovered);
            await archive.RecordAsync(recovered!, CancellationToken.None);
            await archive.RecordAsync(recovered!, CancellationToken.None);
            var stored = await archive.SearchAsync("stage3c", "youtube", 10, CancellationToken.None);
            Assert.Equal(2, stored.Count);
            Assert.Contains(stored, row => row is { Origin: DownloadArchiveOrigin.Imported, JobId: null });
            Assert.Contains(stored, row => row is { Origin: DownloadArchiveOrigin.VerifiedPublication } && row.JobId == item.Id);
            var output = Path.Combine(root, "export.txt");
            await archive.ExportAsync("stage3c", output, CancellationToken.None);
            Assert.Equal(new[] { "youtube External", "youtube MediaA" }, await File.ReadAllLinesAsync(output));
            await archive.RemoveAsync("stage3c", key, CancellationToken.None);
            Assert.False(await archive.ContainsAsync("stage3c", key, CancellationToken.None));
            Assert.True(File.Exists(result[0].Path));
        }
        finally { Directory.Delete(root, true); }
    }
}
