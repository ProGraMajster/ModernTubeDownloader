using System.Text.Json.Nodes;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;

namespace ModernTubeDownloader.Tests;

public sealed class DownloadArtifactPublisherTests
{
    [Fact]
    [Trait("Fixture", "Stage3DSecondVolume")]
    public async Task PublishesVerifiedCopyAcrossLocalVolumes()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3D_SECOND_VOLUME") is not { Length: > 0 } destinationRoot) return;
        using var token = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var source = Directory.CreateTempSubdirectory("mtd-volume-source-").FullName;
        var destination = Path.GetFullPath(Path.Combine(destinationRoot, $"mtd-volume-fixture-{Guid.NewGuid():N}"));
        Assert.False(string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase));
        var input = Path.Combine(source, "source.mp4");
        var output = Path.Combine(destination, "verified.mp4");
        try
        {
            Directory.CreateDirectory(destination);
            await File.WriteAllTextAsync(input, "cross-volume artifact canary", token.Token);
            var paths = AppPaths.Create(Path.Combine(source, "profile"));
            var item = new DownloadQueueItem();
            var publisher = new DownloadArtifactPublisher(paths, null);
            var result = await publisher.PublishAsync(item, source, destination, "verified.mp4",
                [new(DownloadArtifactKind.PrimaryMedia, "mp4", input, true)], false, FileConflictBehavior.Fail, token.Token);
            Assert.Equal(output, Assert.Single(result).Path);
            Assert.Equal(await File.ReadAllBytesAsync(input, token.Token), await File.ReadAllBytesAsync(output, token.Token));
            Assert.Equal(result, await publisher.ResumeAsync(item, token.Token));
        }
        finally
        {
            if (File.Exists(output)) File.Delete(output);
            if (Directory.Exists(destination) && !Directory.EnumerateFileSystemEntries(destination).Any()) Directory.Delete(destination);
            Directory.Delete(source, recursive: true);
        }
    }

    [Theory]
    [InlineData("../%(title)s.%(ext)s")]
    [InlineData("C:/%(title)s.%(ext)s")]
    [InlineData("/%(title)s.%(ext)s")]
    [InlineData("%(ext)s/%(title)s.%(ext)s")]
    [InlineData("%(url)s.%(ext)s")]
    public void TemplateRejectsUnsafeOrUnreviewedGrammar(string template) =>
        Assert.Throws<ArgumentException>(() => YtDlpOutputPolicy.Freeze(new(template)));

    [Fact]
    public void RenderingSanitizesMetadataAndWindowsDeviceNames()
    {
        var fields = new Dictionary<string, string?> { ["channel"] = "CON", ["title"] = "Łódź/..\\name" };
        Assert.Equal("_CON/Łódź_.._name.mp4",
            YtDlpOutputPolicy.Render(new("%(channel)s/%(title)s.%(ext)s"), fields, "MP4"));
        Assert.Equal("_Approved_/NA.flac", YtDlpOutputPolicy.Render(new("%(channel)s/%(title)s.%(ext)s", RestrictNames: true),
            new Dictionary<string, string?> { ["channel"] = "<Approved>" }, "flac"));
    }

    [Fact]
    public async Task ResumesAfterAStagedCheckpointAndNeverOverwritesAnExistingName()
    {
        var root = Directory.CreateTempSubdirectory("mtd-publication-").FullName;
        try
        {
            var origin = Path.Combine(root, "workspace");
            var folder = Path.Combine(root, "out");
            Directory.CreateDirectory(origin);
            Directory.CreateDirectory(folder);
            var paths = AppPaths.Create(Path.Combine(root, "profile"));
            var item = new DownloadQueueItem();
            var media = Path.Combine(origin, "sample.mp4");
            var subtitle = Path.Combine(origin, "subtitle.en.srt");
            await File.WriteAllTextAsync(media, "media payload");
            await File.WriteAllTextAsync(subtitle, "subtitle payload");
            await File.WriteAllTextAsync(Path.Combine(folder, "SAMPLE.MP4"), "owner content");
            var published = await new DownloadArtifactPublisher(paths, null).PublishAsync(item, origin, folder, "sample.mp4",
                [new(DownloadArtifactKind.PrimaryMedia, "mp4", media, true), new(DownloadArtifactKind.Subtitle, "srt", subtitle, Qualifier: "en"),
                    new(DownloadArtifactKind.Thumbnail, "jpg", null)], false, FileConflictBehavior.Overwrite, CancellationToken.None);
            var main = Assert.Single(published, row => row.Kind == DownloadArtifactKind.PrimaryMedia);
            Assert.EndsWith("sample (2).mp4", main.Path);
            Assert.Equal("owner content", await File.ReadAllTextAsync(Path.Combine(folder, "SAMPLE.MP4")));
            Assert.Equal("media payload", await File.ReadAllTextAsync(media));
            Assert.Contains(published, row => row is { Kind: DownloadArtifactKind.Thumbnail, State: DownloadArtifactState.OptionalMissing });

            var journalFile = Assert.Single(Directory.GetFiles(Path.Combine(paths.RootDirectory, "publications")));
            var journal = JsonNode.Parse(await File.ReadAllTextAsync(journalFile))!;
            var last = journal["entries"]!.AsArray()[^1]!;
            Assert.Equal(main.Id, last["artifact"]!["id"]!.GetValue<Guid>());
            var stage = last["stage"]!.GetValue<string>();
            File.Move(main.Path!, stage);
            var options = JsonDefaults.Options;
            last["artifact"]!["state"] = System.Text.Json.JsonSerializer.SerializeToNode(DownloadArtifactState.Staged, options);
            await File.WriteAllTextAsync(journalFile, journal.ToJsonString(options));
            var restarted = new DownloadArtifactPublisher(paths, null);
            var recovered = await restarted.ResumeAsync(item, CancellationToken.None);
            Assert.Equal(published, recovered);
            Assert.Equal("media payload", await File.ReadAllTextAsync(main.Path!));
            Assert.Equal(published, await restarted.ResumeAsync(item, CancellationToken.None));

            // The final path already exists here. Rewind the durable state to the
            // instant after promotion and before its checkpoint was written.
            await File.WriteAllTextAsync(journalFile, journal.ToJsonString(options));
            Assert.False(File.Exists(stage));
            Assert.Equal(published, await restarted.ResumeAsync(item, CancellationToken.None));
            Assert.Equal("media payload", await File.ReadAllTextAsync(main.Path!));

            await File.WriteAllTextAsync(journalFile, journal.ToJsonString(options));
            await File.WriteAllTextAsync(main.Path!, "foreign bytes");
            await Assert.ThrowsAsync<InvalidDataException>(() => restarted.ResumeAsync(item, CancellationToken.None));
            Assert.Equal("foreign bytes", await File.ReadAllTextAsync(main.Path!));
            Assert.Equal("media payload", await File.ReadAllTextAsync(media));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
