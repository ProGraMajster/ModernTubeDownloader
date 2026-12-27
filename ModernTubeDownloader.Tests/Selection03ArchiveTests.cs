using System.Collections.Concurrent;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Stage3JMediaTheory, Trait("Fixture", "Selection03Archive")]
    [InlineData(true, true, 21)]
    [InlineData(true, true, 47)]
    [InlineData(false, true, 21)]
    [InlineData(false, true, 47)]
    [InlineData(false, false, 21)]
    [InlineData(false, false, 0)]
    public async Task Selection03ArchiveAtEitherEndAndDisabledAcrossTwoRestarts(bool perInput, bool stop, int hit)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), $"archive-{perInput}-{stop}-{hit}");
        var paths = await MakeProfileAsync(home, token);
        var requests = new ConcurrentQueue<(string, string, string)>();
        await using var server = await StartServer(await GenerateAsync(home, token), requests, token);
        var origin = server.Urls.Single().TrimEnd('/');
        var policy = new YtDlpSelectionIntent(MaxAccepted: 3, BreakPerInput: perInput);
        var archive = new DownloadArchiveIntent("test03", hit == 0 ? DownloadArchiveMode.Disabled : DownloadArchiveMode.SkipExisting, stop);
        var media = new YtDlpMediaIntent(YtDlpFormatMode.Native, "b", Output: new(Template: "%(id)s.%(ext)s", Metadata: false),
            Workflow: new(policy, archive));
        ApprovedPlaylistInput Input(string id, YtDlpSelectionIntent scope, params int[] positions)
        {
            var entries = positions.Select((p, index) => new PlaylistEntry($"p{p:D3}", $"clip {p}", $"{origin}/p{p:D3}.mp4",
                index + 1, null, null, null, "public", null)).ToArray();
            var view = new PlaylistSelection(new(id, id, null, origin + "/" + id, null, entries));
            var jobs = DownloadPreparation.PreparePlaylist(view, QualityPreset.Find("best"), PreferredVideoContainer.Mp4,
                media: media, hasExplicitMedia: true, selectionOverride: scope);
            return new(view.Playlist, null, jobs, view.Preview(scope).StoppedByFilter);
        }
        var pair = new ApprovedPlaylistInputs(Input("a", policy, 21, 47), policy);
        var approved = pair.Bind(Input("b", pair.SecondPolicy, 53));
        using (var app = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                var file = Path.Combine(home, "import.txt");
                await File.WriteAllTextAsync(file, $"generic p{(hit == 0 ? 21 : hit):D3}", token);
                Assert.Equal((1, 0), await app.Archives.ImportAsync("test03", file, token));
                Assert.Equal(3, app.Queue.AddRangeSkippingDuplicates(approved).Added);
                await app.Queue.SaveAsync(token);
            }
            finally { await app.ShutdownAsync(); }
        }
        var expected = new[] { 21, 47, 53 }.Select(p => p == hit || stop && p > hit && (p < 53 || !perInput)
            ? DownloadStatus.Cancelled : DownloadStatus.Completed).ToArray();
        using (var reopened = AppServices.Create(paths, deferWorkStart: true))
        {
            try
            {
                await reopened.Tools.Initialization.WaitAsync(token);
                reopened.Queue.SetPaused(false);
                await reopened.StartWorkAsync();
                for (int i = 0; i < approved.Count; i++)
                {
                    var terminal = await WaitForTerminalStateAsync(reopened.Queue, approved[i].Id, TimeSpan.FromSeconds(36));
                    Assert.True(terminal.Status == expected[i], $"{i}: {terminal.Status} {terminal.StatusMessageKey} {terminal.FailureMessageKey}");
                    if (i == 1) await reopened.Queue.SaveAsync(token);
                }
            }
            finally { await reopened.ShutdownAsync(); }
        }
        using var check = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            var entries = await check.Archives.SearchAsync("test03", "", 10, token);
            Assert.Single(entries, entry => entry.Origin == DownloadArchiveOrigin.Imported);
            Assert.Equal(hit == 0 ? 0 : expected.Count(s => s == DownloadStatus.Completed),
                entries.Count(entry => entry.Origin == DownloadArchiveOrigin.VerifiedPublication));
            for (int i = 0; i < approved.Count; i++)
            {
                var job = check.Queue.Find(approved[i].Id)!;
                Assert.Equal(i + 1, job.SelectionSequence);
                Assert.Equal(perInput && i == 2 ? 1 : i + 1, job.SelectionNumber);
                Assert.Equal(expected[i], job.Status);
                Assert.Equal(expected[i] == DownloadStatus.Completed, File.Exists(job.FinalFile));
                if (job.StatusMessageKey == "Selection.GroupArchiveStop")
                    Assert.DoesNotContain(requests, call => call.Item1 == $"/{job.VideoId}.mp4");
            }
        }
        finally { await check.ShutdownAsync(); }
    }
}
