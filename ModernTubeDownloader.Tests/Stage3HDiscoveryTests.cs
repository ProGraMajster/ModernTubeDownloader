using System.Text.Json;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3H")]
public sealed class Stage3HDiscoveryTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("https://example.test/")]
    [InlineData("www.example.test")]
    [InlineData("ytsearchall:music")]
    [InlineData("not\na phrase")]
    public async Task InvalidInputNeverStartsTheProcess(string phrase)
    {
        var service = new LocalVodSearch((_, _) => throw new InvalidOperationException("Unexpected launch."));
        Assert.Equal(LocalVodSearch.InvalidPhrase,
            (await Assert.ThrowsAsync<ArgumentException>(() => service.SearchAsync(phrase, default))).Message);
    }

    [Fact]
    public async Task RowsKeepProviderOrderAndRejectUnverifiedIdentityWithoutSubstitution()
    {
        const string first = "AbCde0123_-";
        const string second = "AbCde0124_-";
        var source = new LocalVodSearch((phrase, _) =>
        {
            Assert.Equal("-Łódź \"gęś\"", phrase);
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                _type = "playlist", extractor_key = "YoutubeSearch",
                entries = new object[]
                {
                    new { id = first, url = LocalVodSearch.YoutubeUrl(first), ie_key = "Youtube", uploader = "Author", duration = 22 },
                    new { id = first, url = LocalVodSearch.YoutubeUrl(first), ie_key = "Youtube" },
                    new { url = LocalVodSearch.YoutubeUrl(second), ie_key = "Youtube" },
                    new { id = second, url = LocalVodSearch.YoutubeUrl(first), ie_key = "Youtube" },
                    new { id = second, url = LocalVodSearch.YoutubeUrl(second) + "&list=PLabc", ie_key = "Youtube" },
                    new { id = second, url = LocalVodSearch.YoutubeUrl(second), ie_key = "YoutubeTab" },
                    new { id = second, url = LocalVodSearch.YoutubeUrl(second), ie_key = "Youtube", availability = "private" }
                }
            }));
        });
        var result = await source.SearchAsync("-Łódź \"gęś\"", default);
        Assert.Equal(Enumerable.Range(1, 7), result.Entries.Select(row => row.PlaylistIndex));
        Assert.Equal(first, result.Entries[0].Id);
        Assert.Equal("Author", result.Entries[0].Channel);
        Assert.Equal(22, result.Entries[0].DurationSeconds);
        Assert.Equal("Discovery.Duplicate", result.Entries[1].ErrorReason);
        Assert.All(result.Entries.Skip(2).Take(4), row =>
        {
            Assert.Equal("Discovery.Identity", row.ErrorReason);
            Assert.Empty(row.SourceUrl);
        });
        Assert.False(result.Entries[^1].IsAvailable);
        Assert.Throws<InvalidDataException>(() => LocalVodSearch.RequireYoutubeIdentity(first, LocalVodSearch.YoutubeUrl(first),
            new() { Id = second, WebpageUrl = LocalVodSearch.YoutubeUrl(second), Extractor = "youtube" }));
    }

    [Fact]
    public async Task BatchRequiresMarksAndLimitsAllReturnedSlotsBeforeFiltering()
    {
        var calls = 0;
        var source = new LocalVodSearch((_, _) =>
        {
            calls++;
            return Task.FromResult(ResultWithSlots(10));
        });
        await Assert.ThrowsAsync<ArgumentException>(() => source.SearchBatchAsync("? valid\nnot marked", default));
        await Assert.ThrowsAsync<ArgumentException>(() => source.SearchBatchAsync("? a\n? b\n? c\n? d", default));
        await Assert.ThrowsAsync<ArgumentException>(() => source.SearchAsync(new string('x', 201), default));
        Assert.Equal(0, calls);
        var result = await source.SearchBatchAsync("? a\r\n? b\r\n? c", default);
        Assert.Equal(3, calls);
        Assert.Equal(30, result.EntryCount);
        Assert.All(result.Entries, row => Assert.False(row.IsAvailable));
        var oversized = new LocalVodSearch((_, _) => Task.FromResult(ResultWithSlots(11)));
        await Assert.ThrowsAsync<InvalidDataException>(() => oversized.SearchAsync("test", default));
    }

    [Fact]
    public async Task CancelledReplyCannotReplaceANewerReplyEvenWhenTransportFinishesLate()
    {
        var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new LocalVodSearch((phrase, _) => phrase == "old" ? delayed.Task : Task.FromResult(ResultWithSlots(0)));
        using var request = new CancellationTokenSource();
        var old = source.SearchAsync("old", request.Token);
        request.Cancel();
        Assert.Empty((await source.SearchAsync("new", default)).Entries);
        delayed.SetResult(ResultWithSlots(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
    }

    [Fact]
    public async Task DistantPositionsOnLargePreviewStayBoundToTheSameRows()
    {
        var selection = CreateSelection(50_000);
        var visited = new System.Collections.Concurrent.ConcurrentQueue<int>();
        selection.Clear();
        foreach (var ordinal in new[] { 20, 24_999, 49_999 }) selection.Set(ordinal, true);
        Assert.Empty(visited);
        await selection.CheckEntriesAsync(selection.SelectedOrdinals, (row, _) =>
        {
            visited.Enqueue(row.PlaylistIndex);
            return Task.FromResult(new PlaylistFormatCheck(PlaylistCheckState.Ready));
        }, null, default);
        Assert.Equal(new[] { 21, 25_000, 50_000 }, visited.Order());
        Assert.Equal(new int?[] { 21, 25_000, 50_000 },
            selection.CreateQueueItems(QualityPreset.Find("best")).Select(row => row.PlaylistIndex));
        Assert.Equal(20, selection.NextCheckBatch().Length);
    }

    [Fact]
    public async Task ChecksLimitParallelismCancelAndRetryWithoutLosingSelectionOrKnownRestrictions()
    {
        var selection = CreateSelection(53);
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        var task = selection.CheckEntriesAsync(Enumerable.Range(0, 21), async (_, token) =>
        {
            if (Interlocked.Increment(ref entered) == 2) started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(PlaylistCheckState.Ready);
        }, null, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<InvalidOperationException>(() => selection.CreateQueueItems(QualityPreset.Find("best")));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(2, entered);
        Assert.Equal(PlaylistCheckState.Cancelled, selection.CheckAt(0).State);
        Assert.Equal(PlaylistCheckState.Cancelled, selection.CheckAt(1).State);
        Assert.Equal(PlaylistCheckState.Unchecked, selection.CheckAt(20).State);
        Assert.Equal(53, selection.SelectedCount);
        await SetResult(new(PlaylistCheckState.MetadataOnly, KnownNoFormats: true));
        await SetResult(new(PlaylistCheckState.Failed));
        Assert.True(selection.CheckAt(46).KnownNoFormats);
        Assert.False(selection.CanAdmit(46));
        await SetResult(new(PlaylistCheckState.Ready));
        Assert.True(selection.CanAdmit(46));
        Assert.Equal(47, Assert.Single(selection.CreateQueueItems(QualityPreset.Find("best"))).PlaylistIndex);

        Task SetResult(PlaylistFormatCheck result) => selection.CheckEntriesAsync([46], (_, _) => Task.FromResult(result), null, default);
    }

    private static PlaylistSelection CreateSelection(int count)
    {
        const string source = "https://example.test/";
        var rows = Enumerable.Range(1, count).Select(i => new PlaylistEntry(i.ToString(), $"Video {i}", source + i, i,
            null, null, null, null, null)).ToArray();
        return new(new("fixture", "Playlist", null, source, null, rows), requireChecks: true, isSearch: false);
    }

    private static string ResultWithSlots(int count) => JsonSerializer.Serialize(new
    {
        _type = "playlist", extractor_key = "YoutubeSearch", entries = new object?[count]
    });
}
