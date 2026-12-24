using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using SkiaSharp;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3G")]
public sealed class Stage3GPlaylistTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("mtd-3g-").FullName;
    private readonly NullAppLogger logger = new();

    [Theory]
    [InlineData(true, "--ignore-no-formats-error")]
    [InlineData(false, "--no-ignore-no-formats-error")]
    [InlineData(null, null)]
    public void MetadataOnlyIsScopedAndHasNoAdmissionRoute(bool? allow, string? flag)
    {
        const string url = "https://example.invalid/fixture";
        const string json = """{"id":"fixture","title":"Fixture","formats":[]}""";
        var argv = YtDlpMetadataService.BuildArguments(url, null, metadataOnly: allow);
        Assert.Equal(flag, argv.SingleOrDefault(value => value.EndsWith("ignore-no-formats-error", StringComparison.Ordinal)));
        var metadata = YtDlpMetadataReader.ReadVideo([json], url, allow == true);
        Assert.Equal(allow == true, metadata.MetadataOnly);
        if (allow != true) return;
        var denied = Assert.Throws<MediaAvailabilityException>(() => DownloadPreparation.PrepareVideo(metadata,
            QualityPreset.All[0], PreferredVideoContainer.Auto, media: new(YtDlpFormatMode.Native, "b"), hasExplicitMedia: true));
        Assert.Equal("Analysis.MetadataOnly", DownloadFailureClassifier.Classify(denied).UserMessageKey);
        var ready = YtDlpMetadataReader.ReadVideo([
            """{"id":"fixture","title":"Fixture","formats":[{"format_id":"18","ext":"mp4","vcodec":"h264","acodec":"aac"}]}"""
        ], url, allowMetadataOnly: true);
        Assert.False(ready.MetadataOnly);
        Assert.Equal("fixture", DownloadPreparation.PrepareVideo(ready, QualityPreset.All[0], PreferredVideoContainer.Auto).VideoId);
        Assert.Equal(MediaAvailabilityKind.Incomplete, Assert.Throws<MediaAvailabilityException>(() =>
            YtDlpMetadataReader.ReadVideo(["{}"], url, allowMetadataOnly: true)).Kind);
        var privateVideo = YtDlpMetadataReader.ReadVideo([
            """{"id":"p","title":"Private","availability":"needs_auth","formats":[]}"""
        ], url, allowMetadataOnly: true);
        Assert.Equal(MediaAvailabilityKind.Private, MediaAvailabilityPolicy.Classify(privateVideo));
    }

    [Fact]
    public void MixedReviewedPlaylistSeparatesMetadataFromPartialAndRunnableEntries()
    {
        var playlist = PlaylistMetadata.Parse("""
            {"id":"p","title":"Playlist","entries":[
              {"id":"empty","title":"Metadata","webpage_url":"https://example.invalid/empty","formats":[]},
              {"id":"ok","title":"Ready","webpage_url":"https://example.invalid/ok","formats":[{"format_id":"18"}]},
              null,
              {"_type":"url","id":"pending","title":"Pending","url":"https://example.invalid/pending"}
            ]}
            """, "https://example.invalid/playlist", inspectFormats: true);
        Assert.True(playlist.Entries[0].MetadataOnly);
        Assert.False(playlist.Entries[2].IsAvailable);
        Assert.Equal("Analysis.Incomplete", playlist.Entries[3].ErrorReason);
        var allowed = new PlaylistSelection(playlist).CreateQueueItems(QualityPreset.All[0]);
        Assert.Equal("ok", Assert.Single(allowed).VideoId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApprovedOrderAndArchiveStopSurviveReopenAndPermitOtherWork(bool perInput)
    {
        var paths = Profile();
        var queue = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger);
        var first = Input("A", 3);
        var second = Input("B", 3);
        var operation = new ApprovedPlaylistInputs(first, new(BreakPerInput: perInput));
        var jobs = operation.Bind(second);
        var independent = new DownloadQueueItem { VideoId = "independent" };
        // Reverse physical order and prefer the later item. The approved order still wins.
        jobs[1].Priority = DownloadPriority.High;
        foreach (var item in jobs.Reverse()) queue.Add(item);
        Assert.Equal(jobs[0].Id, queue.TryTakeNext()!.Id);
        queue.Add(independent);
        Assert.Equal(independent.Id, queue.TryTakeNext()!.Id);
        Assert.Null(queue.TryTakeNext());
        queue.Update(jobs[0].Id, item => item.Status = DownloadStatus.Completed);
        queue.ReleaseAdmission(jobs[0].Id);
        Assert.Equal("A-2", queue.TryTakeNext()!.VideoId);
        queue.Update(jobs[1].Id, current =>
        {
            current.Status = DownloadStatus.Cancelled;
            current.StatusMessageKey = "Archive.Existing";
        }, persist: true, saveInBackground: false);
        Assert.False(queue.Retry(jobs[2].Id));
        await queue.SaveAsync();
        var reopen = new DownloadQueueService(new QueuePersistenceService(paths, logger), logger);
        await reopen.LoadAsync();
        Assert.Equal("Selection.GroupArchiveStop", reopen.Find(jobs[2].Id)!.StatusMessageKey);
        Assert.Equal(perInput ? new[] { 1, 2, 3, 1, 2, 3 } : [1, 2, 3, 4, 5, 6],
            jobs.Select(job => reopen.Find(job.Id)!.SelectionNumber!.Value));
        var next = reopen.TryTakeNext();
        if (perInput)
        {
            Assert.Equal("B-1", next!.VideoId);
            reopen.Update(next.Id, job => job.Status = DownloadStatus.Cancelled);
            reopen.ReleaseAdmission(next.Id);
            Assert.Equal("B-2", reopen.TryTakeNext()!.VideoId);
        }
        else
        {
            Assert.Null(next);
            Assert.All(second.Jobs, job => Assert.Equal(DownloadStatus.Cancelled, reopen.Find(job.Id)!.Status));
        }
        Assert.Equal(DownloadStatus.Interrupted, reopen.Find(independent.Id)!.Status);
    }

    [Theory]
    [InlineData(true, true, null, 2)]
    [InlineData(false, true, "Selection.GroupFilterStop", 1)]
    [InlineData(false, false, "Selection.GroupLimitStop", 2)]
    [InlineData(true, false, null, 2)]
    public void FilterStopsAndAcceptedLimitsChooseTheirScope(bool perInput, bool stopped, string? stopReason, int firstCount)
    {
        var group = new ApprovedPlaylistInputs(Input("A", firstCount) with { StoppedByFilter = stopped },
            new(MaxAccepted: 2, BreakPerInput: perInput));
        Assert.Equal(stopReason, group.SecondStopReason);
        Assert.Equal(perInput || firstCount == 2 ? 2 : 1, group.SecondPolicy.MaxAccepted);
    }

    [Theory]
    [InlineData(true, true, "A-1,B-1,B-2,B-3")]
    [InlineData(false, true, "A-1")]
    [InlineData(true, false, "A-1,A-2,B-1,B-2")]
    [InlineData(false, false, "A-1,A-2")]
    public void ApprovedIdsMatchTheNativeFilterAndLimitFixtures(bool perInput, bool filter, string expected)
    {
        var policy = new YtDlpSelectionIntent(BreakMatch: filter ? "id!=A-2" : null,
            MaxAccepted: filter ? null : 2, BreakPerInput: perInput);
        var a = new PlaylistSelection(Input("A", 3).Playlist);
        var b = new PlaylistSelection(Input("B", 3).Playlist);
        var first = new ApprovedPlaylistInput(a.Playlist, null,
            a.CreateQueueItems(QualityPreset.All[0], scope: policy), a.Preview(policy).StoppedByFilter);
        var group = new ApprovedPlaylistInputs(first, policy);
        var second = new ApprovedPlaylistInput(b.Playlist, null,
            group.SecondStopReason is null ? b.CreateQueueItems(QualityPreset.All[0], scope: group.SecondPolicy) : [], false);
        var jobs = group.Bind(second);
        Assert.Equal(expected.Split(','), jobs.Select(job => job.VideoId));
        Assert.Equal(Enumerable.Range(1, jobs.Count), jobs.Select(job => job.SelectionSequence!.Value));
    }

    [Fact]
    public async Task NamedPresetRoundTripsTheInputRuleAndPlaylistWriter()
    {
        var library = new DownloadPresetLibrary(Profile());
        var saved = await library.SaveAsync(null, "Stage 3G", new(Media: new(
            Output: new(Metadata: true, PlaylistMetafiles: false), Workflow: new(Selection: new(BreakPerInput: true)))));
        var loaded = Assert.Single(await library.ReadAsync());
        Assert.Equal(saved.Id, loaded.Id);
        Assert.False(loaded.Options.Media!.Output!.PlaylistMetafiles);
        Assert.True(loaded.Options.Media.Workflow!.Selection!.BreakPerInput);
    }

    [Fact]
    public async Task PlaylistFilesAreSanitizedPublishedOnceAndProtectedAgainstCollisions()
    {
        var paths = Profile();
        var destination = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        var settings = new AppSettings { FinalOutputDirectory = destination };
        var input = Input("fixture", 2);
        input.Jobs[0].Title = "Public title https://example.invalid/?token=private";
        var playlist = input.Playlist with { Description = """Contact at C:\Origin\private.txt token=secret""", ThumbnailUrl = "https://example.invalid/cover" };
        var output = new YtDlpOutputIntent(Metadata: true, Description: true, Thumbnail: true,
            ThumbnailFormat: YtDlpThumbnailFormat.Png, PlaylistMetafiles: true);
        Assert.Null(PlaylistMetadataPublication.Preview(playlist, input.Jobs, output with { PlaylistMetafiles = false }, settings));
        Assert.Null(PlaylistMetadataPublication.Preview(playlist, [], output, settings));
        Assert.Throws<ArgumentException>(() => PlaylistMetadataPublication.Preview(playlist, input.Jobs,
            output with { Template = "%(playlist_title)s/%(title)s.%(ext)s" }, settings));
        var plan = PlaylistMetadataPublication.Preview(playlist, input.Jobs, output, settings)!;
        Assert.Equal(new[] { "json", "description", "png" }, plan.Suffixes);
        using var http = new HttpClient(new Photo());
        using var thumbnails = new ThumbnailCacheService(paths, logger, client: http);
        var initial = new PlaylistMetadataPublication(paths, null);
        await initial.PrepareAsync(plan, playlist, input.Jobs, thumbnails, default);
        Assert.All(input.Jobs, item => Assert.Equal(plan.Id, item.PlaylistPublicationId));
        var collision = Path.Combine(destination, plan.BaseName + ".json");
        await File.WriteAllTextAsync(collision, "foreign");
        await Task.WhenAll(initial.PublishAsync(plan.Id, default),
            new PlaylistMetadataPublication(paths, null).PublishAsync(plan.Id, default));
        await new PlaylistMetadataPublication(paths, null).PublishAsync(plan.Id, default);
        Assert.Equal(4, Directory.GetFiles(destination).Length);
        Assert.Equal("foreign", await File.ReadAllTextAsync(collision));
        var outputJson = await File.ReadAllTextAsync(Path.Combine(destination, plan.BaseName + " (2).json"));
        Assert.DoesNotContain("private", outputJson);
        Assert.DoesNotContain("https:", outputJson);
        using var content = JsonDocument.Parse(outputJson);
        Assert.Equal(new[] { "fixture-1", "fixture-2" },
            content.RootElement.GetProperty("entries").EnumerateArray().Select(row => row.GetProperty("id").GetString()));
        var description = await File.ReadAllTextAsync(Path.Combine(destination, plan.BaseName + " (2).description"));
        Assert.DoesNotContain("secret", description);
        Assert.DoesNotContain("private.txt", description);
        // Verify that publication released the file before handing a copy to
        // the native decoder. The decoder must never own the fixture path.
        var imagePath = Path.Combine(destination, plan.BaseName + " (2).png");
        byte[] imageBytes;
        using (var file = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            imageBytes = new byte[checked((int)file.Length)];
            file.ReadExactly(imageBytes);
        }
        using var data = SKData.CreateCopy(imageBytes);
        using var cover = SKCodec.Create(data);
        Assert.Equal(SKEncodedImageFormat.Png, cover.EncodedFormat);
    }

    [Fact]
    public async Task DeniedPlaylistPublishCanResumeWithoutASecondSet()
    {
        var paths = Profile();
        var destination = Directory.CreateDirectory(Path.Combine(root, "blocked"));
        var input = Input("A", 1);
        var plan = PlaylistMetadataPublication.Preview(input.Playlist, input.Jobs,
            new(Metadata: true, PlaylistMetafiles: true), new() { FinalOutputDirectory = destination.FullName })!;
        using var thumbnails = new ThumbnailCacheService(paths, logger);
        await new PlaylistMetadataPublication(paths, null).PrepareAsync(plan, input.Playlist, input.Jobs, thumbnails, default);
        using var user = WindowsIdentity.GetCurrent();
        var acl = destination.GetAccessControl();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        destination.SetAccessControl(acl);
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new PlaylistMetadataPublication(paths, null).PublishAsync(plan.Id, default));
            Assert.Empty(destination.GetFiles());
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            destination.SetAccessControl(acl);
        }
        await new PlaylistMetadataPublication(paths, null).PublishAsync(plan.Id, default);
        await new PlaylistMetadataPublication(paths, null).PublishAsync(plan.Id, default);
        Assert.Single(destination.GetFiles());
    }

    private static ApprovedPlaylistInput Input(string id, int count)
    {
        var playlist = new PlaylistMetadata(id, "Playlist " + id, "Channel", "https://example.invalid/list/" + id, null,
            Enumerable.Range(1, count).Select(i => new PlaylistEntry($"{id}-{i}", "Item " + i,
                $"https://example.invalid/{id}-{i}", i, null, null, null, null, null)).ToArray());
        return new(playlist, null, new PlaylistSelection(playlist).CreateQueueItems(QualityPreset.All[0], stopOnArchive: true), false);
    }

    private AppPaths Profile()
    {
        var profile = AppPaths.Create(Path.Combine(root, "profile"));
        profile.EnsureCreated();
        return profile;
    }

    private sealed class Photo : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(SKColors.Crimson);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(png.ToArray()) });
        }
    }

    public void Dispose() => Directory.Delete(root, true);
}
