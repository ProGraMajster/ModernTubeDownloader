using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3O")]
public sealed class Stage3OCommentTests
{
    internal const string Id = "mtd3o000001";
    internal const string Url = "https://www.youtube.com/watch?v=" + Id;

    [Fact]
    public void OriginalProbeUsesOneFixedLimitAndNoSortOverride()
    {
        Assert.Equal(new[]
        {
            "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes", "--no-cache-dir",
            "--no-playlist", "--skip-download", "--dump-single-json", "--ignore-no-formats-error",
            "--no-write-info-json", "--no-embed-info-json", "--write-comments", "--no-ignore-errors",
            "--encoding", "utf-8", "--socket-timeout", "5", "--retries", "0", "--extractor-retries", "0",
            "--sleep-requests", "0.35", "--extractor-args", "youtube:max_comments=100,100,100,5,2",
            "--use-extractors", "youtube", "--", Url
        }, LocalVideoComments.Arguments(Url));
        var parsed = LocalVideoComments.Parse(JsonSerializer.Serialize(new
        {
            id = Id, extractor_key = "Youtube", webpage_url = Url,
            comments = new[] { new { id = "reply", parent = "missing", text = "orphan" } }
        }), Id);
        var entry = Assert.Single(parsed.Entries);
        Assert.Null(entry.Timestamp);
        Assert.Null(entry.ReplyTo);
        Assert.Equal("unknown", parsed.Status);
    }

    [Theory]
    [InlineData(null, 4)]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    public async Task OriginalPresetAndSnapshotRetainTheirMeaning(bool? comments, int schema)
    {
        var root = Directory.CreateTempSubdirectory("mtd-3o-baseline-");
        try
        {
            var file = Path.Combine(root.FullName, "portable.json");
            var media = new YtDlpMediaIntent(Output: new(Metadata: true) { Comments = comments });
            await DownloadPresetLibrary.WritePortableAsync(file, new(Guid.NewGuid(), "Original", 1, new(Media: media)), default);
            Assert.DoesNotContain("commentOptions", await File.ReadAllTextAsync(file));
            var preset = await DownloadPresetLibrary.ReadPortableAsync(file, default);
            var job = new DownloadQueueItem { VideoId = Id, SourceUrl = Url, MediaIntent = preset.Options.Media };
            var legacy = new AppSettings().LegacyArguments;
            job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
            Assert.DoesNotContain("commentOptions", job.YtDlpOptionSnapshot.Value.GetRawText());
            job.MediaIntent = null;
            var saved = YtDlpJobOptions.Read(job, legacy)!;
            Assert.Equal(schema, saved.SchemaVersion);
            Assert.Equal(comments, saved.Media!.Output!.Comments);
            job.MediaIntent = new(YtDlpFormatMode.Native, "b", Audio: YtDlpAudioFormat.M4a, Output: media.Output)
                { KeepVideo = true, WorkingAudio = YtDlpWorkingAudioMode.ReuseVerified };
            job.LocalWorkingAudioApproved = true;
            if (comments == true)
            {
                Assert.Throws<ArgumentException>(() => YtDlpJobOptions.Capture(job, legacy));
                return;
            }
            job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
            job.MediaIntent = null;
            var working = YtDlpJobOptions.Read(job, legacy)!;
            Assert.Equal(11, working.SchemaVersion);
            Assert.Equal(comments, working.Media!.Output!.Comments);
        }
        finally { root.Delete(true); }
    }
}
