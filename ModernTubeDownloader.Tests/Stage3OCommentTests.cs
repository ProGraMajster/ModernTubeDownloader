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
    internal static YtDlpCommentOptions Top => new(YtDlpCommentOrder.Top, 25, 2);
    internal static YtDlpCommentOptions New => new(YtDlpCommentOrder.New, 25, 0);

    [Fact]
    public void FilterPreservesProviderOrderAndEveryRemainingParentIndex()
    {
        static object Row(string id, string parent = "root") => new { id, parent, text = id, author_id = "private" };
        var rows = new List<object> { Row("pinned"), Row("a", "pinned"), Row("b", "pinned"),
            Row("c", "pinned"), Row("pinned"), Row("grand", "b"), Row("later"),
            Row("c", "later"), Row("a", "later"), Row("d", "later"), Row("e", "later"), Row("missing", "unknown") };
        rows.AddRange(Enumerable.Range(1, 120).Select(i => Row($"page{i}")));
        var result = LocalVideoComments.Parse(Response(rows), Id, Top);
        Assert.True(result.Limited);
        Assert.Equal(25, result.Count);
        Assert.Equal(new[] { "pinned", "a", "b", "later", "d", "e", "missing" }
            .Concat(Enumerable.Range(1, 18).Select(i => $"page{i}")), result.Entries.Select(row => row.Text));
        Assert.Equal(new int?[] { null, 1, 1, null, 4, 4 }.Concat(Enumerable.Repeat<int?>(null, 19)),
            result.Entries.Select(row => row.ReplyTo));
        Assert.All(result.Entries, x => Assert.Null(x.Timestamp));
        Assert.DoesNotContain("private", JsonSerializer.Serialize(result));
        foreach (var total in new[] { 1, 25, 100 })
        foreach (var replies in new[] { 0, 2, 5 })
        {
            var options = new YtDlpCommentOptions(YtDlpCommentOrder.Default, total, replies);
            var parsed = LocalVideoComments.Parse(Response(rows), Id, options);
            Assert.Equal(total, parsed.Count);
            if (replies == 0) Assert.All(parsed.Entries, x => Assert.True(x.Text is "pinned" or "later" || x.Text.StartsWith("page")));
            var line = Assert.Single(LocalVideoComments.Arguments(Url, options), x => x.StartsWith("youtube:"));
            Assert.DoesNotContain("comment_sort", line);
        }
    }

    private static string Response(IEnumerable<object> rows) => JsonSerializer.Serialize(new
    {
        id = Id, extractor_key = "Youtube", webpage_url = Url, availability = "public", comments = rows
    });

    [Fact]
    public async Task OnlyPublicBoundSnapshotsReachTheReader()
    {
        var legacy = new AppSettings().LegacyArguments;
        var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: Stage3OReplay.Plan(Top), hasExplicitMedia: true);
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, legacy);
        var original = job.YtDlpOptionSnapshot.Value;
        Assert.Equal(12, YtDlpJobOptions.Read(job, legacy)!.SchemaVersion);
        Assert.DoesNotContain("extractor-args", original.GetRawText());
        Assert.DoesNotContain("comment_sort", original.GetRawText());
        var calls = 0;
        var reader = new LocalVideoComments((request, _) =>
        {
            Assert.Equal(Top, request.Options);
            calls++;
            return Task.FromResult<ProcessRunResult?>(new(0, [Response([new { text = "sample" }])], [], TimeSpan.Zero));
        });
        Assert.Equal(1, (await reader.FetchAsync(job, default)).Count);
        foreach (var (key, value) in new[] { ("schemaVersion", "11"), ("total", "101"), ("repliesPerThread", "-1"), ("order", "88") })
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(original.GetRawText())!;
            var target = key == "schemaVersion" ? node : node["media"]!["output"]!["commentOptions"]!;
            target[key] = int.Parse(value);
            job.YtDlpOptionSnapshot = JsonSerializer.SerializeToElement(node);
            await Assert.ThrowsAsync<YtDlpJobOptionException>(() => reader.FetchAsync(job, default));
        }
        job.YtDlpOptionSnapshot = original;
        job.VideoId = Id[..^1] + "2";
        job.SourceUrl = Url[..^1] + "2";
        await Assert.ThrowsAsync<YtDlpJobOptionException>(() => reader.FetchAsync(job, default));
        job.SourceUrl = "https://example.test/";
        Assert.Equal("unsupported", (await reader.FetchAsync(job, default)).Status);
        Assert.Equal(1, calls);
        foreach (var change in new Action<VideoMetadata>[] { v => v.Id = "bad", v => v.IsLive = true,
            v => v.ExtractorKey = "Generic", v => v.Availability = "private", v => v.Availability = null,
            v => v.WebpageUrl = Url.Replace("www.", "guest@www."), v => v.MediaType = "playlist" })
        {
            var video = Video(); change(video);
            Assert.Throws<ArgumentException>(() => DownloadPreparation.PrepareVideo(video, QualityPreset.Find("best"),
                PreferredVideoContainer.Auto, media: Stage3OReplay.Plan(Top), hasExplicitMedia: true));
        }
        Assert.Equal("unsupported", LocalVideoComments.Parse(Response([]).Replace("public", "unlisted"), Id, Top).Status);
        Assert.Equal("limited", LocalVideoComments.Parse(new string('x', LocalVideoComments.CaptureLimit + 1), Id, Top).Status);
        Assert.Throws<Utilities.CustomArgumentException>(() =>
            Utilities.CommandLineArgumentTokenizer.ParseSafeYtDlpArguments("--extractor-args youtube:comment_sort=top"));
        Assert.Throws<ArgumentException>(() => LocalVideoComments.Arguments(Url + "&token=x", Top));
    }

    [Fact]
    public async Task PortablePresetsAndDirectCallsValidateTheCompleteChoice()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3o-portable-");
        try
        {
            var file = Path.Combine(directory.FullName, "portable.json");
            await DownloadPresetLibrary.WritePortableAsync(file,
                new(Guid.NewGuid(), "Review", 1, new(Media: Stage3OReplay.Plan(New))), default);
            Assert.Equal(New, (await DownloadPresetLibrary.ReadPortableAsync(file, default)).Options.Media!.Output!.CommentOptions);
            var original = await File.ReadAllTextAsync(file);
            foreach (var invalid in new[] { New with { Total = 0 }, New with { Total = 101 }, New with { RepliesPerThread = -1 },
                         New with { RepliesPerThread = 6 }, New with { Order = (YtDlpCommentOrder)88 } })
            {
                Assert.Throws<ArgumentException>(() => LocalVideoComments.Arguments(Url, invalid));
                Assert.Throws<ArgumentException>(() => LocalVideoComments.Parse(Response([]), Id, invalid));
                var draft = System.Text.Json.Nodes.JsonNode.Parse(original)!;
                draft["options"]!["media"]!["output"]!["commentOptions"] = JsonSerializer.SerializeToNode(invalid, JsonDefaults.Options);
                await File.WriteAllTextAsync(file, draft.ToJsonString());
                await Assert.ThrowsAsync<ArgumentException>(() => DownloadPresetLibrary.ReadPortableAsync(file, default));
            }
            foreach (var change in new[] { "\"client\":\"web\",", "\"total\":\"1\",", "\"total\":1,\"total\":100,", "" })
            {
                var altered = original.Replace("\"total\": 25,", change);
                Assert.NotEqual(original, altered);
                await File.WriteAllTextAsync(file, altered);
                await Assert.ThrowsAsync<JsonException>(() => DownloadPresetLibrary.ReadPortableAsync(file, default));
            }
            Assert.Throws<ArgumentException>(() => YtDlpOutputPolicy.Freeze(new(Metadata: true) { Comments = false, CommentOptions = Top }));
            var config = Path.Combine(directory.FullName, "review.conf");
            await File.WriteAllTextAsync(config, "--extractor-args youtube:comment_sort=top");
            await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(config, "--simulate " + Url, default));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task InlineOverflowCannotSpendAnotherThreadsBudgetAndWaitingCanBeCancelled()
    {
        var rows = new List<object>();
        foreach (var name in new[] { "one", "two" })
        {
            rows.Add(new { id = name, text = name });
            rows.AddRange(Enumerable.Range(1, 7).Select(n => new { id = name + n, text = name + n, parent = name }));
        }
        var json = Response(rows);
        foreach (var replies in new[] { 0, 2, 5 })
        {
            var filtered = LocalVideoComments.Parse(json, Id, Top with { RepliesPerThread = replies });
            Assert.True(filtered.Limited);
            Assert.Equal(2 + 2 * replies, filtered.Count);
            Assert.Equal(Enumerable.Repeat<int?>(1, replies).Concat(Enumerable.Repeat<int?>(2 + replies, replies)),
                filtered.Entries.Select(row => row.ReplyTo).Where(n => n.HasValue));
        }
        var job = DownloadPreparation.PrepareVideo(Video(), QualityPreset.Find("best"), PreferredVideoContainer.Auto,
            media: Stage3OReplay.Plan(Top), hasExplicitMedia: true);
        job.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(job, new AppSettings().LegacyArguments);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var reader = new LocalVideoComments(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            await release.Task.WaitAsync(token);
            return new(0, [json], [], TimeSpan.Zero);
        });
        var active = reader.FetchAsync(job, default);
        using var cancel = new CancellationTokenSource();
        var queued = reader.FetchAsync(job, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        release.SetResult();
        Assert.Equal(6, (await active).Count);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void AllLanguagesExplainTheLimitsAndRequestedOrder()
    {
        var catalog = new Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("CommentOptions.")).ToArray();
        Assert.Equal(9, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.False(string.IsNullOrWhiteSpace(resources[key])));
            Assert.Contains("25", string.Format(resources["CommentOptions.Summary"], "order", 2, 25));
        }
    }

    internal static VideoMetadata Video() => new() { Id = Id, Title = "Controlled", WebpageUrl = Url,
        Availability = "public", ExtractorKey = "Youtube", LiveStatus = "not_live" };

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
