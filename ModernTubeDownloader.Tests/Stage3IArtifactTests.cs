using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3IArtifactTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Id = "mtd3i000001";

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public async Task CommentsUseAnAllowlistAndByteAndItemLimits()
    {
        var root = new { id = "C1", text = "Zażółć 😀\nDruga linia", timestamp = 123456L, parent = "root",
            author = "PRIVATE_ACCOUNT", author_url = "https://example.test/PRIVATE_PROFILE",
            nested = new { cookies = "PRIVATE_COOKIE", formats = new[] { "https://example.test/PRIVATE_STREAM" } } };
        var reply = new { id = "C2", text = "Odpowiedź", parent = "C1", author_thumbnail = "PRIVATE_AVATAR" };
        var comments = LocalVideoComments.Parse(Response(new object[] { root, reply, root }), Id);
        Assert.Equal("unknown", comments.Status);
        Assert.Equal(2, comments.Count);
        Assert.Equal("Zażółć 😀\nDruga linia", comments.Entries[0].Text);
        Assert.Equal(123456, comments.Entries[0].Timestamp);
        Assert.Null(comments.Entries[1].Timestamp);
        Assert.Equal(1, comments.Entries[1].ReplyTo);
        var payload = DownloadOutputArtifacts.PublicJson(Item(), null, comments);
        Assert.DoesNotContain("PRIVATE_", payload);
        Assert.DoesNotContain("C1", payload);
        using (var json = JsonDocument.Parse(payload))
            Assert.Equal(2, json.RootElement.GetProperty("comments").GetProperty("count").GetInt32());
        var limitedCount = LocalVideoComments.Parse(Response(Enumerable.Range(0, 105).Select(n => new { id = n.ToString(), text = "short" })), Id);
        Assert.Equal(100, limitedCount.Count);
        Assert.True(limitedCount.Limited);
        // The native capture fits. The escaped public JSON has a different byte budget.
        var budget = "[" + string.Join(',', Enumerable.Range(0, 100).Select(n => "{\"id\":\"" + n + "\",\"text\":\"" +
            new string('ą', 8000) + "\"}")) + "]";
        var limitedBytes = LocalVideoComments.Parse(ResponseRaw(budget), Id);
        Assert.InRange(limitedBytes.Count, 1, 99);
        Assert.True(limitedBytes.Limited);
        using (var json = JsonDocument.Parse(DownloadOutputArtifacts.PublicJson(Item(), null, limitedBytes)))
            Assert.True(Encoding.UTF8.GetByteCount(json.RootElement.GetProperty("comments").GetRawText()) <= LocalVideoComments.MaximumBytes);
        Assert.Equal("complete", LocalVideoComments.Parse(Response(Array.Empty<object>(), 0), Id).Status);
        Assert.Equal("disabled", LocalVideoComments.Parse(Response(null), Id).Status);
        Assert.Equal("failed", LocalVideoComments.Parse(Response(null), "wrong-id").Status);
        Assert.Equal("unknown", LocalVideoComments.Parse(Response(null).Replace(",\"comments\":null", ""), Id).Status);

        var metadata = YtDlpMetadataReader.ReadVideo(["""{"id":"fixture","comments":[{"text":"PRIVATE_BODY"}],"unknown":{"comments":[{"text":"PRIVATE_NESTED"}],"supported":true}}"""],
            Item().SourceUrl);
        Assert.DoesNotContain("PRIVATE_", metadata.RawJson);
        Assert.Contains("supported", metadata.RawJson);
        Assert.DoesNotContain("\"comments\"", DownloadOutputArtifacts.PublicJson(Item(), metadata));

        var invalid = new LocalVideoComments((_, _) => Task.FromResult<ProcessRunResult?>(new(0, ["{"], [], TimeSpan.Zero)));
        Assert.Equal("failed", (await invalid.FetchAsync(Item(), default)).Status);
        var slow = new LocalVideoComments(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        }, timeout: TimeSpan.FromMilliseconds(20));
        Assert.Equal("timedOut", (await slow.FetchAsync(Item(), default)).Status);
        var unsupported = Item(); unsupported.SourceUrl = "https://example.test/video";
        Assert.Equal("unsupported", (await invalid.FetchAsync(unsupported, default)).Status);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new LocalVideoComments((_, token) => { cancel.Cancel(); return Task.FromCanceled<ProcessRunResult?>(token); })
                .FetchAsync(Item(), cancel.Token));
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public async Task PublishedPublicVODJsonIncludesOnlyApprovedComments()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3i-companions-");
        try
        {
            var paths = AppPaths.Create(Path.Combine(directory.FullName, "profile")); paths.EnsureCreated();
            var publisher = new DownloadArtifactPublisher(paths, null);
            var work = Directory.CreateDirectory(Path.Combine(directory.FullName, "work")).FullName;
            var user = Directory.CreateDirectory(Path.Combine(directory.FullName, "output")).FullName;
            var media = Path.Combine(work, "fixture.mp4");
            await File.WriteAllTextAsync(media, "fixture");
            foreach (var choice in new[] { true, false })
            {
                var name = choice ? "positive" : "negative";
                var item = Item();
                var comments = choice ? LocalVideoComments.Parse(Response(new[]
                {
                    new { id = "nid", text = "Komentarz 😀\nDruga linia", author = "TEST_PRIVATE_ACCOUNT" }
                }), Id) : null;
                var inputs = await DownloadOutputArtifacts.PrepareAsync(item, new(Metadata: true) { Comments = choice },
                    false, new() { Uploader = "public fixture" }, work, media, [], default, comments);
                var published = await publisher.PublishAsync(item, work, user, name + ".mp4", inputs,
                    false, Settings.FileConflictBehavior.Fail, default);
                var jsonArtifact = Assert.Single(published, row => row.Kind == DownloadArtifactKind.Metadata);
                var actual = await File.ReadAllTextAsync(jsonArtifact.Path!);
                Assert.DoesNotContain("TEST_PRIVATE_ACCOUNT", actual);
                using var document = JsonDocument.Parse(actual);
                Assert.Equal(choice, document.RootElement.TryGetProperty("comments", out var section));
                if (choice) Assert.Equal("Komentarz 😀\nDruga linia", section.GetProperty("entries")[0].GetProperty("text").GetString());
                Assert.Equal(Digest(Encoding.UTF8.GetBytes(actual)), jsonArtifact.Sha256);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public async Task MetadataRetryReusesTheCanonicalPublicationAndPreservesAnUnownedFile()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3i-retry-");
        try
        {
            var profile = AppPaths.Create(Path.Combine(directory.FullName, "profile")); profile.EnsureCreated();
            var work = Directory.CreateDirectory(Path.Combine(directory.FullName, "work")).FullName;
            var outputDirectory = Directory.CreateDirectory(Path.Combine(directory.FullName, "output")).FullName;
            var source = Path.Combine(work, "test.mp4");
            await File.WriteAllTextAsync(source, "verified fixture bytes");
            var item = Item();
            var publisher = new DownloadArtifactPublisher(profile, null);
            var published = await publisher.PublishAsync(item, work, outputDirectory, "video.mp4",
                [new(DownloadArtifactKind.PrimaryMedia, "mp4", source, true), new(DownloadArtifactKind.Metadata, "json", null)],
                false, Settings.FileConflictBehavior.Fail, default);
            item.FinalFile = published.Single(row => row.Kind == DownloadArtifactKind.PrimaryMedia).Path;
            var outside = Path.Combine(outputDirectory, "unrelated.json");
            await File.WriteAllTextAsync(outside, "unrelated");
            var calls = 0;
            async Task Prepare(string path, CancellationToken token)
            {
                calls++;
                await AtomicJsonFile.WriteRawJsonAsync(path, DownloadOutputArtifacts.PublicJson(item, null,
                    LocalVideoComments.Parse(Response(new[] { new { id = "1", text = "Śnieg 😀" } }), Id)), token);
            }
            await Assert.ThrowsAsync<IOException>(() => publisher.RetryMetadataAsync(item,
                (_, _) => throw new IOException("injected fixture write failure"), default));
            Assert.Equal("verified fixture bytes", await File.ReadAllTextAsync(item.FinalFile!));
            var retry = await publisher.RetryMetadataAsync(item, Prepare, default);
            Assert.Equal(1, calls);
            var saved = Assert.Single(retry, row => row.Kind == DownloadArtifactKind.Metadata);
            Assert.Equal(DownloadArtifactState.Published, saved.State);
            Assert.Equal(saved.Sha256, Digest(await File.ReadAllBytesAsync(saved.Path!)));
            Assert.Equal("unrelated", await File.ReadAllTextAsync(outside));
            Assert.Equal(retry, await publisher.RetryMetadataAsync(item, Prepare, default));
            Assert.Equal(1, calls);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public async Task ApprovedBatchRowsFreezeTheCommentChoiceAndRemainIndependent()
    {
        var directory = Directory.CreateTempSubdirectory("mtd-3i-batch-");
        try
        {
            using var services = await CreateServicesAsync(directory.FullName, CoreTests.FakeToolPath());
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var token = deadline.Token;
            var preset = await services.DownloadPresets.SaveAsync(null, "Comment sidecar", new(Media:
                new YtDlpMediaIntent(Output: new(Metadata: true) { Comments = true })), token);
            var rows = await services.LocalSearch.SearchBatchAsync("? Stage 3H new", token);
            var selection = new PlaylistSelection(rows, requireChecks: false, isSearch: true);
            selection.Set(0, true); selection.Set(1, true);
            var session = await services.Batch.ImportApprovedSearchAsync(selection, QualityPreset.Find("best"),
                PreferredVideoContainer.Auto, 1, token);
            var resolved = services.Batch.PreviewNamedPreset(session, preset);
            await services.Batch.SetNamedPresetAsync(session, preset, resolved, token);
            await services.Batch.StartAsync(session).WaitAsync(token);
            var first = session.Entries[0].Id;
            Assert.Equal(1, await services.Batch.AddReadyAsync(session, new HashSet<Guid> { first }, token));
            var job = Assert.Single(services.Queue.Snapshot());
            Assert.Equal("mtd3h000004", job.ExpectedYoutubeMediaId);
            var snapshot = YtDlpJobOptions.Read(job, services.Settings.Current.LegacyArguments);
            Assert.True(snapshot?.Media?.Output?.Comments);
            await services.DownloadPresets.SaveAsync(preset.Id, preset.Name, new(Media: new(Output: new(Metadata: true)
                { Comments = false })), token);
            Assert.True(YtDlpJobOptions.Read(job, services.Settings.Current.LegacyArguments)?.Media?.Output?.Comments);
            Assert.Empty(services.History.Snapshot());
            await services.ShutdownAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3I")]
    public void CommentChoiceFreezesWithoutChangingOldPlans()
    {
        var legacy = new Settings.AppSettings().LegacyArguments;
        var item = Item();
        Assert.Throws<ArgumentException>(() => YtDlpOutputPolicy.Freeze(new() { Comments = true }));
        foreach (var choice in new bool?[] { null, false, true })
        {
            item.MediaIntent = new(Output: new(Metadata: true) { Comments = choice });
            item.YtDlpOptionSnapshot = YtDlpJobOptions.Capture(item, legacy);
            item.MediaIntent = new(Output: new(Metadata: false));
            var snapshot = YtDlpJobOptions.Read(item, legacy);
            Assert.Equal(choice is null ? 4 : 10, snapshot!.SchemaVersion);
            Assert.Equal(choice, snapshot.Media?.Output?.Comments);
        }
        var old = item.YtDlpOptionSnapshot!.Value.GetRawText().Replace("\"schemaVersion\": 10", "\"schemaVersion\": 4");
        using var changed = JsonDocument.Parse(old);
        item.YtDlpOptionSnapshot = changed.RootElement.Clone();
        Assert.Throws<YtDlpJobOptionException>(() => YtDlpJobOptions.Read(item, legacy));
    }

    [Fact]
    [Trait("Fixture", "Stage3IOnline")]
    public async Task RealPublicCommentsThroughTypedApplicationRunner()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3I_YTDLP") is not { Length: > 0 } ytDlp)
        {
            output.WriteLine("Set MTD_STAGE3I_YTDLP to the reviewed runtime for this opt-in qualification.");
            return;
        }
        var directory = Directory.CreateTempSubdirectory("mtd-3i-online-");
        try
        {
            using var services = await CreateServicesAsync(directory.FullName, ytDlp);
            var runner = new YtDlpProcessRunner(new(new NullAppLogger()), services.Tools, new NullAppLogger());
            var comments = await new LocalVideoComments(runner.ReadLocalCommentsAsync)
                .FetchAsync(new() { VideoId = "YE7VzlLtp-4", SourceUrl = "https://www.youtube.com/watch?v=YE7VzlLtp-4" }, default);
            output.WriteLine($"status={comments.Status}; rows={comments.Count}; replies={comments.Entries.Count(row => row.ReplyTo is not null)}; utf8={JsonSerializer.SerializeToUtf8Bytes(comments, JsonDefaults.Options).Length}");
            Assert.InRange(comments.Count, 1, 100);
            Assert.InRange(JsonSerializer.SerializeToUtf8Bytes(comments, JsonDefaults.Options).Length, 1, LocalVideoComments.MaximumBytes);
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            await services.ShutdownAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    [Trait("Fixture", "Stage3IMkv")]
    public async Task LocalExpertMkvRetainsStreamsChaptersAndAttachmentsAndVerifiesCleanBytes()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3I_FFMPEG") is not { Length: > 0 } ffmpeg ||
            Environment.GetEnvironmentVariable("MTD_STAGE3I_FFPROBE") is not { Length: > 0 } ffprobe)
        {
            output.WriteLine("Set MTD_STAGE3I_FFMPEG and MTD_STAGE3I_FFPROBE for this opt-in qualification.");
            return;
        }
        var directory = Directory.CreateTempSubdirectory("mtd-3i-mkv-");
        try
        {
            var root = directory.FullName;
            using var services = await CreateServicesAsync(Path.Combine(root, "profile"), CoreTests.FakeToolPath(), ffmpeg, ffprobe);
            var source = Path.Combine(root, "fixture.mkv");
            var subtitle = Path.Combine(root, "subtitle.srt");
            await File.WriteAllTextAsync(subtitle, "1\n00:00:00,000 --> 00:00:00,250\nZażółć 😀\n");
            var chapters = Path.Combine(root, "chapters.txt");
            await File.WriteAllTextAsync(chapters, ";FFMETADATA1\ntitle=Meta fixture\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=500\ntitle=Chapter\n");
            var foreign = Path.Combine(root, "foreign.txt");
            await File.WriteAllTextAsync(foreign, "preserve foreign attachment");
            await Tool(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "color=s=96x64:d=0.5",
                "-f", "lavfi", "-i", "sine=frequency=210:duration=0.5", "-i", subtitle, "-i", chapters,
                "-map", "0:v", "-map", "1:a", "-map", "2:s", "-map_metadata", "3", "-map_chapters", "3",
                "-c:v", "libx264", "-c:a", "aac", "-c:s", "srt", "-disposition:a:0", "default",
                "-disposition:s:0", "forced", "-attach", foreign, "-metadata:s:t:0", "filename=foreign.txt",
                "-metadata:s:t:0", "mimetype=text/plain", source]);
            var fileBefore = Digest(await File.ReadAllBytesAsync(source));
            var json = Path.Combine(root, "input.json");
            await File.WriteAllTextAsync(json, """{"title":"Zielony 😀","duration":0.5,"upload_date":"20261216","comments":[{"text":"FIXTURE_PRIVATE"}],"headers":{"token":"FIXTURE_PRIVATE"},"uploader":"A","webpage_url":"https://example.test/FIXTURE_PRIVATE"}""");
            var outputFolder = Directory.CreateDirectory(Path.Combine(root, "out")).FullName;
            var expert = new YtDlpExpertService(services.Paths, services.Tools);
            var copied = await expert.RunMkvAsync(await expert.PrepareMkvAsync(source, outputFolder, false, null, default), default);
            Assert.Equal(fileBefore, Digest(await File.ReadAllBytesAsync(copied)));
            var plan = await expert.PrepareMkvAsync(source, outputFolder, true, json, default);
            using (var cancel = new CancellationTokenSource())
            {
                var running = expert.RunMkvAsync(plan, cancel.Token);
                var workspace = Path.Combine(services.Paths.RootDirectory, "expert-results");
                using var observe = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!running.IsCompleted && (!Directory.Exists(workspace) ||
                    !Directory.EnumerateFiles(workspace, "payload.json", SearchOption.AllDirectories).Any()))
                    await Task.Delay(1, observe.Token);
                Assert.False(running.IsCompleted, "The fixture must reach its owned attachment workspace while still running.");
                cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
                Assert.False(File.Exists(plan.Destination));
            }
            await File.WriteAllTextAsync(plan.Destination, "foreign destination after review");
            await Assert.ThrowsAsync<IOException>(() => expert.RunMkvAsync(plan, default));
            Assert.Equal("foreign destination after review", await File.ReadAllTextAsync(plan.Destination));
            File.Delete(plan.Destination);
            var qualified = await expert.RunMkvAsync(plan, default);
            await Assert.ThrowsAsync<IOException>(() => expert.RunMkvAsync(plan, default));
            var mp4 = Path.ChangeExtension(source, "mp4");
            await Tool(ffmpeg, ["-v", "error", "-i", source, "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", mp4]);
            await Assert.ThrowsAsync<InvalidDataException>(() => expert.PrepareMkvAsync(mp4, outputFolder, true, null, default));
            var disguised = Path.Combine(root, "mp4-with-mkv-extension.mkv");
            File.Copy(mp4, disguised);
            await Assert.ThrowsAsync<InvalidDataException>(() => expert.PrepareMkvAsync(disguised, outputFolder, true, null, default));
            var moved = Path.Combine(root, "moved.mkv");
            File.Move(qualified, moved);
            await Assert.ThrowsAsync<IOException>(() => expert.PrepareMkvAsync(moved, outputFolder, true, null, default));
            var extracted = Path.Combine(root, "exported.json");
            var preserved = Path.Combine(root, "preserved.txt");
            await Tool(ffmpeg, ["-v", "error", "-dump_attachment:t:0", preserved, "-dump_attachment:t:1", extracted,
                "-i", moved, "-t", "0", "-f", "null", "-"]);
            var bytes = await File.ReadAllBytesAsync(extracted);
            Assert.Equal(Digest(Encoding.UTF8.GetBytes(plan.Json!)), Digest(bytes));
            Assert.Equal(await File.ReadAllTextAsync(foreign), await File.ReadAllTextAsync(preserved));
            Assert.DoesNotContain("FIXTURE_PRIVATE", Encoding.UTF8.GetString(bytes));
            Assert.Equal(fileBefore, Digest(await File.ReadAllBytesAsync(source)));
            using var result = JsonDocument.Parse(await Tool(ffprobe, ["-v", "error", "-show_streams", "-show_chapters", "-of", "json", moved]));
            Assert.Single(result.RootElement.GetProperty("chapters").EnumerateArray());
            var streams = result.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            Assert.Equal(new[] { "video", "audio", "subtitle", "attachment", "attachment" },
                streams.Select(s => s.GetProperty("codec_type").GetString()));
            Assert.Equal(1, streams[1].GetProperty("disposition").GetProperty("default").GetInt32());
            Assert.Equal(1, streams[2].GetProperty("disposition").GetProperty("forced").GetInt32());
            Assert.Equal("mtd-metadata.json", streams[4].GetProperty("tags").GetProperty("filename").GetString());
            Assert.Equal("application/json", streams[4].GetProperty("tags").GetProperty("mimetype").GetString());
            Assert.Empty(services.History.Snapshot());
            Assert.Empty(services.Queue.Snapshot());
            Assert.False(Directory.Exists(Path.Combine(services.Paths.RootDirectory, "download-archives")));
            output.WriteLine($"attachment_bytes={bytes.Length}; sha256={Digest(bytes)}; retained_streams=4; chapters=1");
            await services.ShutdownAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task<string> Tool(string path, IReadOnlyList<string> args)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(new(path, args), deadline.Token);
        Assert.True(result.IsSuccess, result.StandardErrorText);
        return result.StandardOutputText;
    }

    private static async Task<AppServices> CreateServicesAsync(string directory, string ytDlp, string? ffmpeg = null, string? ffprobe = null)
    {
        var paths = AppPaths.Create(directory); paths.EnsureCreated();
        var settings = new SettingsService(paths, new NullAppLogger()); await settings.LoadAsync();
        settings.Current.QueuePaused = true;
        settings.Current.EnableWebRemote = false;
        settings.Current.Updates.AutomaticChecks = false;
        settings.Current.TemporaryDirectory = Path.Combine(directory, "work");
        settings.Current.FinalOutputDirectory = Path.Combine(directory, "output");
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = settings.Current.UseCustomDeno = true;
        settings.Current.CustomYtDlpPath = ytDlp;
        settings.Current.CustomFfmpegPath = ffmpeg ?? CoreTests.FakeToolPath();
        settings.Current.CustomFfprobePath = ffprobe ?? CoreTests.FakeToolPath();
        var fake = Directory.CreateDirectory(Path.Combine(directory, "fake")).FullName;
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "ModernTubeDownloader.FakeTool.*"))
            File.Copy(file, Path.Combine(fake, Path.GetFileName(file)));
        settings.Current.CustomDenoPath = Path.Combine(fake, "deno.exe");
        File.Copy(CoreTests.FakeToolPath(), settings.Current.CustomDenoPath);
        await settings.SaveAsync();
        var services = AppServices.Create(paths);
        await services.Tools.Initialization;
        return services;
    }

    private static DownloadQueueItem Item() => new() { VideoId = Id, SourceUrl = LocalVodSearch.YoutubeUrl(Id), Title = "Fixture" };
    private static string Response(object? comments, int? count = null) =>
        JsonSerializer.Serialize(new { extractor_key = "Youtube", id = Id, webpage_url = Item().SourceUrl, comment_count = count, comments });
    private static string ResponseRaw(string rows) => Response(null).Replace("\"comments\":null", "\"comments\":" + rows);
    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
