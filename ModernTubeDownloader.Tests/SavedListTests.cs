using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed class SavedListTests(ITestOutputHelper output)
{
    private const string Url = "https://www.youtube.com/playlist?list=PL9876543210";
    private const string Channel = "https://www.youtube.com/channel/UC1234567890123456789012";
    private const string A = "A1234567890", B = "B1234567890", C = "C1234567890", D = "D1234567890";
    private static SavedListItem Item(string id) => new(id, "Title", PublicVod: true);

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Lab : IAsyncDisposable
    {
        internal readonly Clock Clock = new();
        internal readonly AppPaths Paths = AppPaths.Create(Path.Combine(Path.GetTempPath(), "mtd-lists-" + Guid.NewGuid().ToString("N")));
        internal readonly HistoryService History;
        internal readonly SettingsService Settings;
        internal readonly DownloadQueueService Queue;
        internal readonly DownloadArchiveService Archives;
        internal readonly DownloadPresetLibrary Presets;
        internal readonly BatchImportService Batch;
        internal SavedListItem[] Entries = [Item(A), Item(B)];
        internal SavedListReader? Intercept;
        internal Func<string, CancellationToken, Task<bool>>? Verify;
        internal int Calls;
        internal SavedListService Service;
        internal Lab()
        {
            Paths.EnsureCreated();
            var logger = new NullAppLogger();
            Settings = new(Paths, logger);
            Settings.Current.FinalOutputDirectory = Path.Combine(Paths.RootDirectory, "output");
            Directory.CreateDirectory(Settings.Current.FinalOutputDirectory);
            Settings.Current.TemporaryDirectory = Path.Combine(Paths.RootDirectory, "working");
            Queue = new(new QueuePersistenceService(Paths, logger), logger, Settings);
            History = new(Paths, logger);
            Presets = new(Paths);
            Archives = new(Paths);
            Batch = new(new BatchSessionStore(Path.Combine(Paths.RootDirectory, "Batch")),
                (_, _) => throw new InvalidOperationException("Unexpected analysis."), Queue, Settings, logger);
            Service = Open();
        }

        internal SavedListService Open() => new(Paths, Settings, Presets, Queue, History, Archives, Batch,
            new NullAppLogger(), (url, prefix, count, token) =>
            {
                Calls++;
                if (Intercept is not null) return Intercept(url, prefix, count, token);
                return Task.FromResult(new SavedListPage("Source", Entries.Skip(prefix.Count).Take(count).ToArray(),
                    Entries.Length, prefix.Count + count < Entries.Length, Entries.ElementAtOrDefault(prefix.Count + count)));
            }, Clock, () => .5, (id, token) => Verify?.Invoke(id, token) ?? Task.FromResult(false));

        internal async Task<Guid> BaselineAsync(SavedListOptions? options = null)
        {
            var id = (await Service.SaveAsync(Url, options ?? new())).Id;
            var first = await Service.RefreshAsync(id);
            Assert.Equal(SavedListStatus.Baseline, first.Source.Status);
            Assert.All(first.Rows, row => Assert.False(row.Change.HasFlag(SavedListChange.Added)));
            Assert.Empty(Queue.Snapshot());
            return id;
        }

        internal async Task<SavedListSource> EnableAsync(Guid id, bool auto = false)
        {
            var options = new SavedListOptions(IntervalMinutes: 15, Enabled: true, AutoAdd: auto, AutoLimit: 1);
            if (auto) options = options with { Approval = await Service.PreviewAsync(id, options) };
            return await Service.ConfigureAsync(id, options);
        }

        internal async Task RestartAsync()
        {
            await Service.StopAsync();
            Service.Dispose();
            Service = Open();
        }

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync();
            Service.Dispose();
            await Batch.StopAsync();
            Batch.Dispose();
            await Settings.SaveAsync();
            Directory.Delete(Paths.RootDirectory, true);
        }
    }

    [Fact]
    public async Task ReconcileOccurrencesAvailabilityAndReturnNeverDeleteLocalFiles()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        lab.Entries = [Item(B) with { Title = "Rename" }, Item(C), Item(C), Item(A) with { Unavailable = true, PublicVod = false }];
        var first = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListChange.Renamed | SavedListChange.Moved, first.Rows[0].Change);
        Assert.Equal([1, 2], first.Rows.Where(row => row.MediaId == C).Select(row => row.Occurrence));
        Assert.All(first.Rows.Where(row => row.MediaId == C), row =>
        {
            Assert.True(row.Change.HasFlag(SavedListChange.Ambiguous));
            Assert.False(row.CanPrepare);
        });
        Assert.True(first.Rows[3].Change.HasFlag(SavedListChange.Unavailable));
        var local = Path.Combine(lab.Paths.RootDirectory, "media.mp4");
        await File.WriteAllTextAsync(local, "synthetic");
        await lab.History.AddAsync(new(Guid.NewGuid(), "Title", LocalVodSearch.YoutubeUrl(A), A, "", "best",
            local, DateTimeOffset.Now, "Completed", FileSizeBytes: new FileInfo(local).Length));
        lab.Entries = [Item(B)];
        var removed = await lab.Service.RefreshAsync(id);
        var gone = Assert.Single(removed.Rows, row => row.MediaId == A);
        Assert.Equal(SavedListChange.Removed, gone.Change);
        Assert.Equal(SavedListLocal.History | SavedListLocal.Present, gone.Local);
        Assert.False(gone.CanPrepare);
        Assert.Equal("synthetic", await File.ReadAllTextAsync(local));
        await lab.Service.RefreshAsync(id);
        await lab.RestartAsync();
        lab.Entries = [Item(A), Item(B)];
        Assert.Equal(SavedListChange.Returned, (await lab.Service.RefreshAsync(id)).Rows[0].Change);
        Assert.All((await lab.Service.RefreshAsync(id)).Rows, row => Assert.Equal(SavedListChange.None, row.Change));
    }

    [Fact]
    public async Task HistoryMoveRelinkAndArchiveRecheckBeforeSelectivePausedBatch()
    {
        await using var lab = new Lab();
        var preset = await lab.Presets.SaveAsync(null, "Selected", new(Quality: "best"));
        var id = await lab.BaselineAsync(new(PresetId: preset.Id));
        var media = Path.Combine(lab.Paths.RootDirectory, "media.mp4");
        var moved = Path.Combine(lab.Paths.RootDirectory, "moved.mp4");
        await File.WriteAllTextAsync(media, "verified");
        var sha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(media)));
        await lab.History.AddAsync(new DownloadHistoryEntry(Guid.NewGuid(), "Title", LocalVodSearch.YoutubeUrl(A), A,
            "", "best", media, DateTimeOffset.Now, "Completed", FileSizeBytes: new FileInfo(media).Length) { FileSha256 = sha });
        File.Move(media, moved);
        var review = await lab.Service.ReviewAsync(id);
        Assert.True(review.Rows[0].Local.HasFlag(SavedListLocal.Missing));
        await lab.History.RelocatePathsAsync(new Dictionary<string, string> { [media] = moved });
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.PrepareAsync(review, new HashSet<int> { 1 }));
        Assert.True((await lab.Service.ReviewAsync(id)).Rows[0].Local.HasFlag(SavedListLocal.Present));
        await File.WriteAllTextAsync(moved, "modified");
        Assert.True((await lab.Service.ReviewAsync(id)).Rows[0].Local.HasFlag(SavedListLocal.Unconfirmed));
        var selection = new HashSet<int> { 2 };
        var prepared = await lab.Service.PrepareAsync(review, selection);
        Assert.True(prepared.Paused);
        Assert.Equal("Selected", prepared.PreparedPreset!.Name);
        Assert.Equal(B, Assert.Single(prepared.Snapshot()).ExpectedYoutubeMediaId);
        Assert.Equal(prepared.Id, (await lab.Service.PrepareAsync(review, selection)).Id);
        await lab.Archives.RecordAsync(new("default", new("youtube", B), Guid.NewGuid()), default);
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.PrepareAsync(review, selection));
        Assert.True((await lab.Service.ReviewAsync(id)).Rows[1].Local.HasFlag(SavedListLocal.Archived));
        Assert.Empty(lab.Queue.Snapshot());
    }

    [Fact]
    public async Task InterruptedFiftyThousandRowsKeepTheCompleteCheckpointAndResume()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync(new(MaxItems: 49_500));
        lab.Entries = Enumerable.Range(1, 50_000).Select(i => Item($"X{i:D10}")).ToArray();
        var start = Stopwatch.StartNew();
        var before = GC.GetTotalAllocatedBytes(true);
        var writes = new List<long>();
        StoreWriteTrace.Observer = (file, bytes) =>
        {
            if (file == "saved-lists.json") writes.Add(bytes);
        };
        var review = await lab.Service.RefreshAsync(id);
        Assert.Equal(49_500, review.Source.Progress);
        Assert.Equal(SavedListStatus.Partial, review.Source.Status);
        Assert.Equal([A, B], review.Rows.Select(r => r.MediaId));
        Assert.All(review.Rows, row => Assert.Equal(SavedListChange.None, row.Change));
        await lab.RestartAsync();
        Assert.Equal(49_500, (await lab.Service.ReviewAsync(id)).Source.Progress);
        var calls = lab.Calls;
        var complete = await lab.Service.RefreshAsync(id);
        Assert.Equal(1, lab.Calls - calls);
        Assert.Equal(50_000, complete.Source.Progress);
        Assert.Equal(50_000, complete.Rows.Count(r => r.Change == SavedListChange.Added));
        Assert.Equal(2, complete.Rows.Count(r => r.Change == SavedListChange.Removed));
        StoreWriteTrace.Observer = null;
        Assert.Equal(2, writes.Count);
        output.WriteLine($"partial + restart + complete: {start.Elapsed.TotalMilliseconds:F1} ms, " +
            $"{GC.GetTotalAllocatedBytes(true) - before} B process allocations, {lab.Calls - 1} pages, " +
            $"{writes.Count} writes ({writes.Sum()} B), " +
            $"{new FileInfo(Path.Combine(lab.Paths.RootDirectory, "saved-lists.json")).Length} B document.");
    }

    [Fact]
    public async Task ChangedLookaheadAfterRestartRejectsMixedPagesAndBackupExcludesPartialWork()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync(new(MaxItems: 4));
        lab.Entries = [Item(A), Item(B), Item(C), Item(D), Item("E1234567890")];
        var first = await lab.Service.RefreshAsync(id);
        Assert.Equal("E1234567890", first.Source.Lookahead?.MediaId);
        var portable = SavedListService.ValidateImport(await SavedListService.ReadDocumentAsync(lab.Paths));
        Assert.Null(Assert.Single(portable.Sources).Lookahead);
        await lab.RestartAsync();
        lab.Entries = [Item(A), Item("X1234567890"), Item(B), Item(D), Item(C)];
        var changed = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.Partial, changed.Source.Status);
        Assert.Null(changed.Source.Pending);
        Assert.Equal([A, B], changed.Rows.Select(row => row.MediaId));
        await lab.Service.RefreshAsync(id);
        var finished = await lab.Service.RefreshAsync(id);
        Assert.Equal(lab.Entries.Select(row => row.MediaId), finished.Rows.Select(row => row.MediaId));
    }

    [Fact]
    public async Task CorruptArchiveDefersObservationAndRetryPublishesTheOriginalDiffOnce()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        await lab.EnableAsync(id, true);
        var notified = 0;
        lab.Service.Notified += (_, changes) => notified += changes;
        lab.Entries = [Item(A), Item(B), Item(C)];
        var folder = Directory.CreateDirectory(Path.Combine(lab.Paths.RootDirectory, "download-archives"));
        var archive = Path.Combine(folder.FullName, "default.json");
        await File.WriteAllTextAsync(archive, "{");
        lab.Clock.Now += TimeSpan.FromDays(1);
        var failure = await lab.Service.CheckDueAsync(id);
        Assert.Equal(SavedListStatus.Failed, failure!.Source.Status);
        Assert.Equal([A, B], failure.Source.Current!.Select(item => item.MediaId));
        Assert.True(failure.Source.NextAttempt > lab.Clock.Now);
        Assert.Empty(lab.Queue.Snapshot());
        Assert.Equal(0, notified);
        await File.WriteAllTextAsync(archive, """{"schema":1,"entries":[]}""");
        lab.Clock.Now += TimeSpan.FromDays(1);
        await lab.Service.CheckDueAsync(id);
        Assert.Equal(C, Assert.Single(lab.Queue.Snapshot()).VideoId);
        Assert.Equal(1, notified);
    }

    [Fact]
    public async Task FailedCheckpointDoesNotStarveTheSecondWatch()
    {
        await using var lab = new Lab();
        var first = await lab.BaselineAsync();
        var second = (await lab.Service.SaveAsync(Channel, new())).Id;
        await lab.Service.RefreshAsync(second);
        await lab.EnableAsync(first);
        await lab.EnableAsync(second);
        lab.Clock.Now += TimeSpan.FromDays(1);
        var attempts = 0;
        var notified = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        lab.Service.Notified += (source, _) => notified.TrySetResult(source.Id);
        lab.Intercept = (url, _, _, _) =>
        {
            if (url == Url) attempts++;
            return Task.FromResult(new SavedListPage(url == Url ? new string('X', 161) : "Second",
                [Item(A), Item(B), Item(C)], 3, false));
        };
        lab.Service.Start();
        Assert.Equal(second, await notified.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await lab.Service.StopAsync();
        Assert.Equal(1, attempts);
        Assert.Equal([A, B], (await lab.Service.ReadAsync()).Single(item => item.Id == first).Current!.Select(row => row.MediaId));
    }

    [Fact]
    public async Task ExistingFileWithoutSizeOrDigestIsUnconfirmed()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        var file = Path.Combine(lab.Paths.RootDirectory, "unknown.mp4");
        await File.WriteAllTextAsync(file, "unknown");
        await lab.History.AddAsync(new(Guid.NewGuid(), "History", LocalVodSearch.YoutubeUrl(A), A, "", "best",
            file, DateTimeOffset.Now, "Completed"));
        lab.Queue.Add(new() { SourceUrl = LocalVodSearch.YoutubeUrl(B), VideoId = B, Title = "Completed",
            Status = DownloadStatus.Completed, FinalFile = file });
        await lab.Queue.SaveAsync();
        Assert.All((await lab.Service.ReviewAsync(id)).Rows, row => Assert.True(row.Local.HasFlag(SavedListLocal.Unconfirmed)));
    }

    [Fact]
    public async Task MoreThanFiftyThousandCannotProduceAnIncompleteReplacement()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync(new(MaxItems: 50_000));
        lab.Entries = Enumerable.Range(1, 50_001).Select(i => Item($"X{i:D10}")).ToArray();
        var partial = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.Partial, partial.Source.Status);
        Assert.Equal(50_000, partial.Source.Progress);
        Assert.Equal([A, B], partial.Rows.Select(row => row.MediaId));
        await lab.RestartAsync();
        lab.Entries = [Item(A), Item(B)];
        var all = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.Complete, all.Source.Status);
        Assert.All(all.Rows, row => Assert.Equal(SavedListChange.None, row.Change));
    }

    [Fact]
    public async Task UnrelatedSourceOrStaleApprovalCannotAuthorizeAdmission()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        var channel = await lab.Service.SaveAsync(Channel, new());
        await lab.Service.RefreshAsync(channel.Id);
        var options = new SavedListOptions(Enabled: true, AutoAdd: true);
        options = options with { Approval = await lab.Service.PreviewAsync(id, options) };
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.ConfigureAsync(channel.Id, options));
        await lab.Service.RefreshAsync(id);
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.ConfigureAsync(id, options));
        await lab.EnableAsync(id, true);
        lab.Settings.Current.FinalOutputDirectory = Path.Combine(lab.Paths.RootDirectory, "changed");
        lab.Entries = [Item(A), Item(B), Item(C)];
        lab.Clock.Now += TimeSpan.FromDays(1);
        Assert.Equal(SavedListStatus.Failed, (await lab.Service.CheckDueAsync(id))!.Source.Status);
        Assert.Empty(lab.Queue.Snapshot());
        lab.Settings.Current.CustomYtDlpArguments = "--no-warnings";
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.PreviewAsync(id, options));
        lab.Settings.Current.CustomYtDlpArguments = "";
    }

    [Fact]
    public async Task UnknownAvailabilityRequiresVerifiedPublicVodAndNeverBypassesHistoryOrArchive()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        var options = new SavedListOptions(Enabled: true, AutoAdd: true);
        await lab.Service.ConfigureAsync(id, options with { Approval = await lab.Service.PreviewAsync(id, options) });
        await lab.History.AddAsync(new(Guid.NewGuid(), "Known", LocalVodSearch.YoutubeUrl(C), C, "", "best",
            Path.Combine(lab.Paths.RootDirectory, "missing.mp4"), DateTimeOffset.UtcNow, "Completed"));
        await lab.Archives.RecordAsync(new("default", new("youtube", D), Guid.NewGuid()), default);
        lab.Queue.Add(new() { SourceUrl = LocalVodSearch.YoutubeUrl("E1234567890"), VideoId = "E1234567890", Title = "Queued" });
        await lab.Queue.SaveAsync();
        var checkedIds = new List<string>();
        lab.Verify = (media, _) => { checkedIds.Add(media); return Task.FromResult(media == "G1234567890"); };
        lab.Clock.Now += TimeSpan.FromDays(1);
        lab.Entries = [Item(A), Item(B), Item(C), Item(D), Item("E1234567890"),
            new("F1234567890", "Private"), new("G1234567890", "Video"), new("H1234567890", "Live", true)];
        var result = await lab.Service.CheckDueAsync(id);
        Assert.True(result!.Rows[2].Local.HasFlag(SavedListLocal.Missing));
        Assert.True(result.Rows[3].Local.HasFlag(SavedListLocal.Archived));
        Assert.True(result.Rows[4].Local.HasFlag(SavedListLocal.Queued));
        Assert.Equal(["F1234567890", "G1234567890"], checkedIds);
        Assert.Equal(["E1234567890", "G1234567890"], lab.Queue.Snapshot().Select(item => item.VideoId));
        var reloaded = new DownloadQueueService(new QueuePersistenceService(lab.Paths, new NullAppLogger()),
            new NullAppLogger(), lab.Settings);
        await reloaded.LoadAsync();
        Assert.Equal(["E1234567890", "G1234567890"], reloaded.Snapshot().Select(item => item.VideoId));
        Assert.True(YtDlpJobOptions.Read(reloaded.Snapshot()[1], lab.Settings.Current.LegacyArguments)!.Media!.Workflow!.Network!.WithoutCredentials);
    }

    [Fact]
    public async Task CorruptOrNewerDocumentsStayUntouched()
    {
        await using var lab = new Lab();
        var file = Path.Combine(lab.Paths.RootDirectory, "saved-lists.json");
        await File.WriteAllTextAsync(file, """{"schemaVersion":2,"sources":[]}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.SaveAsync(Url, new()));
        Assert.Equal("""{"schemaVersion":2,"sources":[]}""", await File.ReadAllTextAsync(file));
        await File.WriteAllTextAsync(file, """{"schemaVersion":1,"sources":[],"sources":[]}""");
        await Assert.ThrowsAsync<JsonException>(() => lab.Service.SaveAsync(Url, new()));
        Assert.Equal("""{"schemaVersion":1,"sources":[],"sources":[]}""", await File.ReadAllTextAsync(file));
        await File.WriteAllTextAsync(file, "null");
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.SaveAsync(Url, new()));
        Assert.Equal("null", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task CancellationAndShutdownIgnoreLateRepliesAndRetainLastCompleteRows()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        using var request = new CancellationTokenSource();
        lab.Intercept = (_, _, _, _) =>
        {
            request.Cancel();
            return Task.FromResult(new SavedListPage("Late", [Item(D)], 1, false));
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lab.Service.RefreshAsync(id, request.Token));
        await lab.RestartAsync();
        var prior = await lab.Service.ReviewAsync(id);
        Assert.Equal(SavedListStatus.Cancelled, prior.Source.Status);
        Assert.Equal([A, B], prior.Rows.Select(row => row.MediaId));
        await lab.EnableAsync(id);
        lab.Clock.Now += TimeSpan.FromDays(1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lab.Intercept = async (_, _, _, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        lab.Service.Start();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await lab.RestartAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var after = await lab.Service.ReviewAsync(id);
        Assert.Equal(SavedListStatus.Cancelled, after.Source.Status);
        Assert.Equal([A, B], after.Rows.Select(row => row.MediaId));
        Assert.Empty(lab.Queue.Snapshot());
    }

    [Fact]
    public async Task RespectsRetryAfterAndBackoffAndHoldsTheBaselineOnErrors()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        await lab.EnableAsync(id);
        lab.Intercept = (_, _, _, _) => throw new SavedListProviderException(SavedListStatus.RateLimited, TimeSpan.FromHours(2));
        var failed = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.RateLimited, failed.Source.Status);
        Assert.Equal(lab.Clock.Now.AddHours(2), failed.Source.NextAttempt);
        lab.Clock.Now += TimeSpan.FromMinutes(119);
        Assert.Null(await lab.Service.CheckDueAsync(id));
        Assert.Equal(2, lab.Calls);
        lab.Clock.Now += TimeSpan.FromMinutes(1);
        lab.Intercept = (_, _, _, _) => throw new TimeoutException();
        var timedOut = await lab.Service.CheckDueAsync(id);
        Assert.Equal(SavedListStatus.TimedOut, timedOut!.Source.Status);
        Assert.Equal(lab.Clock.Now.AddMinutes(33.75), timedOut.Source.NextAttempt);
        lab.Intercept = (_, _, _, _) => throw new HttpRequestException();
        Assert.Equal(SavedListStatus.Offline, (await lab.Service.RefreshAsync(id)).Source.Status);
        lab.Intercept = (_, _, _, _) => Task.FromResult(new SavedListPage("Partial", [Item(A)], 2, false));
        var partial = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.Partial, partial.Source.Status);
        Assert.Equal([A, B], partial.Rows.Select(row => row.MediaId));
        Assert.All(partial.Rows, row => Assert.Equal(SavedListChange.None, row.Change));
        lab.Intercept = (_, _, _, _) => Task.FromResult(new SavedListPage("Unknown", [Item(A)], null, false));
        var unconfirmed = await lab.Service.RefreshAsync(id);
        Assert.Equal(SavedListStatus.Partial, unconfirmed.Source.Status);
        Assert.Equal([A, B], unconfirmed.Rows.Select(row => row.MediaId));
    }

    [Fact]
    public void DiscoveryAcceptsOnlyScopedPublicTargetsAndCheckedPages()
    {
        Assert.Equal(Channel + "/videos", SavedListDiscovery.Normalize(Channel));
        foreach (var bad in new[] { Url + "&token=value", "http://www.youtube.com/playlist?list=PL9876543210",
            Channel + "/live", "https://www.youtube.com/@name", "https://example.test/playlist?list=PL9876543210" })
            Assert.Throws<InvalidDataException>(() => SavedListDiscovery.Normalize(bad));
        var request = SavedListDiscovery.Request("tool", Url, 500, 25);
        Assert.Contains("1,500:526", request.Arguments);
        Assert.Contains("--ignore-config", request.Arguments);
        Assert.Contains("--no-cookies", request.Arguments);
        Assert.Contains("--no-cookies-from-browser", request.Arguments);
        Assert.Contains("--simulate", request.Arguments);
        Assert.Contains("--skip-download", request.Arguments);
        Assert.Equal(Url, request.Arguments[^1]);
        var json = JsonSerializer.Serialize(new
        {
            _type = "playlist", extractor_key = "YoutubeTab", id = "PL9876543210", title = "Source", playlist_count = 2,
            entries = new[]
            {
                new { ie_key = "Youtube", id = A, title = "Title", url = LocalVodSearch.YoutubeUrl(A), availability = "public", live_status = "not_live" },
                new { ie_key = "Youtube", id = B, title = "Title", url = LocalVodSearch.YoutubeUrl(B), availability = "private", live_status = "not_live" }
            }
        });
        var response = new ProcessRunResult(0, [json], [], TimeSpan.Zero);
        var page = SavedListDiscovery.Parse(Url, [], 2, response, default);
        Assert.True(page.Items[0].PublicVod);
        Assert.True(page.Items[1].Unavailable);
        var channelJson = json.Replace("\"PL9876543210\"", "\"UC1234567890123456789012\",\"channel_id\":\"UC1234567890123456789012\"");
        Assert.Equal(2, SavedListDiscovery.Parse(Channel, [], 2, response with { StandardOutput = [channelJson] }, default).Items.Length);
        var displaced = json.Replace("\"playlist_count\":2", "\"playlist_count\":2,\"requested_entries\":[1,3]");
        Assert.Throws<SavedListProviderException>(() => SavedListDiscovery.Parse(Url, [], 2,
            response with { StandardOutput = [displaced] }, default));
        Assert.Throws<SavedListProviderException>(() => SavedListDiscovery.Parse(Url, [Item(C)], 1, response, default));
        Assert.Throws<SavedListProviderException>(() => SavedListDiscovery.Parse(Url, [], 2, response with { OutputTruncated = true }, default));
        Assert.Equal(SavedListStatus.Unavailable, Assert.Throws<SavedListProviderException>(() =>
            SavedListDiscovery.Parse(Url, [], 2, response with { StandardError = ["HTTP 403"] }, default)).Status);
        var limit = Assert.Throws<SavedListProviderException>(() =>
            SavedListDiscovery.Parse(Url, [], 2, response with { StandardError = ["HTTP 429", "Retry-After: 3700"] }, default));
        Assert.Equal(SavedListStatus.RateLimited, limit.Status);
        Assert.Equal(TimeSpan.FromSeconds(3700), limit.Wait);
    }

    [Fact]
    public async Task NotifyOnlyPauseAndOptInNeverBackfillOrBypassLimitsAndQueueStorage()
    {
        await using var lab = new Lab();
        var id = await lab.BaselineAsync();
        var seen = 0;
        lab.Service.Notified += (_, changes) => seen += changes;
        Assert.Null(await lab.Service.CheckDueAsync(id));
        await lab.EnableAsync(id);
        lab.Clock.Now += TimeSpan.FromMinutes(15);
        lab.Entries = [Item(A), Item(B), Item(C)];
        Assert.NotNull(await lab.Service.CheckDueAsync(id));
        Assert.Equal(1, seen);
        Assert.Empty(lab.Queue.Snapshot());
        await Assert.ThrowsAsync<InvalidDataException>(() => lab.Service.ConfigureAsync(id, new(Enabled: true, AutoAdd: true)));
        var source = await lab.EnableAsync(id, true);
        lab.Clock.Now += TimeSpan.FromMinutes(15);
        lab.Entries = [Item(A), Item(B), Item(C), Item(D), Item("E1234567890")];
        await lab.Service.CheckDueAsync(id);
        var queued = Assert.Single(lab.Queue.Snapshot());
        Assert.Equal(D, queued.ExpectedYoutubeMediaId);
        var workflow = YtDlpJobOptions.MediaForEditing(queued)!.Workflow!;
        Assert.True(workflow.Network!.WithoutCredentials);
        Assert.Equal(DownloadArchiveMode.SkipExisting, workflow.Archive!.Mode);
        await lab.RestartAsync();
        lab.Clock.Now += TimeSpan.FromMinutes(15);
        await lab.Service.CheckDueAsync(id);
        Assert.Single(lab.Queue.Snapshot());
        await lab.Service.ConfigureAsync(id, source.Options with { Paused = true });
        lab.Clock.Now += TimeSpan.FromDays(1);
        Assert.Null(await lab.Service.CheckDueAsync(id));
        await lab.EnableAsync(id, true);
        lab.Queue.SetPaused(true);
        lab.Clock.Now += TimeSpan.FromDays(1);
        lab.Entries = [Item("F1234567890")];
        await lab.Service.CheckDueAsync(id);
        Assert.Single(lab.Queue.Snapshot());
        lab.Queue.Storage.Report(new IOException("storage"), persistence: true);
        lab.Clock.Now += TimeSpan.FromDays(1);
        Assert.Null(await lab.Service.CheckDueAsync(id));
        Assert.Single(lab.Queue.Snapshot());
        var retained = SavedListService.ValidateImport(await SavedListService.ReadDocumentAsync(lab.Paths));
        var portable = Assert.Single(retained.Sources);
        Assert.False(portable.Options.Enabled);
        Assert.False(portable.Options.AutoAdd);
        Assert.Null(portable.ApprovalDigest);
        Assert.Null(portable.NextAttempt);
        await lab.Service.RemoveAsync(id);
        Assert.Empty(await lab.Service.ReadAsync());
    }
}
